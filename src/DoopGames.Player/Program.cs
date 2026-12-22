using DoopGames.Runtime;

// The standalone player. It runs a doopGames project:
//   DoopPlayer [project folder] [--fullscreen | --windowed]
// With no folder it looks for a "game" folder next to the executable, then the current folder.
// Without a flag it uses the player's last choice (F11 / Alt+Enter), else the project's setting.
bool? fullscreen = null;
string? dir = null;
foreach (var arg in args)
{
    if (arg is "--fullscreen" or "-f") fullscreen = true;
    else if (arg is "--windowed" or "-w") fullscreen = false;
    else dir ??= arg;
}
using var game = new DoopGame(dir ?? FindProject(), fullscreen);
game.Run();

static string FindProject()
{
    var beside = Path.Combine(AppContext.BaseDirectory, "game");
    if (DoopProject.IsProjectDirectory(beside)) return beside;
    if (DoopProject.IsProjectDirectory(AppContext.BaseDirectory)) return AppContext.BaseDirectory;
    return Directory.GetCurrentDirectory();
}
