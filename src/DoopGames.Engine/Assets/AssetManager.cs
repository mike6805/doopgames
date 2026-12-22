using FontStashSharp;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Graphics;

namespace DoopGames.Assets;

/// <summary>
/// Loads project files (PNG/JPG images, WAV/OGG sounds, text) straight from disk at runtime,
/// so there is no content-pipeline build step. Paths are relative to the project folder, e.g. "Assets/player.png".
/// </summary>
public sealed class AssetManager : IDisposable
{
    private readonly Dictionary<string, Texture2D> _textures = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, SoundEffect?> _sounds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, AnimatorController?> _controllers = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, FontSystem> _fonts = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _reportedMissing = new(StringComparer.OrdinalIgnoreCase);
    private Texture2D? _missing;
    private static bool _warnedNoAudio;

    public AssetManager(GraphicsDevice? graphicsDevice, string rootDirectory)
    {
        GraphicsDevice = graphicsDevice;
        RootDirectory = Path.GetFullPath(rootDirectory);
    }

    public GraphicsDevice? GraphicsDevice { get; }
    public string RootDirectory { get; }

    public static readonly string[] TextureExtensions = { ".png", ".jpg", ".jpeg", ".bmp", ".gif" };
    public static readonly string[] SoundExtensions = { ".wav", ".ogg" };
    public static readonly string[] FontExtensions = { ".ttf", ".otf" };

    public string GetFullPath(string relativePath) => Path.GetFullPath(Path.Combine(RootDirectory, relativePath));

    public string ToRelativePath(string fullPath) =>
        Path.GetRelativePath(RootDirectory, fullPath).Replace('\\', '/');

    public bool Exists(string relativePath) => !string.IsNullOrEmpty(relativePath) && File.Exists(GetFullPath(relativePath));

    /// <summary>Loads (and caches) a texture. Returns a magenta placeholder if the file is missing.</summary>
    public Texture2D? GetTexture(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || GraphicsDevice == null) return null;
        if (_textures.TryGetValue(relativePath, out var cached)) return cached;

