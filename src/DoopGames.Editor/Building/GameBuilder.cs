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

    /// <summary>Builds the game into <paramref name="outputDirectory"/>, replacing what's there.</summary>
    public static BuildResult Build(DoopProject project, string outputDirectory, string? playerDirectory = null)
    {
        playerDirectory ??= BundledPlayerDirectory;
        outputDirectory = Path.GetFullPath(outputDirectory);
        var playerDll = Path.Combine(playerDirectory, "DoopPlayer.dll");
        if (!File.Exists(playerDll))
            return Fail(outputDirectory, $"The player isn't next to the editor ({playerDirectory}). Rebuild the editor to bundle it.");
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
                if (Directory.EnumerateFileSystemEntries(outputDirectory).Any() && !File.Exists(Path.Combine(outputDirectory, "DoopPlayer.dll")))
                    return Fail(outputDirectory, "That folder isn't empty and doesn't hold an earlier build, so it won't be overwritten.");
                Directory.Delete(outputDirectory, recursive: true);
            }
            CopyDirectory(playerDirectory, outputDirectory, _ => true);

            // 3. Name the executable after the game.
            string? exe = null;
            foreach (var name in new[] { "DoopPlayer.exe", "DoopPlayer" })
            {
                var src = Path.Combine(outputDirectory, name);
                if (!File.Exists(src)) continue;
                exe = Path.Combine(outputDirectory, SafeFileName(project.Name) + Path.GetExtension(name));
                if (!string.Equals(src, exe, StringComparison.Ordinal)) File.Move(src, exe, overwrite: true);
                if (!OperatingSystem.IsWindows())
                    File.SetUnixFileMode(exe, File.GetUnixFileMode(exe) | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
            }

            // 4. The project's files go in "game" beside the executable, which is where the player looks.
            var gameDir = Path.Combine(outputDirectory, "game");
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

            var size = new DirectoryInfo(outputDirectory).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
            return new BuildResult(true, outputDirectory, exe,
                $"Built '{project.Name}' to {outputDirectory} ({size / (1024.0 * 1024.0):0.#} MB). Run {Path.GetFileName(exe ?? "DoopPlayer.dll")} to play.");
        }
        catch (Exception ex)
        {
            return Fail(outputDirectory, ex.Message);
        }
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
