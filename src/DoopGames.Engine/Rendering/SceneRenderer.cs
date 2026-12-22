using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace DoopGames.Rendering;

/// <summary>Draws a scene through a view matrix. Used by both the game and the editor.</summary>
public static class SceneRenderer
{
    private static readonly List<(Renderer r, int index)> Buffer = new();

    /// <summary>All renderers that would draw, in draw order.</summary>
    public static List<Renderer> CollectRenderers(Scene scene)
    {
        Buffer.Clear();
        int i = 0;
        foreach (var go in scene.HierarchyOrder())
        {
            if (!go.ActiveInHierarchy) continue;
            foreach (var c in go.Components)
                if (c is Renderer { Enabled: true } r) Buffer.Add((r, i++));
        }
        Buffer.Sort((a, b) =>
        {
            int c = a.r.SortingLayer.CompareTo(b.r.SortingLayer);
            if (c != 0) return c;
            c = a.r.OrderInLayer.CompareTo(b.r.OrderInLayer);
            return c != 0 ? c : a.index.CompareTo(b.index);
        });
        return Buffer.Select(b => b.r).ToList();
    }

    /// <summary>Draws every renderer in the scene. <c>pixelArt</c> uses point sampling (crisp pixels) instead of smooth filtering.</summary>
    public static void Draw(Scene scene, GraphicsDevice gd, SpriteBatch batch, Matrix view, float pixelSize, bool pixelArt, bool gizmos = false)
    {
        var ctx = new RenderContext
        {
            GraphicsDevice = gd,
            SpriteBatch = batch,
            Assets = scene.Assets,
            View = view,
            PixelSize = pixelSize,
        };
        SamplerState? current = null;
        foreach (var r in CollectRenderers(scene))
        {
            if (!r.UsesSpriteBatch)
            {
                // Draws on its own (e.g. a canvas): finish the sprites queued so far first, to keep the order.
                if (current != null) { batch.End(); current = null; }
                try { r.Draw(ctx); }
                catch (Exception ex) { Log.Exception(ex, $"{r.GetType().Name}.Draw on '{r.GameObject.Name}'"); }
                continue;
            }
            // Restart the batch only when the sampling mode changes, so draw order is kept.
            var sampler = pixelArt && !r.AlwaysSmooth ? SamplerState.PointClamp : SamplerState.LinearClamp;
            if (sampler != current)
            {
                if (current != null) batch.End();
                batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, sampler, DepthStencilState.None, RasterizerState.CullNone, null, view);
                current = sampler;
            }
            try { r.Draw(ctx); }
            catch (Exception ex) { Log.Exception(ex, $"{r.GetType().Name}.Draw on '{r.GameObject.Name}'"); }
        }
        if (current != null) batch.End();

        if (gizmos) DrawGizmos(scene, ctx, null);
    }

    /// <summary>Calls OnDrawGizmos on every active component.</summary>
    public static void DrawGizmos(Scene scene, RenderContext ctx, Action<Gizmos>? extra, bool componentGizmos = true)
    {
        ctx.SpriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp,
            DepthStencilState.None, RasterizerState.CullNone, null, ctx.View);
        var g = new Gizmos(ctx);
        foreach (var go in componentGizmos ? scene.HierarchyOrder() : Enumerable.Empty<GameObject>())
        {
            if (!go.ActiveInHierarchy) continue;
            foreach (var c in go.Components)
            {
                if (!c.Enabled) continue;
                try { c.OnDrawGizmos(g); }
                catch (Exception ex) { Log.Exception(ex, $"{c.GetType().Name}.OnDrawGizmos"); }
            }
        }
        extra?.Invoke(g);
        ctx.SpriteBatch.End();
    }

    /// <summary>Draws the scene as the player sees it, through the main camera, into the current render target.</summary>
    public static void DrawGame(Scene scene, GraphicsDevice gd, SpriteBatch batch, Vector2 viewportSize, bool pixelArt, bool gizmos = false)
    {
        var cam = Camera.FindMain(scene);
        if (cam == null)
        {
            gd.Clear(scene.Settings.BackgroundColor);
            var view = Camera.CreateView(Vector2.Zero, 0, viewportSize.Y / 720f, viewportSize);
            Draw(scene, gd, batch, view, 720f / viewportSize.Y, pixelArt, gizmos);
            return;
        }
        gd.Clear(cam.BackgroundColor);
        float scale = cam.GetScale(viewportSize);
        Draw(scene, gd, batch, cam.GetViewMatrix(viewportSize), 1f / scale, pixelArt, gizmos);
    }
}
