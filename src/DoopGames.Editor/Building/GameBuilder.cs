using DoopGames.Editor.Scripting;
using DoopGames.Runtime;

namespace DoopGames.Editor.Building;

/// <summary>The outcome of <see cref="GameBuilder.Build"/>.</summary>
public sealed record BuildResult(bool Success, string OutputDirectory, string? Executable, string Message);

/// <summary>
/// Makes a standalone copy of a game: the player (bundled with the editor), the project's files,
/// and freshly compiled scripts. The result runs without the editor or the .NET SDK.
/// </summary>
public static class GameBuilder
{
    /// <summary>Where the editor keeps its copy of the player.</summary>
    public static string BundledPlayerDirectory => Path.Combine(AppContext.BaseDirectory, "Player");

    /// <summary>Folders and files in a project that are never shipped.</summary>
    private static readonly string[] SkippedFolders = { "Library", "bin", "obj", "Builds", ".git", ".vs", ".vscode", ".idea" };

    public static string DefaultOutputDirectory(DoopProject project) =>
        Path.Combine(project.Directory, "Builds", SafeFileName(project.Name));

    public static string DefaultOutputDirectory(DoopProject project, BuildTarget target) => target switch
    {
        BuildTarget.XboxPC => DefaultOutputDirectory(project) + " (Xbox PC)",
        BuildTarget.XboxConsole => DefaultOutputDirectory(project) + $" ({project.Xbox.Console})",
        _ => DefaultOutputDirectory(project),
    };

