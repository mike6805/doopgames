using System.Text.RegularExpressions;
using System.Xml.Linq;
using DoopGames.Runtime;

namespace DoopGames.Editor.Building;

/// <summary>What a build is for.</summary>
public enum BuildTarget
{
    /// <summary>A folder that runs on the system the editor runs on.</summary>
    ThisComputer,
    /// <summary>Windows PC through the Microsoft Store / Xbox app / PC Game Pass: a GDK layout to package as .msixvc.</summary>
    XboxPC,
    /// <summary>Xbox Series X|S or Xbox One: a GDK layout to package as .xvc. Needs a licensed console player.</summary>
    XboxConsole,
}

/// <summary>A problem found before an Xbox build. Errors stop the build; warnings don't.</summary>
public readonly record struct BuildIssue(bool IsError, string Message);

/// <summary>
/// Writes the Microsoft GDK pieces of an Xbox build: MicrosoftGame.config, the store artwork at the sizes the GDK
/// expects, and scripts that run the GDK's makepkg (and wdapp / xbapp to test). Follows the layout of Microsoft's
/// public GDK samples (github.com/microsoft/Xbox-GDK-Samples).
/// </summary>
public static class XboxPackage
{
    /// <summary>The artwork MicrosoftGame.config refers to, with the pixel sizes used by Microsoft's samples.</summary>
    public static readonly (string Attribute, string File, int Width, int Height)[] Artwork =
    {
        ("StoreLogo", "StoreLogo.png", 100, 100),
        ("Square150x150Logo", "Logo.png", 150, 150),
        ("Square44x44Logo", "SmallLogo.png", 44, 44),
        ("Square480x480Logo", "LargeLogo.png", 480, 480),
        ("SplashScreenImage", "SplashScreen.png", 1920, 1080),
    };

    public static string DeviceFamily(BuildTarget target, XboxConsole console) => target switch
    {
        BuildTarget.XboxConsole => console == XboxConsole.XboxOne ? "XboxOne" : "Scarlett",
        _ => "PC",
    };

    /// <summary>The package identity name: the one from Partner Center, or a stand-in made from the project name.</summary>
    public static string IdentityName(DoopProject project)
    {
        var name = project.Xbox.IdentityName.Trim();
        if (name.Length > 0) return name;
        var clean = Regex.Replace(project.Name, "[^A-Za-z0-9]", "");
        return "DoopGames." + (clean.Length > 0 ? clean : "Game");
    }

    /// <summary>Checks the Xbox settings: errors stop the build, warnings flag what a Store submission will need.</summary>
    public static List<BuildIssue> Validate(DoopProject project, BuildTarget target)
    {
        var x = project.Xbox;
        var issues = new List<BuildIssue>();
        if (!Regex.IsMatch(x.Version.Trim(), @"^\d{1,5}\.\d{1,5}\.\d{1,5}\.\d{1,5}$"))
            issues.Add(new(true, $"Version must have four numbers, like 1.0.0.0 (it's \"{x.Version}\")."));
        var id = IdentityName(project);
        if (!Regex.IsMatch(id, @"^[A-Za-z0-9.\-]{3,50}$"))
            issues.Add(new(true, $"Identity name \"{id}\" may only use letters, digits, dots and dashes (3 to 50 characters)."));
        if (!x.Publisher.Trim().StartsWith("CN=", StringComparison.OrdinalIgnoreCase))
            issues.Add(new(true, "Publisher must start with \"CN=\" (copy it from Partner Center, or keep the test default)."));

        if (string.IsNullOrWhiteSpace(x.Logo))
            issues.Add(new(false, "No logo set: a placeholder logo is used. Pick a square PNG (480 x 480 or bigger) under 'Name and artwork'."));
        else if (!File.Exists(project.ToFull(x.Logo)))
            issues.Add(new(true, $"Logo not found: {x.Logo}."));
        else
        {
            try
            {
                var img = RgbaImage.Load(project.ToFull(x.Logo));
                if (img.Width < 480 || img.Height < 480)
                    issues.Add(new(false, $"The logo is {img.Width} x {img.Height}; 480 x 480 or bigger looks sharper on the largest tile."));
                if (img.Width != img.Height)
                    issues.Add(new(false, "The logo isn't square: it's centred on the background colour."));
            }
            catch (Exception ex) { issues.Add(new(true, $"Can't read the logo: {ex.Message}")); }
        }
        if (!string.IsNullOrWhiteSpace(x.SplashScreen) && !File.Exists(project.ToFull(x.SplashScreen)))
            issues.Add(new(true, $"Splash screen not found: {x.SplashScreen}."));

        if (string.IsNullOrWhiteSpace(x.IdentityName) || x.Publisher.Trim() == "CN=DoopGamesTest")
            issues.Add(new(false, "Identity and publisher are test values: fine for installing on your own PC or dev kit, " +
                                  "but a Store submission needs the ones from Partner Center."));
        if (string.IsNullOrWhiteSpace(x.TitleId) || string.IsNullOrWhiteSpace(x.MsaAppId))
            issues.Add(new(false, "No Title ID / MSA App ID: Xbox services (sign-in, achievements) need them from Partner Center."));
        if (target == BuildTarget.XboxConsole && string.IsNullOrWhiteSpace(x.StoreId))
            issues.Add(new(false, "No Store ID yet: needed before the console build can be submitted."));
        return issues;
    }

