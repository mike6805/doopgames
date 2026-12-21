using System.Diagnostics;

namespace DoopGames.Editor.Building;

/// <summary>
/// Finds or makes a self-contained player for another system (e.g. "win-x64" for Xbox PC builds), so the
/// people playing don't need .NET installed. Looks for one shipped with the editor (Players/&lt;rid&gt;), then a
/// cached one, and otherwise builds it once with the .NET SDK from the engine's source.
/// </summary>
public static class PlayerProvider
{
    public readonly record struct Result(string? Directory, string Message);

    /// <summary>Where players built on this machine are kept, per engine build (so they update with the engine).</summary>
    public static string CacheDirectory(string rid)
    {
        var engine = typeof(Component).Assembly.ManifestModule.ModuleVersionId.ToString("N")[..12];
        return Path.Combine(EditorSettings.ConfigDirectory, "players", $"{rid}-{engine}");
    }

    public static Result GetPlayer(string rid, Action<string>? progress = null)
    {
        var shipped = Path.Combine(AppContext.BaseDirectory, "Players", rid);
        if (HasPlayer(shipped)) return new Result(shipped, "Using the player shipped with the editor.");

        // A published editor carries a self-contained player for its own system in "Player".
        var bundled = GameBuilder.BundledPlayerDirectory;
        if (rid == System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier.Replace("win10-", "win-") && IsSelfContained(bundled))
            return new Result(bundled, "Using the editor's own player.");

        var cache = CacheDirectory(rid);
        if (HasPlayer(cache)) return new Result(cache, "Using the cached player.");

        var project = FindPlayerProject();
        if (project == null)
            return new Result(null, $"There's no {rid} player next to the editor (Players/{rid}), and the engine's source isn't " +
                                    "available to build one. Use an editor build that includes it.");
        progress?.Invoke($"Preparing the {rid} player (first time only, about a minute)...");
        try
        {
            var psi = new ProcessStartInfo("dotnet")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            foreach (var arg in new[] { "publish", project, "-c", "Release", "-r", rid, "--self-contained", "true",
                                        "-p:DebugType=none", "-p:GenerateDocumentationFile=false", "-o", cache })
                psi.ArgumentList.Add(arg);
            using var p = Process.Start(psi)!;
            var stdout = p.StandardOutput.ReadToEndAsync();
            var stderr = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(TimeSpan.FromMinutes(10))) { p.Kill(true); return new Result(null, "Building the player took too long."); }
            if (p.ExitCode != 0 || !HasPlayer(cache))
            {
                var log = (stdout.Result + stderr.Result).Split('\n').Where(l => l.Contains("error", StringComparison.OrdinalIgnoreCase)).Take(3);
                return new Result(null, $"Couldn't build the {rid} player with the .NET SDK: {string.Join(" ", log).Trim()}");
            }
            return new Result(cache, $"Built the {rid} player.");
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return new Result(null, $"Building a {rid} player needs the .NET SDK (the 'dotnet' command), which wasn't found.");
        }
    }

    private static bool HasPlayer(string dir) => File.Exists(Path.Combine(dir, "DoopPlayer.dll"));

    /// <summary>True if the folder holds a player with the .NET runtime included.</summary>
    public static bool IsSelfContained(string dir) =>
        HasPlayer(dir) && (File.Exists(Path.Combine(dir, "coreclr.dll")) || File.Exists(Path.Combine(dir, "libcoreclr.so"))
                           || File.Exists(Path.Combine(dir, "libcoreclr.dylib")));

    /// <summary>The player's .csproj, found by walking up from the editor to the doopGames source folder.</summary>
    private static string? FindPlayerProject()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var csproj = Path.Combine(dir.FullName, "src", "DoopGames.Player", "DoopGames.Player.csproj");
            if (File.Exists(Path.Combine(dir.FullName, "DoopGames.sln")) && File.Exists(csproj)) return csproj;
        }
        return null;
    }
}
