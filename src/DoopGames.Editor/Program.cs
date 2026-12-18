using DoopGames.Editor;

// doopGames editor.
//   doopGames                 → welcome screen (create/open a project)
//   doopGames <project dir>   → opens that project
string? project = args.FirstOrDefault(a => !a.StartsWith('-'));
using var app = new EditorApp(project);
app.Run();
