using System.Text.Json;
using Microsoft.Xna.Framework;

namespace DoopGames;

/// <summary>
/// The game window: fullscreen, size, and where the game is drawn inside it.
/// <code>
/// if (Input.WasPressed(Keys.F)) Screen.ToggleFullscreen();
/// Screen.IsFullscreen = settings.Fullscreen;
/// </code>
/// Fullscreen is borderless at the display's own resolution (no display mode change), so it works well on
/// handhelds and high-resolution laptops. Players can always toggle it with F11 or Alt+Enter.
/// In the editor these do nothing: the game runs in the Game view.
/// </summary>
public static class Screen
{
    private static IScreenHost? _host;

    /// <summary>Set by the game (DoopGame) when it starts.</summary>
    public static void SetHost(IScreenHost? host) => _host = host;

    public static bool IsFullscreen
    {
        get => _host?.IsFullscreen ?? false;
        set => _host?.SetFullscreen(value);
    }

    public static void ToggleFullscreen() => _host?.SetFullscreen(!IsFullscreen);

    /// <summary>The window's size in pixels (the whole screen when fullscreen).</summary>
    public static Point Size => _host?.Size ?? Point.Zero;

    /// <summary>Where the game is drawn inside the window (smaller than the window when letterboxed).</summary>
    public static Rectangle GameArea => _host?.GameArea ?? Rectangle.Empty;

    /// <summary>
    /// The biggest rectangle with the shape of <paramref name="aspectWidth"/>:<paramref name="aspectHeight"/> that fits
    /// in <paramref name="area"/>, centred: the rest are the black bars.
    /// </summary>
    public static Rectangle Letterbox(Point area, int aspectWidth, int aspectHeight)
    {
        if (area.X <= 0 || area.Y <= 0 || aspectWidth <= 0 || aspectHeight <= 0) return new Rectangle(0, 0, Math.Max(0, area.X), Math.Max(0, area.Y));
        double aspect = aspectWidth / (double)aspectHeight;
        int w = area.X, h = (int)Math.Round(area.X / aspect);
        if (h > area.Y) { h = area.Y; w = (int)Math.Round(area.Y * aspect); }
        return new Rectangle((area.X - w) / 2, (area.Y - h) / 2, w, h);
    }
}

/// <summary>What <see cref="Screen"/> talks to: the running game window.</summary>
public interface IScreenHost
{
    bool IsFullscreen { get; }
    void SetFullscreen(bool fullscreen);
    Point Size { get; }
    Rectangle GameArea { get; }
}

/// <summary>
/// The player's own display choices for one game (fullscreen or windowed, and the window size), kept between runs
/// in the user's settings folder, so a game made fullscreen stays fullscreen next time.
/// </summary>
public sealed class DisplayPreferences
{
    public bool? Fullscreen { get; set; }
    public int WindowWidth { get; set; }
    public int WindowHeight { get; set; }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>~/.config/doopGames/games/&lt;game&gt;/display.json (AppData on Windows, Application Support on macOS).</summary>
    public static string PathFor(string gameName)
    {
        var clean = new string(gameName.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' or ' ' ? c : '_').ToArray()).Trim();
        return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "doopGames", "games",
            clean.Length > 0 ? clean : "Game", "display.json");
    }

    public static DisplayPreferences Load(string path)
    {
        try
        {
            if (File.Exists(path)) return JsonSerializer.Deserialize<DisplayPreferences>(File.ReadAllText(path), Json) ?? new();
        }
        catch (Exception ex) { Log.Warn($"Couldn't read display settings ({ex.Message}); using the defaults."); }
        return new();
    }

    public void Save(string path)
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(this, Json));
        }
        catch (Exception ex) { Log.Warn($"Couldn't save display settings: {ex.Message}"); }
    }
}
