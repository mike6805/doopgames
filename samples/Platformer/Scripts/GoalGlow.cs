// A pulsing glow behind the goal flag, drawn in code with the canvas (no image file).
public class GoalGlow : CanvasRenderer
{
    [Range(20, 200)] public float Radius = 70f;
    public Color GlowColor = new Color(120, 255, 160, 150);
    [Range(0, 5)] public float PulseSpeed = 2f;

    public override void DrawShapes(Canvas c)
    {
        float pulse = 1 + 0.12f * MathF.Sin(Time.TotalTime * PulseSpeed * MathF.Tau / 2);
        c.Blend = CanvasBlend.Additive;
        c.Glow(0, 0, Radius * pulse, GlowColor);
        c.Blend = CanvasBlend.Normal;
        // A few sparkles circling the flag.
        for (int i = 0; i < 5; i++)
        {
            float a = Time.TotalTime * 1.3f + i * MathF.Tau / 5;
            c.FillCircle(MathF.Cos(a) * Radius * 0.6f, MathF.Sin(a) * Radius * 0.35f, 3, new Color(220, 255, 230, 200));
        }
    }
}
