using Microsoft.Xna.Framework;

namespace DoopGames;

/// <summary>What the player sees. The first active camera in the scene is the main camera.</summary>
[AddComponentMenu("Rendering/Camera")]
[DisallowMultiple]
public sealed class Camera : Component
{
    [Tooltip("How many world pixels fit vertically on screen. The width follows the window's aspect ratio.")]
    public float ViewHeight { get; set; } = 720f;

    [Range(0.1f, 10f)]
    public float Zoom { get; set; } = 1f;

    public Color BackgroundColor { get; set; } = new(30, 30, 46);

    /// <summary>Screen pixels per world pixel for a given viewport.</summary>
    public float GetScale(Vector2 viewportSize) => viewportSize.Y / MathF.Max(1f, ViewHeight) * MathF.Max(0.001f, Zoom);

    /// <summary>World → screen matrix for a viewport of the given size.</summary>
    public Matrix GetViewMatrix(Vector2 viewportSize) =>
        CreateView(Transform.Position, Transform.RotationRadians, GetScale(viewportSize), viewportSize);

    public static Matrix CreateView(Vector2 position, float rotation, float scale, Vector2 viewportSize) =>
        Matrix.CreateTranslation(-position.X, -position.Y, 0)
        * Matrix.CreateRotationZ(-rotation)
        * Matrix.CreateScale(scale, scale, 1)
        * Matrix.CreateTranslation(MathF.Round(viewportSize.X / 2f), MathF.Round(viewportSize.Y / 2f), 0);

    public Vector2 ScreenToWorld(Vector2 screen, Vector2 viewportSize) =>
        Vector2.Transform(screen, Matrix.Invert(GetViewMatrix(viewportSize)));

    public Vector2 WorldToScreen(Vector2 world, Vector2 viewportSize) =>
        Vector2.Transform(world, GetViewMatrix(viewportSize));

    /// <summary>The world-space rectangle this camera shows for a given aspect ratio (width / height).</summary>
    public Vector2[] GetWorldCorners(float aspect)
    {
        float h = ViewHeight / MathF.Max(0.001f, Zoom);
        var half = new Vector2(h * aspect, h) / 2;
        var p = Transform.Position;
        float r = Transform.RotationRadians;
        return new[]
        {
            p + MathUtil.Rotate(new Vector2(-half.X, -half.Y), r),
            p + MathUtil.Rotate(new Vector2(half.X, -half.Y), r),
            p + MathUtil.Rotate(new Vector2(half.X, half.Y), r),
            p + MathUtil.Rotate(new Vector2(-half.X, half.Y), r),
        };
    }

    /// <summary>The camera the game renders through: the first active camera in hierarchy order.</summary>
    public static Camera? FindMain(Scene scene)
    {
        foreach (var go in scene.HierarchyOrder())
        {
            if (!go.ActiveInHierarchy) continue;
            var cam = go.GetComponent<Camera>();
            if (cam is { Enabled: true }) return cam;
        }
        return null;
    }
}