    /// <summary>The MicrosoftGame.config for a build whose executable is <paramref name="exeName"/>.</summary>
    public static string MakeConfig(DoopProject project, string exeName, BuildTarget target)
    {
        var x = project.Xbox;
        var game = new XElement("Game", new XAttribute("configVersion", "1"),
            new XElement("Identity",
                new XAttribute("Name", IdentityName(project)),
                new XAttribute("Publisher", x.Publisher.Trim()),
                new XAttribute("Version", x.Version.Trim())),
            new XElement("ExecutableList",
                new XElement("Executable",
                    new XAttribute("Name", exeName),
                    new XAttribute("TargetDeviceFamily", DeviceFamily(target, x.Console)),
                    new XAttribute("Id", "Game"))));
        if (!string.IsNullOrWhiteSpace(x.TitleId)) game.Add(new XElement("TitleId", x.TitleId.Trim()));
        if (!string.IsNullOrWhiteSpace(x.MsaAppId)) game.Add(new XElement("MSAAppId", x.MsaAppId.Trim()));
        if (!string.IsNullOrWhiteSpace(x.StoreId)) game.Add(new XElement("StoreId", x.StoreId.Trim()));

        var display = string.IsNullOrWhiteSpace(x.DisplayName) ? project.Name : x.DisplayName.Trim();
        var visuals = new XElement("ShellVisuals",
            new XAttribute("DefaultDisplayName", display),
            new XAttribute("PublisherDisplayName", string.IsNullOrWhiteSpace(x.PublisherDisplayName) ? display : x.PublisherDisplayName.Trim()),
            new XAttribute("Description", string.IsNullOrWhiteSpace(x.Description) ? display : x.Description.Trim()),
            new XAttribute("ForegroundText", x.ForegroundText == "dark" ? "dark" : "light"),
            new XAttribute("BackgroundColor", "#" + Hex(ImageTools.ParseHex(x.BackgroundColor))));
        foreach (var (attr, file, _, _) in Artwork) visuals.Add(new XAttribute(attr, $@"Assets\{file}"));
        game.Add(visuals);
        return new XDocument(new XDeclaration("1.0", "utf-8", null), game).Declaration + Environment.NewLine + game;
    }

    private static string Hex((byte r, byte g, byte b) c) => $"{c.r:X2}{c.g:X2}{c.b:X2}";

    /// <summary>Writes MicrosoftGame.config and Assets/*.png into a layout folder (the folder holding the executable).</summary>
    public static void WriteLayoutFiles(DoopProject project, string layoutDir, string exeName, BuildTarget target)
    {
        File.WriteAllText(Path.Combine(layoutDir, "MicrosoftGame.config"), MakeConfig(project, exeName, target));
        var bg = ImageTools.ParseHex(project.Xbox.BackgroundColor);
        var logo = string.IsNullOrWhiteSpace(project.Xbox.Logo) || !File.Exists(project.ToFull(project.Xbox.Logo))
            ? ImageTools.PlaceholderLogo(480, bg)
            : RgbaImage.Load(project.ToFull(project.Xbox.Logo));
        foreach (var (attr, file, w, h) in Artwork)
        {
            RgbaImage img;
            if (attr == "SplashScreenImage")
                img = !string.IsNullOrWhiteSpace(project.Xbox.SplashScreen) && File.Exists(project.ToFull(project.Xbox.SplashScreen))
                    ? ImageTools.Fit(RgbaImage.Load(project.ToFull(project.Xbox.SplashScreen)), w, h, bg)
                    : ImageTools.Fit(logo, w, h, bg, margin: 0.3f);
            else img = ImageTools.Fit(logo, w, h, bg);
            img.SavePng(Path.Combine(layoutDir, "Assets", file));
        }
    }