        var full = GetFullPath(relativePath);
        if (!File.Exists(full))
        {
            if (_reportedMissing.Add(relativePath)) Log.Warn($"Texture not found: {relativePath}");
            return MissingTexture;
        }
        try
        {
            using var stream = File.OpenRead(full);
            var tex = Texture2D.FromStream(GraphicsDevice, stream, DefaultColorProcessors.PremultiplyAlpha);
            tex.Name = relativePath;
            _textures[relativePath] = tex;
            return tex;
        }
        catch (Exception ex)
        {
            Log.Exception(ex, $"Loading texture {relativePath}");
            _textures[relativePath] = MissingTexture;
            return MissingTexture;
        }
    }

    /// <summary>Loads (and caches) a sound effect. Returns null if it can't be loaded.</summary>
    public SoundEffect? GetSound(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath)) return null;
        if (_sounds.TryGetValue(relativePath, out var cached)) return cached;
        SoundEffect? sound = null;
        var full = GetFullPath(relativePath);
        try
        {
            if (File.Exists(full))
            {
                // MonoGame only reads WAV, so Ogg Vorbis is decoded by the engine. WAV formats MonoGame
                // rejects (24-bit, float) are decoded by the engine too.
                if (full.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase))
                    sound = Audio.AudioDecoder.LoadSoundEffect(full);
                else
                {
                    try
                    {
                        using var stream = File.OpenRead(full);
                        sound = SoundEffect.FromStream(stream);
                    }
                    catch (Exception ex) when (ex is ArgumentException or NotSupportedException or InvalidDataException)
                    {
                        sound = Audio.AudioDecoder.LoadSoundEffect(full);
                    }
                }
            }
            else Log.Warn($"Sound not found: {relativePath}");
        }
        catch (NoAudioHardwareException)
        {
            // No sound device (a server, a muted VM): play silently instead of reporting every sound as an error.
            if (!_warnedNoAudio) Log.Warn("No audio device found, so sounds are muted.");
            _warnedNoAudio = true;
        }
        catch (Exception ex)
        {
            Log.Exception(ex, $"Loading sound {relativePath}");
        }
        _sounds[relativePath] = sound;
        return sound;
    }

    /// <summary>
    /// Loads (and caches) a TrueType/OpenType font. An empty path, or a missing file, gives the built-in font.
    /// Get a sized font from the result with <c>GetFont(size)</c>.
    /// </summary>
    public FontSystem GetFont(string? relativePath)
    {
        var key = string.IsNullOrWhiteSpace(relativePath) ? "" : relativePath;
        if (_fonts.TryGetValue(key, out var cached)) return cached;
        FontSystem? fonts = null;
        if (key.Length > 0)
        {
            var full = GetFullPath(key);
            if (File.Exists(full))
            {
                try { fonts = CreateFontSystem(File.ReadAllBytes(full)); }
                catch (Exception ex) { Log.Exception(ex, $"Loading font {key}"); }
            }
            else if (_reportedMissing.Add(key)) Log.Warn($"Font not found: {key}");
        }
        if (fonts == null)
        {
            if (key.Length > 0) return GetFont(""); // fall back without caching, so the file is picked up once it appears
            fonts = CreateFontSystem(DefaultFontData);
        }
        _fonts[key] = fonts;
        return fonts;
    }

    private static byte[]? _defaultFontData;

    /// <summary>The bytes of the built-in font (DejaVu Sans).</summary>
    public static byte[] DefaultFontData
    {
        get
        {
            if (_defaultFontData != null) return _defaultFontData;
            using var stream = typeof(AssetManager).Assembly.GetManifestResourceStream("DoopGames.DefaultFont.ttf")!;
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            return _defaultFontData = ms.ToArray();
        }
    }

    private static FontSystem CreateFontSystem(byte[] data)
    {
        // Rendering glyphs at twice the size keeps text sharp when the camera zooms in.
        var fonts = new FontSystem(new FontSystemSettings { FontResolutionFactor = 2f, KernelWidth = 2, KernelHeight = 2 });
        fonts.AddFont(data);
        return fonts;
    }

    /// <summary>Loads (and caches) a .animator file. Returns null if it's missing or broken.</summary>
    public AnimatorController? GetAnimatorController(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath)) return null;
        if (_controllers.TryGetValue(relativePath, out var cached)) return cached;
        AnimatorController? controller = null;
        try
        {
            var text = ReadText(relativePath);
            if (text != null) controller = AnimatorController.FromJson(text);
            else if (_reportedMissing.Add(relativePath)) Log.Warn($"Animator controller not found: {relativePath}");
        }
        catch (Exception ex) { Log.Exception(ex, $"Loading {relativePath}"); }
        _controllers[relativePath] = controller;
        return controller;
    }

    public string? ReadText(string relativePath)
    {
        var full = GetFullPath(relativePath);
        return File.Exists(full) ? File.ReadAllText(full) : null;
    }

    /// <summary>Forgets a cached file so it is reloaded next time (the editor calls this when a file changes).</summary>
    public void Invalidate(string relativePath)
    {
        relativePath = relativePath.Replace('\\', '/');
        if (_textures.Remove(relativePath, out var tex) && tex != _missing) tex.Dispose();
        if (_sounds.Remove(relativePath, out var snd)) snd?.Dispose();
        if (_fonts.Remove(relativePath, out var font)) font.Dispose();
        _controllers.Remove(relativePath);
        _reportedMissing.Remove(relativePath);
    }

    public void InvalidateAll()
    {
        foreach (var key in _textures.Keys.ToArray()) Invalidate(key);
        foreach (var key in _sounds.Keys.ToArray()) Invalidate(key);
        foreach (var key in _fonts.Keys.ToArray()) Invalidate(key);
        foreach (var key in _controllers.Keys.ToArray()) Invalidate(key);
    }

    private Texture2D MissingTexture
    {
        get
        {
            if (_missing != null) return _missing;
            _missing = new Texture2D(GraphicsDevice!, 8, 8);
            var data = new Color[64];
            for (int i = 0; i < 64; i++) data[i] = ((i % 8) / 4 + (i / 8) / 4) % 2 == 0 ? Color.Magenta : Color.Black;
            _missing.SetData(data);
            return _missing;
        }
    }

    public void Dispose()
    {
        InvalidateAll();
        _missing?.Dispose();
    }
}
