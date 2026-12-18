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
    /// <summary>1 is normal speed, 0.5 is slow motion, 0 pauses gameplay.</summary>
    public static float TimeScale { get; set; } = 1f;
    public static long FrameCount { get; internal set; }

    internal static void Reset()
    {
        DeltaTime = UnscaledDeltaTime = TotalTime = 0;
        TimeScale = 1f;
        FrameCount = 0;
    }
}
