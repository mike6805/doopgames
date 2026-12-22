using DoopGames;
using Microsoft.Xna.Framework;

namespace DoopGames.Tests;

public class CanvasTests
{
    private static Canvas Recorder()
    {
        var c = new Canvas(null);
        c.Begin(Matrix.Identity);
        return c;
    }

    [Fact]
    public void Rectangles_keep_their_area_under_rotation_and_scale()
    {
        var c = Recorder();
        c.FillRect(0, 0, 100, 50, Color.White);
        Assert.Equal(5000, c.RecordedArea, 1);

        c = Recorder();
        c.Translate(30, 20);
        c.Rotate(0.7f);
        c.Scale(2);
        c.FillRect(-10, -10, 100, 50, Color.White);
        Assert.Equal(20000, c.RecordedArea, 1);
    }

    [Fact]
    public void Circles_ellipses_and_rings_are_round_enough()
    {
        var c = Recorder();
        c.FillCircle(0, 0, 50, Color.White);
        // Curves are cut into straight pieces at most a quarter pixel from the true curve: invisible, ~0.6% less area here.
        Assert.InRange(c.RecordedArea, MathF.PI * 2500 * 0.99f, MathF.PI * 2500);

        c = Recorder();
        c.FillEllipse(0, 0, 80, 20, Color.White);
        Assert.InRange(c.RecordedArea, MathF.PI * 1600 * 0.99f, MathF.PI * 1600);

        c = Recorder();
        c.Ring(0, 0, 30, 50, Color.White, Color.White);
        Assert.InRange(c.RecordedArea, MathF.PI * (2500 - 900) * 0.99f, MathF.PI * (2500 - 900) * 1.01f);

        // With no hole (glows, soft shadows) the band is a full disc.
        c = Recorder();
        c.Ring(0, 0, 0, 50, Color.White, Color.Transparent);
        Assert.InRange(c.RecordedArea, MathF.PI * 2500 * 0.99f, MathF.PI * 2500);
        c = Recorder();
        c.Glow(0, 0, 50, Color.White);
        Assert.InRange(c.RecordedArea, MathF.PI * 2500 * 0.98f, MathF.PI * 2500);

        c = Recorder();
        c.FillPie(0, 0, 50, 0, MathF.PI / 2, Color.White);
        Assert.InRange(c.RecordedArea, MathF.PI * 2500 / 4 * 0.99f, MathF.PI * 2500 / 4);
    }

    [Fact]
    public void Concave_polygons_are_triangulated_exactly()
    {
        // An L shape: 3 squares of 10x10.
        var l = new[] { new Vector2(0, 0), new Vector2(10, 0), new Vector2(10, 10), new Vector2(20, 10), new Vector2(20, 20), new Vector2(0, 20) };
        Assert.Equal(4, Canvas.Triangulate(l).Count);
        var c = Recorder();
        c.FillPolygon(l, Color.White);
        Assert.Equal(300, c.RecordedArea, 3);
        // Same the other way round.
        c = Recorder();
        c.FillPolygon(l.Reverse().ToArray(), Color.White);
        Assert.Equal(300, c.RecordedArea, 3);
    }

    [Fact]
    public void Clipping_cuts_shapes_even_when_rotated()
    {
        var c = Recorder();
        c.ClipRect(0, 0, 100, 100);
        c.FillCircle(0, 0, 50, Color.White); // only the quarter in the clip survives
        Assert.InRange(c.RecordedArea, MathF.PI * 2500 / 4 * 0.99f, MathF.PI * 2500 / 4 * 1.01f);

        c = Recorder();
        c.Rotate(MathF.PI / 4);
        c.ClipRect(-10, -10, 20, 20); // a diamond in world space
        c.ResetTransformKeepClip();
        c.FillRect(-100, -100, 200, 200, Color.White);
        Assert.Equal(400, c.RecordedArea, 1);

        // Save/Restore undoes the clip.
        c = Recorder();
        c.Save();
        c.ClipRect(0, 0, 10, 10);
        c.Restore();
        c.FillRect(0, 0, 100, 100, Color.White);
        Assert.Equal(10000, c.RecordedArea, 1);
    }

    [Fact]
    public void Strokes_cover_length_times_width()
    {
        var c = Recorder();
        c.Line(0, 0, 100, 0, 10, Color.White, roundCaps: false);
        Assert.Equal(1000, c.RecordedArea, 1);

        c = Recorder();
        c.Line(0, 0, 100, 0, 10, Color.White); // plus two half circles of radius 5 (small, so a few % under true area)
        Assert.InRange(c.RecordedArea, 1000 + MathF.PI * 25 * 0.9f, 1000 + MathF.PI * 25);

        c = Recorder();
        c.StrokeRect(0, 0, 100, 100, 10, Color.White); // mitred corners: (110² - 90²)
        Assert.Equal(110 * 110 - 90 * 90, c.RecordedArea, 1);

        c = Recorder();
        c.Taper(new[] { new Vector2(0, 0), new Vector2(100, 0) }, 20, 0, Color.White); // a long triangle + a half circle at the wide end
        Assert.InRange(c.RecordedArea, 1000 + MathF.PI * 100 / 2 * 0.95f, 1000 + MathF.PI * 100 / 2 * 1.001f);
    }

    [Fact]
    public void Paths_flatten_curves_and_arcs()
    {
        var circle = new CanvasPath().Arc(0, 0, 50, 0, MathF.Tau).Close();
        var c = Recorder();
        c.FillPath(circle, Color.White);
        Assert.InRange(c.RecordedArea, MathF.PI * 2500 * 0.99f, MathF.PI * 2500 * 1.01f);

        var lens = new CanvasPath().MoveTo(0, 0).QuadTo(50, -40, 100, 0).QuadTo(50, 40, 0, 0).Close();
        var pieces = lens.Flatten();
        Assert.Single(pieces);
        Assert.True(pieces[0].Closed);
        c = Recorder();
        c.FillPath(lens, Color.White);
        // Each half is a parabola segment: 2/3 * base * height = 2/3 * 100 * 20.
        Assert.InRange(c.RecordedArea, 2 * 2f / 3 * 100 * 20 * 0.98f, 2 * 2f / 3 * 100 * 20 * 1.01f);
    }

    [Fact]
    public void Alpha_tint_and_bounds()
    {
        var c = Recorder();
        c.Alpha = 0.5f;
        c.Tint = new Color(255, 0, 0, 255);
        c.FillRect(10, 20, 30, 40, Color.White);
        var colour = c.Recorded[0].Color;
        Assert.InRange(colour.A, 126, 129);  // half transparent
        Assert.InRange(colour.R, 126, 129);  // premultiplied red
        Assert.Equal(0, colour.G);
        Assert.Equal(new Bounds(new Vector2(10, 20), new Vector2(40, 60)), c.DrawnBounds);
    }

    [Fact]
    public void Text_measures_and_font_sizes_are_quantized()
    {
        var c = Recorder();
        float w = c.Text("Hello", 0, 0, 30, Color.White);
        Assert.True(w > 30);
        Assert.Equal(w * 2, c.Measure("Hello", 60).X, 1); // scales with size
        Assert.Equal(30f, Canvas.QuantizeSize(30.6f));
        Assert.Equal(48f, Canvas.QuantizeSize(47.3f));
        Assert.Equal(13f, Canvas.QuantizeSize(12.8f));
    }
}
