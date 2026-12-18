using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;

namespace DoopGames.Platform;

/// <summary>
/// Reads the mouse position from SDL's event-driven, window-relative state.
/// MonoGame's DesktopGL <c>Mouse.GetState()</c> uses SDL's *global* pointer query, which can go stale
/// while a button is held on some X11/XWayland setups - exactly when you're dragging something.
/// Falls back to MonoGame when SDL isn't available.
/// </summary>
public static unsafe class SdlMouse
{
    private static readonly delegate* unmanaged[Cdecl]<int*, int*, uint> GetMouseState = Resolve();

    private static delegate* unmanaged[Cdecl]<int*, int*, uint> Resolve()
    {
        string[] names = OperatingSystem.IsWindows() ? new[] { "SDL2.dll", "SDL2" }
            : OperatingSystem.IsMacOS() ? new[] { "libSDL2-2.0.0.dylib", "libSDL2.dylib" }
            : new[] { "libSDL2-2.0.so.0", "libSDL2.so" };
        foreach (var name in names)
        {
            try
            {
                if (NativeLibrary.TryLoad(name, typeof(Game).Assembly, null, out var lib)
                    && NativeLibrary.TryGetExport(lib, "SDL_GetMouseState", out var fn))
                    return (delegate* unmanaged[Cdecl]<int*, int*, uint>)fn;
            }
            catch { /* try the next name */ }
        }
        return null;
    }

    public static bool Available => GetMouseState != null;

    /// <summary>Mouse position relative to the focused window, if SDL can tell us.</summary>
    public static bool TryGetPosition(out Point position)
    {
        if (GetMouseState == null) { position = default; return false; }
        int x, y;
        GetMouseState(&x, &y);
        position = new Point(x, y);
        return true;
    }
}
