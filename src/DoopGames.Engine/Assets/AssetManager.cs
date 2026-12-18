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
    private readonly HashSet<string> _reportedMissing = new(StringComparer.OrdinalIgnoreCase);
    private Texture2D? _missing;

    public AssetManager(GraphicsDevice? graphicsDevice, string rootDirectory)
    {
        GraphicsDevice = graphicsDevice;
        RootDirectory = Path.GetFullPath(rootDirectory);
    }

    public GraphicsDevice? GraphicsDevice { get; }
    public string RootDirectory { get; }

    public static readonly string[] TextureExtensions = { ".png", ".jpg", ".jpeg", ".bmp", ".gif" };
    public static readonly string[] SoundExtensions = { ".wav", ".ogg" };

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
                if (full.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase))
                    sound = SoundEffect.FromFile(full);
                else
                {
                    using var stream = File.OpenRead(full);
                    sound = SoundEffect.FromStream(stream);
                }
            }
            else Log.Warn($"Sound not found: {relativePath}");
        }
        catch (Exception ex)
        {
            Log.Exception(ex, $"Loading sound {relativePath}");
        }
        _sounds[relativePath] = sound;
        return sound;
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
        _reportedMissing.Remove(relativePath);
    }

    public void InvalidateAll()
    {
        foreach (var key in _textures.Keys.ToArray()) Invalidate(key);
        foreach (var key in _sounds.Keys.ToArray()) Invalidate(key);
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
