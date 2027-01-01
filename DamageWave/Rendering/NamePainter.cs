using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace DamageWave.Rendering;

/// <summary>ゲームの文字1つ。Top は行の上端からの距離。Cover は塗り具合(0〜255)で、左上から1行ずつ並ぶ。</summary>
internal sealed record Letter(int Width, int Height, int Top, int Advance, byte[] Cover);

/// <summary>技の名前を描くための、ゲームの文字。長さの単位は、文字の画像のピクセル。</summary>
internal interface ILetters
{
    /// <summary>1文字の大きさ。</summary>
    float Size { get; }

    /// <summary>行の上端からベースラインまで。</summary>
    float Ascent { get; }

    float LineHeight { get; }

    /// <summary>その文字が占める幅。その文字がなければ null。どのスレッドから呼んでもよい。</summary>
    int? AdvanceOf(char c);

    /// <summary>その文字の画像。初めての文字では、ゲームのファイルを読む。画像を作るスレッドだけが呼ぶ。</summary>
    Letter? Load(char c);
}

/// <summary>技の名前の画像を、どの大きさで、どの名前の分だけ作るか。Names は、改行で区切った名前の並び。</summary>
internal readonly record struct NameOrder(float Px, string Names);

/// <summary>
/// 技の名前を1枚に並べた画像。1つの名前が、1つの画像になる。
/// Sprite の Offset は、名前の左端とベースラインの交点から、画像の左上までの距離。
/// </summary>
internal sealed record NameSheet(float Px, int Width, int Height, byte[] Pixels, Sprite[] Sprites, IReadOnlyDictionary<string, int> Places) : ISheet
{
    public (int X, int Y, int Width, int Height) PixelArea(int index) => Sprites[index].AreaIn(Width, Height);
}

/// <summary>ゲームの文字を並べて、縁の付いた技の名前を描く。一度描いた名前は、大きさが変わるまで覚えておく。</summary>
internal sealed class NamePainter(ILetters letters)
{
    /// <summary>縁のための余白(ピクセル)。</summary>
    public const int Margin = 4;

    private const int SheetWidth = 1024;
    private const int Gap = 1;

    /// <summary>縁の太さ(ピクセル)。この距離までが縁になり、外側の1ピクセルで薄れる。</summary>
    private const float EdgePx = 2.3f;
    private const int EdgeReach = 2;

    /// <summary>1ピクセルを、縦横それぞれこの数に分けて調べる。</summary>
    private const int Fine = 6;

    private static readonly Rgb Fill = NumberStyle.Of(NumberKind.Taken).Top;
    private static readonly Rgb Edge = NumberStyle.Of(NumberKind.Taken).Glow!.Value.Darker(0.55f);

    private readonly Dictionary<string, Strip> painted = [];
    private float paintedPx;

    /// <summary>1つの名前の画像。</summary>
    private sealed record Strip(int Width, int Height, int Baseline, byte[] Pixels);

    /// <summary>名前の幅。文字の大きさに対する比。描ける文字が1つもなければ 0。</summary>
    public float Measure(string name)
    {
        var width = 0;
        foreach (var c in name) width += letters.AdvanceOf(c) ?? 0;
        return width / letters.Size;
    }

    public NameSheet Build(NameOrder order)
    {
        var names = order.Names.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (paintedPx != order.Px) painted.Clear();
        paintedPx = order.Px;
        foreach (var old in painted.Keys.Except(names).ToList()) painted.Remove(old);
        foreach (var name in names)
        {
            if (!painted.ContainsKey(name)) painted[name] = Paint(name, order.Px);
        }

        return Pack(order.Px, names);
    }

