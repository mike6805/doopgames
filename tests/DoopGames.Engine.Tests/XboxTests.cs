using System.Xml.Linq;
using DoopGames.Editor.Building;
using DoopGames.Runtime;

namespace DoopGames.Tests;

[Collection("Engine")]
public class XboxTests
{
    private static string RepoRoot
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DoopGames.sln"))) dir = dir.Parent;
            return dir!.FullName;
        }
    }

    /// <summary>A copy of the Platformer sample in a temp folder (removed by the caller).</summary>
    private static DoopProject CopySample(string temp)
    {
        var src = Path.Combine(RepoRoot, "samples", "Platformer");
        var dst = Path.Combine(temp, "Platformer");
        foreach (var f in Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(src, f);
            if (DoopProject.IsGeneratedPath(rel)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(dst, rel))!);
            File.Copy(f, Path.Combine(dst, rel));
        }
        return DoopProject.Load(dst);
    }

    /// <summary>The player the editor bundles (built next to the editor, not the tests).</summary>
    private static string EditorPlayer
    {
        get
        {
            var config = AppContext.BaseDirectory.Contains($"{Path.DirectorySeparatorChar}Release{Path.DirectorySeparatorChar}") ? "Release" : "Debug";
            return Path.Combine(RepoRoot, "src", "DoopGames.Editor", "bin", config, "net10.0", "Player");
        }
    }

    private static string Temp() => Path.Combine(Path.GetTempPath(), "doop-xbox-test-" + Guid.NewGuid().ToString("N"));

    private static (int w, int h) PngSize(string path)
    {
        var img = RgbaImage.Load(path);
        return (img.Width, img.Height);
    }

    [Fact]
    public void Config_matches_the_GDK_layout()
    {
        var temp = Temp();
        try
        {
            var p = CopySample(temp);
            p.Xbox.TitleId = "7325F784";
            p.Xbox.MsaAppId = "00000000442675A9";
            var doc = XDocument.Parse(XboxPackage.MakeConfig(p, "PlatformerSample.exe", BuildTarget.XboxPC));
            var game = doc.Root!;
            Assert.Equal("Game", game.Name.LocalName);
            Assert.Equal("1", game.Attribute("configVersion")!.Value);
            // Same order as Microsoft's samples: Identity, ExecutableList, TitleId, MSAAppId, ShellVisuals.
            Assert.Equal(new[] { "Identity", "ExecutableList", "TitleId", "MSAAppId", "ShellVisuals" }, game.Elements().Select(e => e.Name.LocalName));
            Assert.Equal("DoopGames.PlatformerSample", game.Element("Identity")!.Attribute("Name")!.Value);
            Assert.Equal("1.0.0.0", game.Element("Identity")!.Attribute("Version")!.Value);
            var exe = game.Element("ExecutableList")!.Element("Executable")!;
            Assert.Equal("PlatformerSample.exe", exe.Attribute("Name")!.Value);
            Assert.Equal("PC", exe.Attribute("TargetDeviceFamily")!.Value);
            Assert.Equal("Game", exe.Attribute("Id")!.Value);
            var visuals = game.Element("ShellVisuals")!;
            Assert.Equal("Platformer Sample", visuals.Attribute("DefaultDisplayName")!.Value);
            Assert.Equal(@"Assets\LargeLogo.png", visuals.Attribute("Square480x480Logo")!.Value);
            Assert.Matches("^#[0-9A-F]{6}$", visuals.Attribute("BackgroundColor")!.Value);

            p.Xbox.Console = XboxConsole.XboxOne;
            var console = XDocument.Parse(XboxPackage.MakeConfig(p, "Game.exe", BuildTarget.XboxConsole));
            Assert.Equal("XboxOne", console.Root!.Element("ExecutableList")!.Element("Executable")!.Attribute("TargetDeviceFamily")!.Value);
        }
        finally { try { Directory.Delete(temp, true); } catch { } }
    }

    [Fact]
    public void Settings_are_checked_before_building()
    {
        var temp = Temp();
        try
        {
            var p = CopySample(temp);
            Assert.DoesNotContain(XboxPackage.Validate(p, BuildTarget.XboxPC), i => i.IsError);
            p.Xbox.Version = "1.0";
            p.Xbox.Publisher = "Me";
            p.Xbox.IdentityName = "has spaces!";
            var errors = XboxPackage.Validate(p, BuildTarget.XboxPC).Where(i => i.IsError).Select(i => i.Message).ToList();
            Assert.Equal(3, errors.Count);
            var result = GameBuilder.Build(p, Path.Combine(temp, "out"), EditorPlayer, BuildTarget.XboxPC);
            Assert.False(result.Success);
        }
        finally { try { Directory.Delete(temp, true); } catch { } }
    }

    [Fact]
    public void Artwork_is_made_at_the_sizes_the_GDK_expects()
    {
        var temp = Temp();
        try
        {
            var p = CopySample(temp);
            p.Xbox.Logo = "Assets/Sprites/coin.png"; // 128 x 32: not square, so it's fitted on the background
            var layout = Path.Combine(temp, "layout");
            Directory.CreateDirectory(layout);
            XboxPackage.WriteLayoutFiles(p, layout, "Game.exe", BuildTarget.XboxPC);
            foreach (var (_, file, w, h) in XboxPackage.Artwork)
                Assert.Equal((w, h), PngSize(Path.Combine(layout, "Assets", file)));
            Assert.Contains(XboxPackage.Validate(p, BuildTarget.XboxPC), i => i.Message.Contains("isn't square"));

            // And with no logo at all, a placeholder.
            p.Xbox.Logo = "";
            XboxPackage.WriteLayoutFiles(p, layout, "Game.exe", BuildTarget.XboxPC);
            Assert.Equal((480, 480), PngSize(Path.Combine(layout, "Assets", "LargeLogo.png")));
        }
        finally { try { Directory.Delete(temp, true); } catch { } }
    }

    [Fact]
    public void Xbox_PC_build_makes_a_GDK_layout_and_scripts()
    {
        var temp = Temp();
        try
        {
            var p = CopySample(temp);
            var output = Path.Combine(temp, "out");
            // The bundled player stands in for the Windows one here (the layout is the same).
            var result = GameBuilder.Build(p, output, EditorPlayer, BuildTarget.XboxPC);
            Assert.True(result.Success, result.Message);
            var layout = Path.Combine(output, "Layout");
            Assert.True(File.Exists(Path.Combine(layout, "MicrosoftGame.config")));
            Assert.True(File.Exists(Path.Combine(layout, "Assets", "SplashScreen.png")));
            Assert.True(File.Exists(Path.Combine(layout, "game", "project.doop")));
            Assert.True(File.Exists(Path.Combine(layout, "game", "Library", "DoopScripts.dll")));
            Assert.True(File.Exists(Path.Combine(layout, "PlatformerSample")) || File.Exists(Path.Combine(layout, "PlatformerSample.exe")));
            var package = File.ReadAllText(Path.Combine(output, "package.cmd"));
            Assert.Contains("makepkg genmap /f chunks.xml /d Layout", package);
            Assert.Contains("makepkg pack /pc /f chunks.xml /lt /d Layout /pd Packages", package);
            Assert.Contains("\r\n", package); // Windows line endings
            Assert.Contains("wdapp install", File.ReadAllText(Path.Combine(output, "install-for-testing.cmd")));
            Assert.True(File.Exists(Path.Combine(output, "README.txt")));
            // Building again replaces the earlier build.
            Assert.True(GameBuilder.Build(p, output, EditorPlayer, BuildTarget.XboxPC).Success);
        }
        finally { try { Directory.Delete(temp, true); } catch { } }
    }

    [Fact]
    public void Console_build_needs_a_console_player_and_targets_the_console()
    {
        var temp = Temp();
        try
        {
            var p = CopySample(temp);
            var output = Path.Combine(temp, "out");
            var missing = GameBuilder.Build(p, output, null, BuildTarget.XboxConsole);
            Assert.False(missing.Success);
            Assert.Contains("console build of the player", missing.Message);

            // A stand-in for a licensed console player.
            var fakePlayer = Path.Combine(temp, "console-player");
            Directory.CreateDirectory(fakePlayer);
            File.WriteAllText(Path.Combine(fakePlayer, "DoopPlayer.exe"), "stand-in");
            var result = GameBuilder.Build(p, output, fakePlayer, BuildTarget.XboxConsole);
            Assert.True(result.Success, result.Message);
            var config = XDocument.Load(Path.Combine(output, "Layout", "MicrosoftGame.config"));
            Assert.Equal("Scarlett", config.Root!.Element("ExecutableList")!.Element("Executable")!.Attribute("TargetDeviceFamily")!.Value);
            Assert.Equal("PlatformerSample.exe", config.Root!.Element("ExecutableList")!.Element("Executable")!.Attribute("Name")!.Value);
            var package = File.ReadAllText(Path.Combine(output, "package.cmd"));
            Assert.Contains("makepkg pack /f chunks.xml /lt /d Layout /pd Packages", package);
            Assert.Contains("xbapp deploy Layout", File.ReadAllText(Path.Combine(output, "deploy-to-devkit.cmd")));
        }
        finally { try { Directory.Delete(temp, true); } catch { } }
    }

    [Fact]
    public void A_self_contained_Windows_player_can_be_prepared()
    {
        var result = PlayerProvider.GetPlayer("win-x64");
        Assert.True(result.Directory != null, result.Message);
        Assert.True(File.Exists(Path.Combine(result.Directory!, "DoopPlayer.exe")));
        Assert.True(File.Exists(Path.Combine(result.Directory!, "coreclr.dll")), "should include the .NET runtime");
        Assert.True(File.Exists(Path.Combine(result.Directory!, "SDL2.dll")));
        // Second time it's cached.
        Assert.Equal(result.Directory, PlayerProvider.GetPlayer("win-x64").Directory);
    }
}
