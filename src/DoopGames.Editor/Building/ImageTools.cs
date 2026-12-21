using StbImageSharp;
using StbImageWriteSharp;

namespace DoopGames.Editor.Building;

/// <summary>A plain RGBA image in memory (straight, not premultiplied, alpha).</summary>
public sealed class RgbaImage(int width, int height, byte[]? pixels = null)
{
    public int Width { get; } = width;
    public int Height { get; } = height;
    public byte[] Pixels { get; } = pixels ?? new byte[width * height * 4];

    public static RgbaImage Load(string path)
    {
        using var stream = File.OpenRead(path);
        var img = ImageResult.FromStream(stream, StbImageSharp.ColorComponents.RedGreenBlueAlpha);
        return new RgbaImage(img.Width, img.Height, img.Data);
    }

    public void SavePng(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var stream = File.Create(path);
        new ImageWriter().WritePng(Pixels, Width, Height, StbImageWriteSharp.ColorComponents.RedGreenBlueAlpha, stream);
    }

    public static RgbaImage Filled(int width, int height, (byte r, byte g, byte b) color)
    {
        var img = new RgbaImage(width, height);
        for (int i = 0; i < img.Pixels.Length; i += 4)
        {
            img.Pixels[i] = color.r;
            img.Pixels[i + 1] = color.g;
            img.Pixels[i + 2] = color.b;
            img.Pixels[i + 3] = 255;
        }
        return img;
    }
}

/// <summary>Resizing and simple compositing for store artwork, with no GPU needed.</summary>
public static class ImageTools
{
    /// <summary>
    /// High-quality resize: each output pixel is the area-weighted average of the source pixels it covers
    /// (in premultiplied alpha, so transparent edges don't go dark). Upscaling falls back to the nearest pixels' average.
    /// </summary>
    public static RgbaImage Resize(RgbaImage src, int width, int height)
    {
        var dst = new RgbaImage(width, height);
        double sx = src.Width / (double)width, sy = src.Height / (double)height;
        for (int y = 0; y < height; y++)
        {
            double y0 = y * sy, y1 = Math.Max(y0 + 1e-6, (y + 1) * sy);
            for (int x = 0; x < width; x++)
            {
                double x0 = x * sx, x1 = Math.Max(x0 + 1e-6, (x + 1) * sx);
                double r = 0, g = 0, b = 0, a = 0, total = 0;
                for (int py = (int)y0; py < Math.Min(src.Height, (int)Math.Ceiling(y1)); py++)
                {
                    double wy = Math.Min(py + 1, y1) - Math.Max(py, y0);
                    if (wy <= 0) wy = 1; // upscaling: the covering pixel
                    for (int px = (int)x0; px < Math.Min(src.Width, (int)Math.Ceiling(x1)); px++)
                    {
                        double wx = Math.Min(px + 1, x1) - Math.Max(px, x0);
                        if (wx <= 0) wx = 1;
                        double w = wx * wy;
                        int i = (py * src.Width + px) * 4;
                        double alpha = src.Pixels[i + 3] / 255.0;
                        r += src.Pixels[i] * alpha * w;
                        g += src.Pixels[i + 1] * alpha * w;
                        b += src.Pixels[i + 2] * alpha * w;
                        a += alpha * w;
                        total += w;
                    }
                }
                int o = (y * width + x) * 4;
                if (total <= 0 || a <= 0) continue;
                dst.Pixels[o] = (byte)Math.Clamp(Math.Round(r / a), 0, 255);
                dst.Pixels[o + 1] = (byte)Math.Clamp(Math.Round(g / a), 0, 255);
                dst.Pixels[o + 2] = (byte)Math.Clamp(Math.Round(b / a), 0, 255);
                dst.Pixels[o + 3] = (byte)Math.Clamp(Math.Round(a / total * 255), 0, 255);
            }
        }
        return dst;
    }

    /// <summary>Draws <paramref name="top"/> over <paramref name="target"/> at (x, y), blending with its alpha.</summary>
    public static void DrawOver(RgbaImage target, RgbaImage top, int x, int y)
    {
        for (int ty = 0; ty < top.Height; ty++)
        {
            int dy = y + ty;
            if (dy < 0 || dy >= target.Height) continue;
            for (int tx = 0; tx < top.Width; tx++)
            {
                int dx = x + tx;
                if (dx < 0 || dx >= target.Width) continue;
                int s = (ty * top.Width + tx) * 4, d = (dy * target.Width + dx) * 4;
                float a = top.Pixels[s + 3] / 255f;
                for (int c = 0; c < 3; c++)
                    target.Pixels[d + c] = (byte)(top.Pixels[s + c] * a + target.Pixels[d + c] * (1 - a));
                target.Pixels[d + 3] = (byte)Math.Max(target.Pixels[d + 3], top.Pixels[s + 3]);
            }
        }
    }

    /// <summary>Fits an image inside a width x height canvas of <paramref name="background"/>, keeping its shape, centred.</summary>
    public static RgbaImage Fit(RgbaImage src, int width, int height, (byte r, byte g, byte b) background, float margin = 0)
    {
        var canvas = RgbaImage.Filled(width, height, background);
        float scale = Math.Min(width * (1 - 2 * margin) / src.Width, height * (1 - 2 * margin) / src.Height);
        int w = Math.Max(1, (int)Math.Round(src.Width * scale)), h = Math.Max(1, (int)Math.Round(src.Height * scale));
        DrawOver(canvas, Resize(src, w, h), (width - w) / 2, (height - h) / 2);
        return canvas;
    }

    /// <summary>A stand-in logo (a "play" button on the background colour) until the game has real artwork.</summary>
    public static RgbaImage PlaceholderLogo(int size, (byte r, byte g, byte b) background)
    {
        // Drawn at 4x and scaled down for smooth edges.
        int big = size * 4;
        var img = RgbaImage.Filled(big, big, background);
        float c = big / 2f, outer = big * 0.36f, inner = big * 0.30f;
        for (int y = 0; y < big; y++)
            for (int x = 0; x < big; x++)
            {
                float dx = x + 0.5f - c, dy = y + 0.5f - c;
                float d = MathF.Sqrt(dx * dx + dy * dy);
                // Ring, then a triangle pointing right.
                bool ring = d <= outer && d >= inner;
                float tx = dx + big * 0.05f;
                bool tri = tx >= -big * 0.11f && tx <= big * 0.15f && MathF.Abs(dy) <= (big * 0.15f - tx) * 0.62f;
                if (ring || tri)
                {
                    int i = (y * big + x) * 4;
                    img.Pixels[i] = img.Pixels[i + 1] = img.Pixels[i + 2] = 255;
                }
            }
        return Resize(img, size, size);
    }

    /// <summary>"#RRGGBB" to a colour (dark grey if it can't be read).</summary>
    public static (byte r, byte g, byte b) ParseHex(string hex)
    {
        hex = hex.Trim().TrimStart('#');
        if (hex.Length >= 6 && int.TryParse(hex[..6], System.Globalization.NumberStyles.HexNumber, null, out int v))
            return ((byte)(v >> 16), (byte)(v >> 8), (byte)v);
        return (30, 30, 46);
    }
}