    /// <summary>
    /// Scripts beside the layout: package.cmd (makepkg genmap + pack) and a test-install script, as in Microsoft's
    /// GDK samples, plus a README explaining the steps.
    /// </summary>
    public static void WriteScripts(string outputDir, string layoutFolderName, string exeName, BuildTarget target, string gameName)
    {
        bool pc = target == BuildTarget.XboxPC;
        var package = $"""
            @echo off
            rem Packages "{gameName}" for {(pc ? "Windows PC (Microsoft Store / Xbox app), as .msixvc" : "Xbox consoles, as .xvc")}.
            rem Needs the Microsoft GDK{(pc ? "" : " with the Xbox extensions")}. Run it from an "Xbox Gaming Command Prompt",
            rem or any prompt where makepkg is on the PATH.
            rem /lt packages with a test key, as in Microsoft's samples. For Partner Center uploads the GDK documentation
            rem recommends a stable key instead: see "makepkg" in the GDK docs.
            setlocal
            cd /d "%~dp0"
            where makepkg >nul 2>nul || (echo makepkg not found: install the Microsoft GDK and use an Xbox Gaming Command Prompt. & exit /b 1)
            if not exist Packages mkdir Packages
            makepkg genmap /f chunks.xml /d {layoutFolderName} || exit /b 1
            makepkg pack {(pc ? "/pc " : "")}/f chunks.xml /lt /d {layoutFolderName} /pd Packages || exit /b 1
            echo.
            echo Done: the package is in the Packages folder.
            """;
        File.WriteAllText(Path.Combine(outputDir, "package.cmd"), package.Replace("\n", "\r\n") + "\r\n");

        var test = pc
            ? """
              @echo off
              rem Installs the packaged game on this PC for testing (needs the GDK and the Gaming Services app).
              cd /d "%~dp0"
              for %%f in (Packages\*.msixvc) do wdapp install "%%f"
              """
            : $"""
              @echo off
              rem Sends the game to your Xbox dev kit (set it as the default console in Xbox Manager first).
              rem "deploy" pushes the loose layout for quick testing; after package.cmd, "install" installs the .xvc.
              cd /d "%~dp0"
              xbapp deploy {layoutFolderName}
              xbapp launch {layoutFolderName}\{exeName}
              """;
        File.WriteAllText(Path.Combine(outputDir, pc ? "install-for-testing.cmd" : "deploy-to-devkit.cmd"), test.Replace("\n", "\r\n") + "\r\n");

        var readme = $"""
            {gameName}: {(pc ? "Xbox PC / Microsoft Store" : "Xbox console")} build made by doopGames
            {new string('=', 60)}

            {layoutFolderName}\      the game, ready to package: {exeName}, MicrosoftGame.config, Assets\ (logos), game\ (your project)
            package.cmd         makes the {(pc ? ".msixvc" : ".xvc")} package with the GDK's makepkg
            {(pc ? "install-for-testing.cmd  installs that package on this PC (wdapp)" : "deploy-to-devkit.cmd     runs the loose layout on your dev kit (xbapp)")}

            Steps
            1. On a Windows PC, install the Microsoft GDK{(pc ? " (free from Microsoft)" : " with the Xbox extensions (from the Xbox partner portal)")}.
            2. Run package.cmd.
            3. {(pc ? "Run install-for-testing.cmd and launch the game from the Start menu to check it." : "Run deploy-to-devkit.cmd to try it on your dev kit.")}
            4. To publish, register the game in Partner Center, copy its identity, publisher and IDs into
               doopGames' Project Settings > Xbox, build again, package, and upload the package.
            {(pc ? "" : "\nConsole builds need approved Xbox console developer access and a console build of the player (see docs/publishing/xbox.md).\n")}
            """;
        File.WriteAllText(Path.Combine(outputDir, "README.txt"), readme.Replace("\n", "\r\n"));
    }
}
