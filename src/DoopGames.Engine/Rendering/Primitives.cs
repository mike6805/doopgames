using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace DoopGames.Rendering;

/// <summary>Shared 1x1 white pixel and soft circle textures, used to draw shapes and gizmos.</summary>
public sealed class Primitives
{
    private static readonly ConditionalWeakTable<GraphicsDevice, Primitives> Cache = new();

    public Texture2D Pixel { get; }
    public Texture2D Circle { get; }

    private Primitives(GraphicsDevice gd)
    {
        Pixel = new Texture2D(gd, 1, 1);
        Pixel.SetData(new[] { Color.White });

        const int size = 256;
        Circle = new Texture2D(gd, size, size);
        var data = new Color[size * size];
        float r = size / 2f;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(r));
                float a = Math.Clamp(r - d, 0f, 1f); // 1px anti-aliased edge
                data[y * size + x] = Color.White * a;
            }
        Circle.SetData(data);
    }

    public static Primitives For(GraphicsDevice gd) => Cache.GetValue(gd, static g => new Primitives(g));
}
