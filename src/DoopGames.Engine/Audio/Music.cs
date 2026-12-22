using DoopGames.Assets;
using Microsoft.Xna.Framework.Audio;

namespace DoopGames.Audio;

/// <summary>
/// Background music, streamed from disk a moment at a time, so long tracks use almost no memory.
/// Plays .ogg and .wav files, loops without a gap, and fades and crossfades.
/// <code>
/// Music.Play("Assets/Music/theme.ogg");                 // loop it
/// Music.Play("Assets/Music/boss.ogg", fadeSeconds: 2);  // crossfade from the current track
/// Music.Stop(fadeSeconds: 1);
/// Music.Volume = 0.5f;  Music.Muted = true;
/// </code>
/// Music keeps playing when scenes change. The editor stops it when you press Stop.
/// </summary>
public static class Music
{
    private static readonly List<MusicTrack> Tracks = new();
    private static MusicTrack? _current;
    private static bool _warnedNoAudio;

    /// <summary>Where relative paths are looked up (the running game's project). Set by the runtime.</summary>
    public static AssetManager? Assets { get; set; }

    /// <summary>Overall music volume, 0 to 1.</summary>
    public static float Volume { get; set; } = 1f;

    public static bool Muted { get; set; }

    /// <summary>The track playing (or fading in), relative to the project, or null.</summary>
    public static string? Current => _current?.Path;

    public static bool IsPlaying => _current is { Finished: false };
    public static bool IsPaused { get; private set; }

    /// <summary>Seconds into the current track.</summary>
    public static double Position => _current?.PositionSeconds ?? 0;

    /// <summary>Length of the current track in seconds (0 if unknown).</summary>
    public static double Length => _current?.Decoder.Duration.TotalSeconds ?? 0;

    /// <summary>
    /// Plays a track. If one is already playing, it fades out while the new one fades in over
    /// <paramref name="fadeSeconds"/> (0 = switch at once). Playing the track that's already on does nothing,
    /// unless <paramref name="restart"/> is set.
    /// </summary>
    public static void Play(string path, bool loop = true, float fadeSeconds = 0, float volume = 1f, bool restart = false)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        if (!restart && _current is { Finished: false } playing && SamePath(playing.Path, path))
        {
            playing.FadeTo(volume, fadeSeconds);
            playing.Loop = loop;
            return;
        }
        var full = Assets?.GetFullPath(path) ?? Path.GetFullPath(path);
        if (!File.Exists(full))
        {
            Log.Warn($"Music not found: {path}");
            return;
        }
        MusicTrack track;
        try { track = new MusicTrack(path, AudioDecoder.Open(full), loop); }
        catch (Exception ex)
        {
            Log.Warn($"Can't play {path}: {ex.Message}");
            return;
        }
        if (!track.HasAudio && !_warnedNoAudio)
        {
            _warnedNoAudio = true;
            Log.Warn("No audio device found, so music is muted.");
        }

        _current?.FadeTo(0, fadeSeconds, thenStop: true);
        track.Gain = fadeSeconds > 0 ? 0 : volume;
        track.FadeTo(volume, fadeSeconds);
        Tracks.Add(track);
        _current = track;
        IsPaused = false;
        Update(0);
    }

    /// <summary>Stops the music, fading out over <paramref name="fadeSeconds"/>.</summary>
    public static void Stop(float fadeSeconds = 0)
    {
        _current?.FadeTo(0, fadeSeconds, thenStop: true);
        _current = null;
        if (fadeSeconds <= 0) Update(0);
    }

    public static void Pause()
    {
        IsPaused = true;
        foreach (var t in Tracks) t.SetPaused(true);
    }

    public static void Resume()
    {
        IsPaused = false;
        foreach (var t in Tracks) t.SetPaused(false);
    }

    /// <summary>Stops everything at once and frees it (the editor calls this when play mode ends).</summary>
    public static void StopAll()
    {
        foreach (var t in Tracks) t.Dispose();
        Tracks.Clear();
        _current = null;
        IsPaused = false;
    }

    /// <summary>Keeps the streams fed and fades moving. The runtime calls this every frame with real (unscaled) time.</summary>
    public static void Update(float deltaSeconds)
    {
        // MonoGame only recycles played stream buffers here (normally inside Game.Update); doing it ourselves too
        // keeps music working wherever Update is called from. It's harmless to run more than once a frame.
        if (Tracks.Count > 0)
        {
            try { Microsoft.Xna.Framework.FrameworkDispatcher.Update(); }
            catch (NoAudioHardwareException) { }
        }
        float master = Muted ? 0 : Math.Clamp(Volume, 0, 1);
        for (int i = Tracks.Count - 1; i >= 0; i--)
        {
            var t = Tracks[i];
            if (!IsPaused) t.Update(deltaSeconds, master);
            else t.ApplyVolume(master);
            if (t.Finished)
            {
                t.Dispose();
                Tracks.RemoveAt(i);
                if (_current == t) _current = null;
            }
        }
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(a.Replace('\\', '/'), b.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase);
}

