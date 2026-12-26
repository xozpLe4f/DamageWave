using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;

namespace DamageWave.Rendering;

/// <summary>
/// 画像の中の1文字。Offset は、文字枠の中央とベースラインの交点から画像の左上までの距離(ピクセル)。
/// </summary>
internal readonly record struct Sprite(Vector2 Offset, Vector2 Size, Vector2 UvMin, Vector2 UvMax)
{
    public bool IsEmpty => Size.X <= 0f;
}

/// <summary>全種類の文字を1枚に並べた画像。Pixels は R, G, B, A の順で、アルファは乗算しない。</summary>
internal sealed record GlyphSheet(float BasePx, int Width, int Height, byte[] Pixels, Sprite[] Sprites)
{
    public Sprite Get(NumberKind kind, int glyph, bool glow) => Sprites[IndexOf(kind, glyph, glow)];

    public static int IndexOf(NumberKind kind, int glyph, bool glow)
        => (((int)kind * GlyphRasterizer.GlyphCount) + glyph) * 2 + (glow ? 0 : 1);

    /// <summary>index 番目の文字が、画像の中のどこにあるか(ピクセル)。</summary>
    public (int X, int Y, int Width, int Height) PixelArea(int index)
    {
        var sprite = Sprites[index];
        return ((int)MathF.Round(sprite.UvMin.X * Width), (int)MathF.Round(sprite.UvMin.Y * Height), (int)sprite.Size.X, (int)sprite.Size.Y);
    }
}

/// <summary>
/// 書体の輪郭から、色、太らせる線、光、縁取りまで済ませた画像を作る。
/// 重いので、起動時と、大きさか色を変えたときにだけ別スレッドで行い、描画中は並べるだけにする。
/// </summary>
internal static class GlyphRasterizer
{
    /// <summary>0〜9 と「!」。</summary>
    public const int GlyphCount = 11;
    public const int BangGlyph = 10;

    private const float Em = 1000f;
    private const int Supersample = 4;
    private const int SheetWidth = 1024;

    private const float BoldRatio = 0.035f;
    private const float OutlinePx = 2f;

    // CSSやCanvasの「ぼかしの大きさ」は標準偏差の2倍にあたる。
    private const float GlowNarrowSigma = 0.07f / 2f;
    private const float GlowWideSigma = 0.14f / 2f;

    private const float StopTop = 0.63f;
    private const float StopMiddle = 0.27f;
    private const float StopBottom = -0.03f;

    public static GlyphSheet Build(string fontPath, float basePx, Palette palette = default)
    {
        using var fonts = new PrivateFontCollection();
        fonts.AddFontFile(fontPath);
        var family = fonts.Families[0];

        var images = new List<(int Index, Layer Layer)>();
        for (var glyph = 0; glyph < GlyphCount; glyph++)
        {
            using var outline = LoadOutline(family, glyph);
            for (var kind = 0; kind < NumberStyle.Count; kind++)
            {
                var style = palette.StyleOf((NumberKind)kind);
                var px = basePx * style.SizeRatio;
                if (style.Glow is { } glowColor)
                {
                    var mask = Rasterize(outline, px, BoldRatio * px, px * GlowWideSigma * 3f);
                    images.Add((GlyphSheet.IndexOf((NumberKind)kind, glyph, false), PaintGradient(mask, style, px)));
                    images.Add((GlyphSheet.IndexOf((NumberKind)kind, glyph, true), PaintGlow(mask, glowColor, px)));
                }
                else
                {
                    images.Add((GlyphSheet.IndexOf((NumberKind)kind, glyph, false), PaintOutlined(Rasterize(outline, px, OutlinePx, 0f), style)));
                }
            }
        }

        return Pack(basePx, images);
    }

    // ------------------------------------------------------------------
    // 輪郭
    // ------------------------------------------------------------------

    /// <summary>ベースラインが y=0、字形の左右中央が x=0 になる輪郭(1em = 1000)。</summary>
    private static GraphicsPath LoadOutline(FontFamily family, int glyph)
    {
        var text = glyph switch
        {
            BangGlyph => "!",
            0 => "O",
            _ => ((char)('0' + glyph)).ToString(),
        };

        var path = new GraphicsPath(FillMode.Winding);
        path.AddString(text, family, (int)FontStyle.Regular, Em, PointF.Empty, StringFormat.GenericTypographic);
        using (var toBaseline = new Matrix())
        {
            toBaseline.Translate(0f, -Em * family.GetCellAscent(FontStyle.Regular) / family.GetEmHeight(FontStyle.Regular));
            path.Transform(toBaseline);
        }

        path.Flatten(null, 0.5f);
        if (glyph == 0)
        {
            var opened = RemoveBar(path);
            path.Dispose();
            path = opened;
        }

        var bounds = path.GetBounds();
        using var toCenter = new Matrix();
        toCenter.Translate(-(bounds.Left + bounds.Right) / 2f, 0f);
        path.Transform(toCenter);
        return path;
    }

