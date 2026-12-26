using System;
using DamageWave.Rendering;

namespace DamageWave.Ui;

/// <summary>設定画面の色。差し色だけは、選んでいる攻撃の色に合わせて変わる。</summary>
internal static class Theme
{
    public static readonly Rgb Side = Rgb.From(0x151B29);
    public static readonly Rgb Surface = Rgb.From(0x1C2435);
    public static readonly Rgb Raise = Rgb.From(0x2A354C);
    public static readonly Rgb Hover = Rgb.From(0x344160);
    public static readonly Rgb Line = Rgb.From(0x323E58);
    public static readonly Rgb Text = Rgb.From(0xEEF2F9);
    public static readonly Rgb Sub = Rgb.From(0xA9B5CC);
    public static readonly Rgb Plate = Rgb.From(0x121826);
    public static readonly Rgb Warn = Rgb.From(0xFFB27A);
    public static readonly Rgb Ink = Rgb.From(0x101624);
    public static readonly Rgb White = Rgb.From(0xFFFFFF);

    /// <summary>数字が動く場所と、その下の選ぶ場所にかける色。後ろのゲーム画面が透ける濃さにする。</summary>
    public static readonly Rgb Shade = Rgb.From(0x0C111E);
    public const float StageShade = 0.34f;
    public const float TabShade = 0.72f;

    /// <summary>攻撃の色を選んでいないページの差し色。</summary>
    public static readonly Rgb DefaultAccent = Rgb.From(0x55D6FF);

    /// <summary>暗い色を選んでいても見分けられるよう、背景との差が付くまで明るくする。</summary>
    public static Rgb AccentFrom(Rgb color)
    {
        for (var i = 0; i < 12 && Contrast(color, Surface) < 3f; i++) color = color.Lighter(0.15f);
        return color;
    }

    /// <summary>差し色の上にのせる文字の色。</summary>
    public static Rgb On(Rgb accent) => Contrast(accent, Ink) >= Contrast(accent, White) ? Ink : White;

    private static float Contrast(Rgb a, Rgb b)
    {
        var (x, y) = (Luminance(a), Luminance(b));
        return (MathF.Max(x, y) + 0.05f) / (MathF.Min(x, y) + 0.05f);
    }

    private static float Luminance(Rgb color)
    {
        return (0.2126f * Linear(color.R)) + (0.7152f * Linear(color.G)) + (0.0722f * Linear(color.B));

        static float Linear(byte value)
        {
            var v = value / 255f;
            return v <= 0.03928f ? v / 12.92f : MathF.Pow((v + 0.055f) / 1.055f, 2.4f);
        }
    }
}
