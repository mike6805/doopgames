# Publishing to Xbox (PC and console)

doopGames prepares Xbox builds from **File > Build Game**. Pick **Xbox PC / Microsoft Store** or **Xbox console**, fill in the name and artwork, and build. The editor does the parts it can do anywhere. Microsoft's own tools do the final packaging on Windows.

| | Xbox PC (Microsoft Store, Xbox app, PC Game Pass) | Xbox Series X\|S and Xbox One |
|---|---|---|
| Who can do it | Anyone with a Partner Center account | Approved Xbox console developers |
| The game | A self-contained Windows build, made by the editor | A console build of the player, which you supply (see below) |
| Package format | `.msixvc` | `.xvc` |
| Packaging tools | Microsoft GDK, on Windows | Microsoft GDK with the Xbox extensions, on Windows |
| Testing | Install on your own PC with `wdapp` | Deploy to a dev kit with `xbapp` |

## What the editor makes

```
Builds/<Game> (Xbox PC)/
  Layout/                    everything that goes in the package
    <Game>.exe               the player, with the .NET runtime included
    MicrosoftGame.config     the game's identity, executable and artwork
    Assets/                  StoreLogo 100x100, Logo 150x150, SmallLogo 44x44,
                             LargeLogo 480x480, SplashScreen 1920x1080
    game/                    your project: scenes, assets, compiled scripts
  package.cmd                runs makepkg genmap + makepkg pack
  install-for-testing.cmd    (PC) installs the package with wdapp
  deploy-to-devkit.cmd       (console) runs the build on a dev kit with xbapp
  README.txt
```

The config file, the artwork sizes and the `makepkg` commands follow Microsoft's public GDK samples ([microsoft/Xbox-GDK-Samples](https://github.com/microsoft/Xbox-GDK-Samples)).

All five images are made from one square logo (480 x 480 or bigger). Without one, a placeholder is used so you can test packaging straight away. The splash screen is the logo on your background colour unless you pick your own 1920 x 1080 image.

## Xbox PC, step by step

1. **Build** in doopGames with the *Xbox PC / Microsoft Store* target. The first build prepares a self-contained Windows player, which takes about a minute; it's cached after that. If the editor runs on Linux or macOS, this still works: the Windows player is built for you.
2. On a **Windows PC**, install the **Microsoft GDK** (free from Microsoft) and the **Gaming Services** app from the Microsoft Store.
3. Run **`package.cmd`**. It creates `Packages\*.msixvc`. When the editor itself runs on Windows with the GDK installed, it packages straight after building.
4. Run **`install-for-testing.cmd`**, then start the game from the Start menu to check it.
5. To publish:
   - Create the game in **Partner Center**.
   - Copy its identity name, publisher, Title ID, MSA App ID and Store ID into *Build Game > Store identity*.
   - Raise the version for every upload, then build, package and upload the `.msixvc`.

`package.cmd` uses `/lt` (a test key), as Microsoft's samples do. For Partner Center uploads, the GDK documentation recommends packaging with a stable key instead. Check the `makepkg` page of the current GDK docs before your first upload.

## Xbox consoles

Console builds need:

- **Approved Xbox console developer access** from Microsoft. Today's MonoGame and Microsoft documentation describe applying for verification by email; check the current process with Microsoft, as it may have changed.
- **MonoGame's Xbox platform**: its console code is private and is only shared once Microsoft has approved you.
- The **GDK with the Xbox extensions**, Visual Studio with the C++ workload, and a **dev kit**.

doopGames can't ship any of that, so it leaves one slot open: the **console player**. Once you have MonoGame's Xbox platform, build `src/DoopGames.Player` against it so the output contains `DoopPlayer.exe`. Point *Build Game > Console > Console player* at that folder. The engine itself has no console-specific code: the player just loads the project from the `game` folder next to it.

Then:

1. Choose *Xbox Series X|S* or *Xbox One*, and **Build**.
2. Run **`deploy-to-devkit.cmd`** to run the loose build on your dev kit.
3. Run **`package.cmd`** for an `.xvc` to install with `xbapp install` or submit.

## Making a game console-ready

The certification requirements themselves are shared with registered developers, not published. These habits are a good start, and the engine already helps with several:

- **Play with a controller only.** Input already maps keyboard and gamepad to the same `Horizontal`, `Vertical`, `Jump` and `Fire` actions.
- **Keep text and important things away from the screen edges.** TVs can crop the edges.
- **Handle a controller disconnecting**, for example by pausing.
- **Don't show a Quit button on console.**

## What hasn't been tried yet

Microsoft's tools only run on Windows, and doopGames was developed on Linux. These parts are tested:

- **Generated config:** checked against the format of Microsoft's samples.
- **Artwork:** each image is checked at its exact size.
- **Build layout:** the folder structure and scripts.
- **Windows player:** builds as a real, self-contained Windows executable.

These are not:

- running `package.cmd` with the real GDK
- installing the package with `wdapp`
- starting the Windows build on a real PC

Please report anything that fails at those steps.

Xbox services (sign-in, achievements, cloud saves) need the GDK's runtime and aren't wired into the engine yet. The IDs you enter are already written into the config for when they are.