    /// <summary>
    /// Builds the game into <paramref name="outputDirectory"/>, replacing what's there.
    /// For Xbox targets the game goes in a "Layout" subfolder with MicrosoftGame.config and artwork, next to packaging scripts.
    /// <paramref name="playerDirectory"/> overrides where the player comes from (for Xbox PC it's prepared automatically;
    /// for consoles it must be a licensed console build of the player).
    /// </summary>
    public static BuildResult Build(DoopProject project, string outputDirectory, string? playerDirectory = null,
                                    BuildTarget target = BuildTarget.ThisComputer, Action<string>? progress = null)
    {
        outputDirectory = Path.GetFullPath(outputDirectory);
        if (target != BuildTarget.ThisComputer)
        {
            var errors = XboxPackage.Validate(project, target).Where(i => i.IsError).ToList();
            if (errors.Count > 0) return Fail(outputDirectory, string.Join(" ", errors.Select(e => e.Message)));
        }
        if (playerDirectory == null)
        {
            switch (target)
            {
                case BuildTarget.ThisComputer:
                    playerDirectory = BundledPlayerDirectory;
                    break;
                case BuildTarget.XboxPC:
                    var player = PlayerProvider.GetPlayer("win-x64", progress);
                    if (player.Directory == null) return Fail(outputDirectory, player.Message);
                    playerDirectory = player.Directory;
                    break;
                default:
                    return Fail(outputDirectory, "Console builds need a console build of the player, made with MonoGame's Xbox platform, " +
                                                 "which needs approved Xbox console developer access. Set its folder in the Build window. See docs/publishing/xbox.md.");
            }
        }
        var playerDll = Path.Combine(playerDirectory, "DoopPlayer.dll");
        if (!File.Exists(playerDll) && !File.Exists(Path.Combine(playerDirectory, "DoopPlayer.exe")))
            return Fail(outputDirectory, $"No player in {playerDirectory}. Rebuild the editor to bundle it.");
        if (IsInside(project.Directory, outputDirectory) && !IsInside(Path.Combine(project.Directory, "Builds"), outputDirectory))
            return Fail(outputDirectory, "Pick a folder outside the project (or inside its Builds folder).");
        if (IsInside(outputDirectory, project.Directory))
            return Fail(outputDirectory, "The output folder can't contain the project itself.");

        // 1. Scripts. Compile now so the build never ships stale or broken code.
        var scripts = ScriptCompiler.Compile(project.ScriptsDirectory);
        if (!scripts.Success)
        {
            var first = scripts.Errors.FirstOrDefault(e => !e.IsWarning);
            return Fail(outputDirectory, $"Fix the script errors first. {first.File}({first.Line}): {first.Message}");
        }

        try
        {
            // 2. A clean output folder holding the player.
            if (Directory.Exists(outputDirectory))
            {
                bool earlierBuild = File.Exists(Path.Combine(outputDirectory, "DoopPlayer.dll")) || File.Exists(Path.Combine(outputDirectory, "package.cmd"));
                if (Directory.EnumerateFileSystemEntries(outputDirectory).Any() && !earlierBuild)
                    return Fail(outputDirectory, "That folder isn't empty and doesn't hold an earlier build, so it won't be overwritten.");
                Directory.Delete(outputDirectory, recursive: true);
            }
            progress?.Invoke("Copying the game...");
            var layoutDir = target == BuildTarget.ThisComputer ? outputDirectory : Path.Combine(outputDirectory, "Layout");
            CopyDirectory(playerDirectory, layoutDir, _ => true);

            // 3. Name the executable after the game (Xbox wants a plain file name with no spaces).
            string? exe = null;
            var exeBase = target == BuildTarget.ThisComputer ? SafeFileName(project.Name) : XboxExeName(project);
            foreach (var name in new[] { "DoopPlayer.exe", "DoopPlayer" })
            {
                var src = Path.Combine(layoutDir, name);
                if (!File.Exists(src)) continue;
                exe = Path.Combine(layoutDir, exeBase + Path.GetExtension(name));
                if (!string.Equals(src, exe, StringComparison.Ordinal)) File.Move(src, exe, overwrite: true);
                if (!OperatingSystem.IsWindows())
                    File.SetUnixFileMode(exe, File.GetUnixFileMode(exe) | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
            }

            // 4. The project's files go in "game" beside the executable, which is where the player looks.
            var gameDir = Path.Combine(layoutDir, "game");
            CopyDirectory(project.Directory, gameDir, rel =>
            {
                var top = rel.Split('/', '\\')[0];
                if (SkippedFolders.Contains(top, StringComparer.OrdinalIgnoreCase)) return false;
                var ext = Path.GetExtension(rel);
                return !ext.Equals(".csproj", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".sln", StringComparison.OrdinalIgnoreCase)
                       && !Path.GetFileName(rel).Equals(".gitignore", StringComparison.OrdinalIgnoreCase);
            });
            if (scripts.Assembly != null && scripts.FileCount > 0)
            {
                var lib = Path.Combine(gameDir, "Library");
                Directory.CreateDirectory(lib);
                File.WriteAllBytes(Path.Combine(lib, DoopProject.ScriptsAssemblyName + ".dll"), scripts.Assembly);
            }

            if (target != BuildTarget.ThisComputer)
            {
                progress?.Invoke("Making the Xbox config and artwork...");
                var exeName = Path.GetFileName(exe ?? "DoopPlayer.exe");
                XboxPackage.WriteLayoutFiles(project, layoutDir, exeName, target);
                XboxPackage.WriteScripts(outputDirectory, "Layout", exeName, target, project.Name);
            }

            var size = new DirectoryInfo(outputDirectory).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
            var next = target switch
            {
                BuildTarget.XboxPC => "Next: on Windows with the Microsoft GDK, run package.cmd, then install-for-testing.cmd. README.txt has the steps.",
                BuildTarget.XboxConsole => "Next: run package.cmd with the GDK's Xbox extensions, or deploy-to-devkit.cmd to try it on a dev kit.",
                _ => $"Run {Path.GetFileName(exe ?? "DoopPlayer.dll")} to play.",
            };
            return new BuildResult(true, outputDirectory, target == BuildTarget.ThisComputer ? exe : null,
                $"Built '{project.Name}' to {outputDirectory} ({size / (1024.0 * 1024.0):0.#} MB). {next}");
        }
        catch (Exception ex)
        {
            return Fail(outputDirectory, ex.Message);
        }
    }

    /// <summary>"My Game: Part 2" becomes "MyGamePart2" (letters, digits, - and _ only).</summary>
    public static string XboxExeName(DoopProject project)
    {
        var clean = new string(project.Name.Where(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_').ToArray());
        return clean.Length > 0 ? clean : "Game";
    }

    /// <summary>"My Game: Part 2" becomes "My Game Part 2".</summary>
    public static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(new[] { ':', '*', '?', '"', '<', '>', '|', '/', '\\' }).ToHashSet();
        var clean = new string(name.Where(c => !invalid.Contains(c) && !char.IsControl(c)).ToArray()).Trim().TrimEnd('.');
        return clean.Length == 0 ? "Game" : clean;
    }

    private static BuildResult Fail(string dir, string message) => new(false, dir, null, message);

    private static bool IsInside(string parent, string child)
    {
        var rel = Path.GetRelativePath(Path.GetFullPath(parent), Path.GetFullPath(child));
        return rel == "." || (!rel.StartsWith("..") && !Path.IsPathRooted(rel));
    }

    private static void CopyDirectory(string source, string destination, Func<string, bool> include)
    {
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(source, file);
            if (!include(rel)) continue;
            var target = Path.Combine(destination, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
    }
}