    /// <summary>
    /// Zen Dots の「O」は中央に横線があり、穴が上下2つに分かれている。
    /// 横線に接する辺を外して2つの穴をつなぎ、普通の「0」にする。
    /// </summary>
    private static GraphicsPath RemoveBar(GraphicsPath path)
    {
        var contours = Contours(path).OrderByDescending(c => c.Max(p => p.X) - c.Min(p => p.X)).ToList();
        if (contours.Count != 3)
            throw new InvalidOperationException($"Unexpected outline for 'O': {contours.Count} contours instead of 3. Is this Zen Dots?");

        var holes = contours.Skip(1).OrderBy(c => c.Average(p => p.Y)).ToList();
        var upper = OpenAt(holes[0], holes[0].Max(p => p.Y));
        var lower = OpenAt(holes[1], holes[1].Min(p => p.Y));

        var result = new GraphicsPath(FillMode.Winding);
        result.AddPolygon(contours[0]);
        result.AddPolygon(upper.Concat(lower).ToArray());
        return result;
    }

    /// <summary>y の高さにある水平な辺を外し、その辺の終点から始点までの折れ線にする。</summary>
    private static PointF[] OpenAt(PointF[] contour, float y)
    {
        for (var i = 0; i < contour.Length; i++)
        {
            var next = (i + 1) % contour.Length;
            var flat = Math.Abs(contour[i].Y - y) < 1f && Math.Abs(contour[next].Y - y) < 1f;
            if (flat && Math.Abs(contour[i].X - contour[next].X) > 100f)
                return Enumerable.Range(0, contour.Length).Select(k => contour[(next + k) % contour.Length]).ToArray();
        }

        throw new InvalidOperationException("The bar of 'O' was not found.");
    }

    private static IEnumerable<PointF[]> Contours(GraphicsPath path)
    {
        using var iterator = new GraphicsPathIterator(path);
        using var part = new GraphicsPath();
        for (var i = 0; i < iterator.SubpathCount; i++)
        {
            iterator.NextSubpath(part, out _);
            var points = part.PathPoints;

            // 閉じた輪郭の最後に始点と同じ点があれば省く。
            var count = points.Length;
            while (count > 1 && Math.Abs(points[count - 1].X - points[0].X) < 0.01f && Math.Abs(points[count - 1].Y - points[0].Y) < 0.01f)
                count--;
            yield return points[..count];
        }
    }

    // ------------------------------------------------------------------
    // 塗りつぶし具合(0〜1)
    // ------------------------------------------------------------------

    /// <summary>Left と Top は、文字枠の中央とベースラインの交点から見た左上の位置。</summary>
    private sealed record Mask(int Left, int Top, int Width, int Height, float[] Fill, float[] Line);

    private static Mask Rasterize(GraphicsPath outline, float px, float lineWidth, float margin)
    {
        var scale = px / Em;
        var bounds = outline.GetBounds();
        var pad = margin + (lineWidth / 2f) + 1f;
        var left = (int)MathF.Floor((bounds.Left * scale) - pad);
        var top = (int)MathF.Floor((bounds.Top * scale) - pad);
        var width = (int)MathF.Ceiling((bounds.Right * scale) + pad) - left;
        var height = (int)MathF.Ceiling((bounds.Bottom * scale) + pad) - top;

        var fill = Cover(g => g.FillPath(Brushes.White, outline));
        var line = Cover(g =>
        {
            using var pen = new Pen(Color.White, lineWidth / scale) { LineJoin = LineJoin.Round };
            g.DrawPath(pen, outline);
        });
        return new Mask(left, top, width, height, fill, line);

        float[] Cover(Action<Graphics> draw)
        {
            using var bitmap = new Bitmap(width * Supersample, height * Supersample, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bitmap))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.TranslateTransform(-left * Supersample, -top * Supersample);
                g.ScaleTransform(scale * Supersample, scale * Supersample);
                draw(g);
            }