/// <summary>One streaming track: a decoder feeding a DynamicSoundEffectInstance in small buffers.</summary>
internal sealed class MusicTrack : IDisposable
{
    private const float BufferSeconds = 0.1f;
    private const int BuffersAhead = 3;

    private readonly DynamicSoundEffectInstance? _instance;
    private readonly float[] _floats;
    private readonly byte[] _bytes;
    private float _target, _fadeSpeed;
    private bool _stopAfterFade, _ended;
    private long _framesSubmitted;

    public MusicTrack(string path, AudioDecoder decoder, bool loop)
    {
        Path = path;
        Decoder = decoder;
        Loop = loop;
        int frames = Math.Max(256, (int)(decoder.SampleRate * BufferSeconds));
        _floats = new float[frames * decoder.Channels];
        _bytes = new byte[_floats.Length * 2];
        if (decoder.Channels is 1 or 2)
        {
            try { _instance = new DynamicSoundEffectInstance(decoder.SampleRate, decoder.Channels == 1 ? AudioChannels.Mono : AudioChannels.Stereo); }
            catch (NoAudioHardwareException) { }
            catch (TypeInitializationException) { } // OpenAL couldn't start at all
        }
    }

    public string Path { get; }
    public AudioDecoder Decoder { get; }
    public bool Loop { get; set; }
    public float Gain { get; set; } = 1;
    public bool HasAudio => _instance != null;
    public bool Finished { get; private set; }

    /// <summary>Seconds of audio played so far (approximate: what's been handed to the sound system, less what's queued).</summary>
    public double PositionSeconds
    {
        get
        {
            long queued = (_instance?.PendingBufferCount ?? 0) * (long)(_floats.Length / Decoder.Channels);
            long frames = Math.Max(0, _framesSubmitted - queued);
            if (Decoder.TotalFrames > 0 && Loop) frames %= Decoder.TotalFrames;
            return frames / (double)Decoder.SampleRate;
        }
    }

    public void FadeTo(float volume, float seconds, bool thenStop = false)
    {
        _target = Math.Clamp(volume, 0, 1);
        _stopAfterFade = thenStop;
        _fadeSpeed = seconds <= 0 ? float.PositiveInfinity : Math.Max(Math.Abs(_target - Gain), 0.001f) / seconds;
    }

    public void SetPaused(bool paused)
    {
        if (_instance == null) return;
        if (paused && _instance.State == SoundState.Playing) _instance.Pause();
        else if (!paused && _instance.State == SoundState.Paused) _instance.Resume();
    }

    public void Update(float dt, float master)
    {
        // Fade.
        if (Gain != _target)
        {
            float step = float.IsPositiveInfinity(_fadeSpeed) ? 1 : _fadeSpeed * dt;
            Gain = Gain < _target ? Math.Min(_target, Gain + step) : Math.Max(_target, Gain - step);
        }
        if (_stopAfterFade && Gain <= 0) { Finished = true; return; }
        ApplyVolume(master);

        // Keep a few buffers queued. Looping rewinds the decoder inside a buffer, so there's no gap.
        if (_instance == null)
        {
            // No audio device: just keep time, so Position and the end of the track still work.
            _framesSubmitted += (long)(dt * Decoder.SampleRate);
            if (!Loop && Decoder.TotalFrames > 0 && _framesSubmitted >= Decoder.TotalFrames) Finished = true;
            return;
        }
        while (!_ended && _instance.PendingBufferCount < BuffersAhead)
        {
            int filled = Fill();
            if (filled == 0) { _ended = true; break; }
            int bytes = AudioDecoder.ToPcm16(_floats, filled, _bytes, 1f);
            _instance.SubmitBuffer(_bytes, 0, bytes);
            _framesSubmitted += filled / Decoder.Channels;
        }
        if (_instance.State == SoundState.Stopped && !_ended) _instance.Play();
        if (_ended && _instance.PendingBufferCount == 0) Finished = true;
    }

    private int Fill()
    {
        int filled = 0;
        bool rewound = false;
        while (filled < _floats.Length)
        {
            int n = Decoder.Read(_floats, filled, _floats.Length - filled);
            if (n > 0) { filled += n; rewound = false; continue; }
            if (!Loop || rewound) break; // end of track (or an empty file)
            Decoder.Rewind();
            rewound = true;
        }
        return filled;
    }

    public void ApplyVolume(float master)
    {
        if (_instance != null) _instance.Volume = Math.Clamp(Gain * master, 0, 1);
    }

    public void Dispose()
    {
        try
        {
            _instance?.Stop();
            _instance?.Dispose();
        }
        catch (ObjectDisposedException) { }
        Decoder.Dispose();
    }
}
