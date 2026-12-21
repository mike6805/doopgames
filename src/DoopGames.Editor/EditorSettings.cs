using System.Text.Json;

namespace DoopGames.Editor;

/// <summary>Per-user editor preferences, stored in the user's config folder.</summary>
public sealed class EditorSettings
{
    public List<string> RecentProjects { get; set; } = new();
    public float UiScale { get; set; } = 1f;
    public bool SnapToGrid { get; set; }
    public float GridSize { get; set; } = 32f;
    public bool ShowGrid { get; set; } = true;
    public bool ShowColliders { get; set; } = true;
    public string ExternalEditor { get; set; } = "";
    /// <summary>Folder holding a console build of the player (only approved Xbox console developers can make one).</summary>
    public string XboxConsolePlayerDirectory { get; set; } = "";
    /// <summary>How many seconds of play the rewind timeline keeps (0 turns recording off).</summary>
    public float RewindSeconds { get; set; } = 10f;

    public static string ConfigDirectory
    {
        get
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "doopGames");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    private static string FilePath => Path.Combine(ConfigDirectory, "editor.json");

    public static EditorSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<EditorSettings>(File.ReadAllText(FilePath)) ?? new EditorSettings();
        }
        catch (Exception ex) { Log.Warn($"Couldn't read editor settings: {ex.Message}"); }
        return new EditorSettings();
    }

    public void Save()
    {
        try { File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true })); }
        catch (Exception ex) { Log.Warn($"Couldn't save editor settings: {ex.Message}"); }
    }

    public void AddRecent(string projectDir)
    {
        RecentProjects.RemoveAll(p => string.Equals(p, projectDir, StringComparison.OrdinalIgnoreCase));
        RecentProjects.Insert(0, projectDir);
        if (RecentProjects.Count > 10) RecentProjects.RemoveRange(10, RecentProjects.Count - 10);
        Save();
    }
}
