namespace DoopGames.Runtime;

/// <summary>Which Xbox console family a console build targets (the GDK's TargetDeviceFamily).</summary>
public enum XboxConsole { Scarlett, XboxOne }

/// <summary>
/// Store identity and artwork for Xbox builds (PC through the Microsoft Store / Xbox app, and consoles).
/// Saved in project.doop. Identity values come from Partner Center once the game is registered; until then
/// the defaults are enough to package and install the game locally for testing.
/// </summary>
public sealed class XboxSettings
{
    /// <summary>Package identity name, from Partner Center (Product identity). Letters, digits, dots and dashes.</summary>
    public string IdentityName { get; set; } = "";
    /// <summary>Publisher, from Partner Center, e.g. "CN=12345678-ABCD-...". A placeholder works for local tests.</summary>
    public string Publisher { get; set; } = "CN=DoopGamesTest";
    /// <summary>Four-part version, e.g. 1.0.0.0. Each new upload needs a higher version.</summary>
    public string Version { get; set; } = "1.0.0.0";
    /// <summary>Name shown in the Xbox app and Start menu. Empty = the project name.</summary>
    public string DisplayName { get; set; } = "";
    public string PublisherDisplayName { get; set; } = "";
    public string Description { get; set; } = "";
    /// <summary>Background colour behind the logo and splash screen, as #RRGGBB.</summary>
    public string BackgroundColor { get; set; } = "#1E1E2E";
    /// <summary>Text colour on tiles: "light" or "dark".</summary>
    public string ForegroundText { get; set; } = "light";
    /// <summary>A square PNG (at least 480 x 480) that all the logo sizes are made from. Empty = a placeholder.</summary>
    public string Logo { get; set; } = "";
    /// <summary>Optional 1920 x 1080 PNG for the splash screen. Empty = the logo centred on the background colour.</summary>
    public string SplashScreen { get; set; } = "";

    /// <summary>Partner Center IDs, needed for Xbox services (sign-in, achievements) and Store submission. Optional for local tests.</summary>
    public string TitleId { get; set; } = "";
    public string StoreId { get; set; } = "";
    public string MsaAppId { get; set; } = "";

    /// <summary>Which console a console build targets.</summary>
    public XboxConsole Console { get; set; } = XboxConsole.Scarlett;
}
