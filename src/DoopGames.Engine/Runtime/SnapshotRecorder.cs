namespace DoopGames.Runtime;

/// <summary>
/// Keeps the last few seconds of a playing scene, one snapshot per frame, for rewinding.
/// Oldest snapshots are dropped once <see cref="Capacity"/> is reached.
/// </summary>
public sealed class SnapshotRecorder
{
    private readonly SceneSnapshot?[] _ring;
    private int _start, _count;

    public SnapshotRecorder(int capacity = 600) => _ring = new SceneSnapshot?[Math.Max(2, capacity)];

    /// <summary>How many frames are kept (600 = 10 seconds at 60 fps).</summary>
    public int Capacity => _ring.Length;
    public int Count => _count;

    /// <summary>The snapshot at <paramref name="index"/>, 0 being the oldest kept.</summary>
    public SceneSnapshot this[int index] =>
        (uint)index < (uint)_count ? _ring[(_start + index) % _ring.Length]! : throw new ArgumentOutOfRangeException(nameof(index));

    /// <summary>Game seconds covered by the recording.</summary>
    public float Seconds => _count < 2 ? 0 : this[_count - 1].Time - this[0].Time;

    public void Record(Scene scene)
    {
        var snapshot = scene.CaptureSnapshot();
        if (_count == _ring.Length)
        {
            _ring[_start] = snapshot;
            _start = (_start + 1) % _ring.Length;
        }
        else _ring[(_start + _count++) % _ring.Length] = snapshot;
    }

    /// <summary>Forgets everything after <paramref name="index"/> (the game is continuing from there on a new path).</summary>
    public void TruncateAfter(int index)
    {
        int keep = Math.Clamp(index + 1, 0, _count);
        for (int i = keep; i < _count; i++) _ring[(_start + i) % _ring.Length] = null;
        _count = keep;
    }

    public void Clear()
    {
        Array.Clear(_ring);
        _start = _count = 0;
    }
}