            return Shrink(bitmap, width, height);
        }
    }

    private static float[] Shrink(Bitmap bitmap, int width, int height)
    {
        var area = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
        var data = bitmap.LockBits(area, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var bytes = new byte[data.Stride * data.Height];
        Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
        bitmap.UnlockBits(data);

        var result = new float[width * height];
        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
                result[((y / Supersample) * width) + (x / Supersample)] += bytes[(y * data.Stride) + (x * 4) + 3];
        }

        for (var i = 0; i < result.Length; i++)
            result[i] /= 255f * Supersample * Supersample;
        return result;
    }

    // ------------------------------------------------------------------
    // 色付け
    // ------------------------------------------------------------------

    private sealed record Layer(int Left, int Top, int Width, int Height, byte[] Pixels);

    private static Layer PaintGradient(Mask mask, NumberStyle style, float px)
    {
        var pixels = new byte[mask.Width * mask.Height * 4];
        for (var y = 0; y < mask.Height; y++)
        {
            var height = -(mask.Top + y + 0.5f) / px;
            var color = height >= StopMiddle
                ? Rgb.Lerp(style.Middle, style.Top, Math.Clamp((height - StopMiddle) / (StopTop - StopMiddle), 0f, 1f))
                : Rgb.Lerp(style.Bottom, style.Middle, Math.Clamp((height - StopBottom) / (StopMiddle - StopBottom), 0f, 1f));
            for (var x = 0; x < mask.Width; x++)
            {
                var i = (y * mask.Width) + x;
                Put(pixels, i, color, Over(mask.Fill[i], mask.Line[i]));
            }
        }

        return new Layer(mask.Left, mask.Top, mask.Width, mask.Height, pixels);
    }

    private static Layer PaintGlow(Mask mask, Rgb color, float px)
    {
        var shape = new float[mask.Fill.Length];
        for (var i = 0; i < shape.Length; i++)
            shape[i] = Over(mask.Fill[i], mask.Line[i]);

        var narrow = Blur(shape, mask.Width, mask.Height, GlowNarrowSigma * px);
        var wide = Blur(shape, mask.Width, mask.Height, GlowWideSigma * px);
        var pixels = new byte[shape.Length * 4];
        for (var i = 0; i < shape.Length; i++)
            Put(pixels, i, color, Over(narrow[i], wide[i]));
        return new Layer(mask.Left, mask.Top, mask.Width, mask.Height, pixels);
    }

    private static Layer PaintOutlined(Mask mask, NumberStyle style)
    {
        var pixels = new byte[mask.Fill.Length * 4];
        for (var i = 0; i < mask.Fill.Length; i++)
        {
            var alpha = Over(mask.Fill[i], mask.Line[i]);
            var color = alpha > 0f ? Rgb.Lerp(NumberStyle.Outline, style.Middle, mask.Fill[i] / alpha) : NumberStyle.Outline;
            Put(pixels, i, color, alpha);
        }

        return new Layer(mask.Left, mask.Top, mask.Width, mask.Height, pixels);
    }

    private static float Over(float front, float back) => front + (back * (1f - front));

    private static void Put(byte[] pixels, int index, Rgb color, float alpha)
    {
        pixels[index * 4] = color.R;
        pixels[(index * 4) + 1] = color.G;
        pixels[(index * 4) + 2] = color.B;
        pixels[(index * 4) + 3] = (byte)((Math.Clamp(alpha, 0f, 1f) * 255f) + 0.5f);
    }

    private static float[] Blur(float[] source, int width, int height, float sigma)
    {
        var radius = Math.Max(1, (int)MathF.Ceiling(sigma * 3f));
        var kernel = new float[(radius * 2) + 1];
        for (var i = -radius; i <= radius; i++)
            kernel[i + radius] = MathF.Exp(-(i * i) / (2f * sigma * sigma));
        var sum = kernel.Sum();

        var horizontal = new float[source.Length];
        var result = new float[source.Length];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var total = 0f;
                for (var k = Math.Max(-radius, -x); k <= Math.Min(radius, width - 1 - x); k++)
                    total += source[(y * width) + x + k] * kernel[k + radius];
                horizontal[(y * width) + x] = total / sum;
            }
        }

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var total = 0f;
                for (var k = Math.Max(-radius, -y); k <= Math.Min(radius, height - 1 - y); k++)
                    total += horizontal[((y + k) * width) + x] * kernel[k + radius];
                result[(y * width) + x] = total / sum;
            }
        }

        return result;
    }

    // ------------------------------------------------------------------
    // 1枚に並べる
    // ------------------------------------------------------------------

    private static GlyphSheet Pack(float basePx, List<(int Index, Layer Layer)> images)
    {
        // 隣の文字がにじまないよう、周囲を1ピクセル空ける。
        const int gap = 1;
        var width = Math.Max(SheetWidth, images.Max(i => i.Layer.Width) + (gap * 2));
        var places = new Point[images.Count];
        int x = gap, y = gap, rowHeight = 0;
        foreach (var i in Enumerable.Range(0, images.Count).OrderByDescending(i => images[i].Layer.Height))
        {
            var layer = images[i].Layer;
            if (x + layer.Width + gap > width)
            {
                x = gap;
                y += rowHeight + gap;
                rowHeight = 0;
            }

            places[i] = new Point(x, y);
            x += layer.Width + gap;
            rowHeight = Math.Max(rowHeight, layer.Height);
        }

        var height = y + rowHeight + gap;
        var pixels = new byte[width * height * 4];
        var sprites = new Sprite[NumberStyle.Count * GlyphCount * 2];
        var sheet = new Vector2(width, height);
        for (var i = 0; i < images.Count; i++)
        {
            var (index, layer) = images[i];
            var place = places[i];
            for (var row = 0; row < layer.Height; row++)
                Array.Copy(layer.Pixels, row * layer.Width * 4, pixels, (((place.Y + row) * width) + place.X) * 4, layer.Width * 4);

            var origin = new Vector2(place.X, place.Y);
            var size = new Vector2(layer.Width, layer.Height);
            sprites[index] = new Sprite(new Vector2(layer.Left, layer.Top), size, origin / sheet, (origin + size) / sheet);
        }

        return new GlyphSheet(basePx, width, height, pixels, sprites);
    }
}
