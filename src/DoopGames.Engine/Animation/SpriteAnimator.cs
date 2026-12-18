namespace DoopGames;

/// <summary>Plays frames of a sprite sheet on the SpriteRenderer.</summary>
[AddComponentMenu("Rendering/Sprite Animator")]
[RequireComponent(typeof(SpriteRenderer))]
[ExecuteInEditMode]
public sealed class SpriteAnimator : Component
{
    public int FirstFrame;
    public int LastFrame = 3;
    [Range(1, 60)] public float FramesPerSecond = 8f;
    public bool Loop = true;
    public bool PreviewInEditor = true;

    private float _time;

    public override void Update()
    {
        if (Scene is { IsEditMode: true } && !PreviewInEditor) return;
        var sr = GetComponent<SpriteRenderer>();
        if (sr == null) return;
        int count = Math.Max(1, LastFrame - FirstFrame + 1);
        _time += Time.DeltaTime;
        int index = (int)(_time * FramesPerSecond);
        index = Loop ? index % count : Math.Min(index, count - 1);
        sr.Frame = FirstFrame + index;
    }
}
