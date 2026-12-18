using Microsoft.Xna.Framework.Audio;

namespace DoopGames;

/// <summary>Plays a sound file (WAV or OGG).</summary>
[AddComponentMenu("Audio/Audio Source")]
public sealed class AudioSource : Component
{
    private SoundEffectInstance? _instance;

    [AssetPath(AssetKind.Sound)]
    public string Clip { get; set; } = "";

    [Range(0, 1)] public float Volume { get; set; } = 1f;
    [Range(-1, 1)] public float Pitch { get; set; }
    public bool Loop { get; set; }
    public bool PlayOnStart { get; set; } = true;

    public bool IsPlaying => _instance?.State == SoundState.Playing;

    public override void Start()
    {
        if (PlayOnStart) Play();
    }

    /// <summary>Plays the clip, restarting it if it was already playing.</summary>
    public void Play()
    {
        try
        {
            Stop();
            var sound = Scene?.Assets?.GetSound(Clip);
            if (sound == null) return;
            _instance = sound.CreateInstance();
            _instance.Volume = Volume;
            _instance.Pitch = Pitch;
            _instance.IsLooped = Loop;
            _instance.Play();
        }
        catch (Exception ex) when (ex is NoAudioHardwareException or InstancePlayLimitException)
        {
            Log.Warn($"Audio unavailable: {ex.Message}");
        }
    }

    /// <summary>Fire-and-forget: plays a sound once without interrupting this source's clip.</summary>
    public void PlayOneShot(string clip, float volume = 1f)
    {
        try { Scene?.Assets?.GetSound(clip)?.Play(volume * Volume, Pitch, 0f); }
        catch (Exception ex) when (ex is NoAudioHardwareException or InstancePlayLimitException) { }
    }

    public void Stop()
    {
        _instance?.Stop();
        _instance?.Dispose();
        _instance = null;
    }

    public override void OnDisable() => Stop();
}
