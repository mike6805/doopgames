namespace DoopGames.Audio;

/// <summary>
/// Plays background music when the scene starts, with no code. The music carries on into the next scene;
/// put a Music Player with a different track there to crossfade to it (or one with no track to fade out).
/// </summary>
[AddComponentMenu("Audio/Music Player")]
public sealed class MusicPlayer : Component
{
    [AssetPath(AssetKind.Sound), Tooltip("An .ogg or .wav file. It's streamed, so long tracks are fine. Empty = stop the music.")]
    public string Track { get; set; } = "";

    public bool Loop { get; set; } = true;

    [Range(0, 1)]
    public float Volume { get; set; } = 1f;

    [Range(0, 5), Tooltip("Seconds to fade in (and to fade out any music already playing).")]
    public float FadeSeconds { get; set; } = 1f;

    [Tooltip("Restart the track even if it's already playing (e.g. when the scene reloads).")]
    public bool RestartIfPlaying { get; set; }

    public override void Start()
    {
        Music.Assets ??= Scene?.Assets;
        if (string.IsNullOrWhiteSpace(Track)) Music.Stop(FadeSeconds);
        else Music.Play(Track, Loop, FadeSeconds, Volume, RestartIfPlaying);
    }
}
