namespace DoopGames;

/// <summary>Frame timing. Read <see cref="DeltaTime"/> in Update to make movement frame-rate independent.</summary>
public static class Time
{
    /// <summary>Seconds since the last frame, scaled by <see cref="TimeScale"/>.</summary>
    public static float DeltaTime { get; internal set; }
    /// <summary>Seconds since the last frame, ignoring <see cref="TimeScale"/>.</summary>
    public static float UnscaledDeltaTime { get; internal set; }
    /// <summary>Scaled seconds since the scene started playing.</summary>
    public static float TotalTime { get; internal set; }
    /// <summary>The fixed step used for physics and FixedUpdate, in seconds.</summary>
    public static float FixedDeltaTime { get; set; } = 1f / 60f;

    /// <summary>
    /// With a fixed timestep: how far the screen is between the last two steps (0..1). Drawing blends transforms by it,
    /// so motion looks smooth on any refresh rate. Custom renderers can use it for their own blending.
    /// </summary>
    public static float InterpolationAlpha { get; internal set; } = 1f;
    /// <summary>1 is normal speed, 0.5 is slow motion, 0 pauses gameplay.</summary>
    public static float TimeScale { get; set; } = 1f;
    public static long FrameCount { get; internal set; }

    internal static void Reset()
    {
        DeltaTime = UnscaledDeltaTime = TotalTime = 0;
        TimeScale = 1f;
        FrameCount = 0;
        InterpolationAlpha = 1f;
    }
}
