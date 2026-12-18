using DoopGames.Runtime;

// The standalone player. It runs a doopGames project:
//   DoopPlayer <project folder>
// With no argument it looks for a "game" folder next to the executable, then the current folder.
string dir = args.Length > 0 ? args[0] : FindProject();
using var game = new DoopGame(dir);
game.Run();

static string FindProject()
{
    var beside = Path.Combine(AppContext.BaseDirectory, "game");
    if (DoopProject.IsProjectDirectory(beside)) return beside;
    if (DoopProject.IsProjectDirectory(AppContext.BaseDirectory)) return AppContext.BaseDirectory;
    return Directory.GetCurrentDirectory();
}
