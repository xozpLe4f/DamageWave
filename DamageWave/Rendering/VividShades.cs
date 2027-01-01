using System;

namespace DamageWave.Rendering;

/// <summary>
/// 選ばれた1色から、文字の下側の色と、まわりの光の色を作る。
/// 黒を混ぜるとくすむので、明るさを保ったまま鮮やかにし、既定の金色や水色と同じように、黄色は橙へ、水色は青へ寄せる。
/// 白や灰色は鮮やかにできないので、その分だけ暗くして濃淡を付ける。
/// </summary>
internal static class VividShades
{
    /// <summary>色相ごとの、寄せる角度。既定の金色(44度)と水色(194度)の濃淡に合わせてある。</summary>
    private static readonly (float Hue, float By)[] Turns =
    [
        (0f, 0f), (44f, -14f), (60f, -16f), (95f, 0f), (130f, 12f), (194f, 16f), (240f, 0f), (275f, -8f), (310f, -10f), (345f, 0f), (360f, 0f),
    ];

    /// <summary>これより鮮やかな色は、暗くせずに濃淡を付ける。</summary>
    private const float RichFrom = 0.6f;

    /// <summary>文字の下側の色。</summary>
    public static Rgb Bottom(Rgb color) => Deepen(color, 1f, 0.42f, 0.72f, 0.97f);

    /// <summary>まわりの光の色。</summary>
    public static Rgb Glow(Rgb color) => Deepen(color, 1.3f, 0.85f, 0.60f, 0.92f);

    /// <summary>turn は寄せる角度の倍率、richer は鮮やかさを足す割合。dark と bright は、明るさに掛ける、灰色のときと鮮やかな色のときの倍率。</summary>
    private static Rgb Deepen(Rgb color, float turn, float richer, float dark, float bright)
    {
        var (hue, saturation, value) = ToHsv(color);
        var rich = Math.Clamp(saturation / RichFrom, 0f, 1f);
        return FromHsv(
            (hue + (TurnOf(hue) * turn) + 360f) % 360f,
            saturation + ((1f - saturation) * richer * rich),
            value * float.Lerp(dark, bright, rich));
    }

    private static float TurnOf(float hue)
    {
        for (var i = 1; i < Turns.Length; i++)
        {
            var (from, to) = (Turns[i - 1], Turns[i]);
            if (hue <= to.Hue) return float.Lerp(from.By, to.By, (hue - from.Hue) / (to.Hue - from.Hue));
        }

        return 0f;
    }

    /// <summary>色相(0〜360)、鮮やかさ、明るさ。</summary>
    private static (float Hue, float Saturation, float Value) ToHsv(Rgb color)
    {
        var (r, g, b) = (color.R / 255f, color.G / 255f, color.B / 255f);
        var (max, min) = (MathF.Max(r, MathF.Max(g, b)), MathF.Min(r, MathF.Min(g, b)));
        if (max == min) return (0f, 0f, max);
        var span = max - min;
        var hue = max == r ? ((g - b) / span * 60f) + 360f : max == g ? ((b - r) / span * 60f) + 120f : ((r - g) / span * 60f) + 240f;
        return (hue % 360f, span / max, max);
    }

    private static Rgb FromHsv(float hue, float saturation, float value)
    {
        return new Rgb(Channel(5f), Channel(3f), Channel(1f));

        byte Channel(float from)
        {
            var k = (from + (hue / 60f)) % 6f;
            return (byte)(((value - (value * saturation * MathF.Max(0f, MathF.Min(k, MathF.Min(4f - k, 1f))))) * 255f) + 0.5f);
        }
    }
}