    private NameSheet Pack(float px, string[] names)
    {
        var width = Math.Max(SheetWidth, names.Max(name => painted[name].Width) + (Gap * 2));
        var spots = new (int X, int Y)[names.Length];
        var (x, y, row) = (Gap, Gap, 0);
        for (var i = 0; i < names.Length; i++)
        {
            var strip = painted[names[i]];
            if (x + strip.Width + Gap > width) (x, y, row) = (Gap, y + row + Gap, 0);
            spots[i] = (x, y);
            x += strip.Width + Gap;
            row = Math.Max(row, strip.Height);
        }

        var height = y + row + Gap;
        var pixels = new byte[width * height * 4];
        var sprites = new Sprite[names.Length];
        var places = new Dictionary<string, int>();
        var sheet = new Vector2(width, height);
        for (var i = 0; i < names.Length; i++)
        {
            var (strip, spot) = (painted[names[i]], spots[i]);
            for (var line = 0; line < strip.Height; line++)
                Array.Copy(strip.Pixels, line * strip.Width * 4, pixels, (((spot.Y + line) * width) + spot.X) * 4, strip.Width * 4);
            var (origin, size) = (new Vector2(spot.X, spot.Y), new Vector2(strip.Width, strip.Height));
            sprites[i] = new Sprite(new Vector2(-Margin, -strip.Baseline), size, origin / sheet, (origin + size) / sheet);
            places[names[i]] = i;
        }

        return new NameSheet(px, width, height, pixels, sprites, places);
    }

    private Strip Paint(string name, float px)
    {
        var scale = px / letters.Size;
        var width = (int)MathF.Ceiling(Measure(name) * px) + (Margin * 2);
        var height = (int)MathF.Ceiling(letters.LineHeight * scale) + (Margin * 2);
        var cover = new float[width * height];
        var pen = (float)Margin;
        foreach (var c in name)
        {
            if (letters.AdvanceOf(c) is not { } advance) continue;
            if (letters.Load(c) is { } letter) Cover(cover, width, height, letter, pen, Margin + (letter.Top * scale), scale);
            pen += advance * scale;
        }

        return new Strip(width, height, (int)MathF.Round(Margin + (letters.Ascent * scale)), Color(cover, width, height));
    }

    /// <summary>ゲームの大きな文字を縮めて、1ピクセルごとの塗り具合を足す。</summary>
    private static void Cover(float[] cover, int width, int height, Letter letter, float left, float top, float scale)
    {
        var bottom = Math.Min(height, MathF.Ceiling(top + (letter.Height * scale)));
        var right = Math.Min(width, MathF.Ceiling(left + (letter.Width * scale)));
        for (var y = Math.Max(0, (int)top); y < bottom; y++)
        {
            for (var x = Math.Max(0, (int)left); x < right; x++)
            {
                var sum = 0f;
                for (var j = 0; j < Fine; j++)
                {
                    var from = (int)MathF.Floor((y + ((j + 0.5f) / Fine) - top) / scale);
                    if (from < 0 || from >= letter.Height) continue;
                    for (var i = 0; i < Fine; i++)
                    {
                        var at = (int)MathF.Floor((x + ((i + 0.5f) / Fine) - left) / scale);
                        if (at >= 0 && at < letter.Width) sum += letter.Cover[(from * letter.Width) + at] / 255f;
                    }
                }

                ref var value = ref cover[(y * width) + x];
                value = MathF.Min(1f, value + (sum / (Fine * Fine)));
            }
        }
    }

    /// <summary>明るい文字のまわりに、暗い縁を付ける。</summary>
    private static byte[] Color(float[] cover, int width, int height)
    {
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var body = cover[(y * width) + x];
                var edge = EdgeAt(cover, width, height, x, y);
                var alpha = body + (edge * (1f - body));
                if (alpha <= 0f) continue;

                var color = Rgb.Lerp(Edge, Fill, body / alpha);
                var at = ((y * width) + x) * 4;
                (pixels[at], pixels[at + 1], pixels[at + 2], pixels[at + 3]) = (color.R, color.G, color.B, (byte)((alpha * 255f) + 0.5f));
            }
        }

        return pixels;
    }

    private static float EdgeAt(float[] cover, int width, int height, int x, int y)
    {
        var edge = 0f;
        for (var j = Math.Max(-EdgeReach, -y); j <= Math.Min(EdgeReach, height - 1 - y); j++)
        {
            for (var i = Math.Max(-EdgeReach, -x); i <= Math.Min(EdgeReach, width - 1 - x); i++)
                edge = MathF.Max(edge, cover[((y + j) * width) + x + i] * Math.Clamp(EdgePx - MathF.Sqrt((i * i) + (j * j)), 0f, 1f));
        }

        return edge;
    }
}
