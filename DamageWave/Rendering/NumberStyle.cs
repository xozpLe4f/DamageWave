using System;

namespace DamageWave.Rendering;

/// <summary>見た目の種類。「!」の数は種類ではなく、数字ごとに決める。</summary>
internal enum NumberKind : byte
{
    Normal,

    /// <summary>ダイレクトヒットだけ。</summary>
    Direct,

    /// <summary>クリティカルヒットだけ。</summary>
    Critical,

    /// <summary>ダイレクトヒットとクリティカルヒットの両方。</summary>
    CriticalDirect,
    Heal,
    Taken,

    /// <summary>自分の継続ダメージ。色を選ばなければ通常ダメージと同じ色で、文字は小さい。</summary>
    DamageOverTime,
    Other,
    Ally,

    /// <summary>MP回復。色と大きさはHPの回復と同じで、数字のあとに小さな「MP」が付く。</summary>
    MpHeal,
}

/// <summary>0xRRGGBB の色。</summary>
internal readonly record struct Rgb(byte R, byte G, byte B)
{
    private static readonly Rgb Black = new(0, 0, 0);
    private static readonly Rgb White = new(255, 255, 255);

    public uint Hex => ((uint)R << 16) | ((uint)G << 8) | B;

    public static Rgb From(uint hex) => new((byte)(hex >> 16), (byte)(hex >> 8), (byte)hex);

    public Rgb Lighter(float amount) => Lerp(this, White, amount);

    public Rgb Darker(float amount) => Lerp(this, Black, amount);

    public static Rgb Lerp(Rgb a, Rgb b, float t) => new(
        (byte)(a.R + ((b.R - a.R) * t) + 0.5f),
        (byte)(a.G + ((b.G - a.G) * t) + 0.5f),
        (byte)(a.B + ((b.B - a.B) * t) + 0.5f));
}

/// <summary>仕様書2章と4章の値に、あとから決めた変更を加えたもの。長さは文字サイズに対する比。</summary>
internal sealed record NumberStyle
{
    public required float SizeRatio { get; init; }

    public required Rgb Top { get; init; }

    public required Rgb Middle { get; init; }

    public required Rgb Bottom { get; init; }

    /// <summary>光の色。nullなら光も太らせる線もなく、黒い縁取りを付ける。</summary>
    public Rgb? Glow { get; init; }

    /// <summary>エフェクトで外側へ広がる強い光の色。nullなら、着地の光などを付けない種類。</summary>
    public Rgb? Strong { get; init; }

    /// <summary>エフェクトで文字そのものが白く輝くときの色。</summary>
    public Rgb Bright { get; init; }

    /// <summary>叩きつけたときに横へ走る光の線の色。</summary>
    public Rgb Streak { get; init; }

    /// <summary>頭上ではなく体の位置に出し、他の数字の後ろに描く。</summary>
    public bool AtBody { get; init; }

    /// <summary>自分の攻撃。敵の上に出るので、設定で高さを変えられる。</summary>
    public bool OnEnemy { get; init; }

    /// <summary>縦に並べるときの1段の高さ。文字の基準サイズに対する比。</summary>
    public float RowRatio => AtBody ? 0.60f : 1.15f * SizeRatio;

    public float Peak { get; init; } = 0.70f;

    public float MaxAlpha { get; init; } = 1f;

    /// <summary>bounce は跳ねる高さの倍率。shown は <see cref="Motion.Wave"/> と同じ。</summary>
    public GlyphPose Pose(float ageMs, int index, float bounce = 1f, bool shown = false)
    {
        var pose = Motion.Wave(ageMs, index, Peak * bounce, shown);
        return pose with { Alpha = pose.Alpha * MaxAlpha };
    }

    /// <summary>
    /// 1色から、上は明るく、下は濃い濃淡と、さらに濃い光を作る。
    /// vivid なら、下と光をくすませず、既定の色と同じ色なら既定の濃淡そのものにする。
    /// false は 1.24.0 までの作り方で、下と光に黒を混ぜる。そのころに選ばれた色の見た目を変えないために残す。
    /// </summary>
    public NumberStyle WithColor(Rgb color, bool vivid = false)
    {
        if (vivid && Array.Find(Defaults, style => style.Middle == color) is { } same)
            return this with { Top = same.Top, Middle = same.Middle, Bottom = same.Bottom, Glow = same.Glow, Strong = Strong is null ? null : same.Strong, Bright = same.Bright, Streak = same.Streak };

        return this with
        {
            Top = color.Lighter(0.45f),
            Middle = color,
            Bottom = vivid ? VividShades.Bottom(color) : color.Darker(0.28f),
            Glow = vivid ? VividShades.Glow(color) : color.Darker(0.40f),
            Strong = Strong is null ? null : color,
            Bright = color.Lighter(0.88f),
            Streak = color.Lighter(0.30f),
        };
    }

    public static readonly Rgb Outline = Rgb.From(0x111111);

    /// <summary>自分の攻撃の、既定の色。</summary>
    private static readonly NumberStyle[] Defaults = [Blue(1.00f), Golden()];

    private static readonly NumberStyle[] All =
    [
        Blue(1.00f),
        Golden(),
        Golden(),
        Golden(),
        Glowing(0.66f, 0.70f, 0xD6FFB8, 0x86EE7A, 0x2FBF5B, 0x0F9A45),
        Glowing(0.66f, 0.70f, 0xFFC2B5, 0xFF7561, 0xE8322E, 0xB80F18),
        Blue(0.48f),
        Plain(0.38f, 0xD1D1D1, 0.60f) with { AtBody = true },
        Plain(0.38f, 0xFF7561, 0.60f) with { AtBody = true },
        Glowing(0.66f, 0.70f, 0xD6FFB8, 0x86EE7A, 0x2FBF5B, 0x0F9A45),
    ];

    public static int Count => All.Length;

    public static NumberStyle Of(NumberKind kind) => All[(int)kind];

    private static NumberStyle Blue(float size) => Glowing(size, 0.70f, 0x8DF6FF, 0x55D6FF, 0x3A9BFF, 0x1487FF) with { OnEnemy = true, Strong = Rgb.From(0x55D6FF), Bright = Rgb.From(0xF0FDFF), Streak = Rgb.From(0xB4EEFF) };

    private static NumberStyle Golden() => Glowing(1.00f, 1.00f, 0xFFF3B0, 0xFFD257, 0xFF9A2E, 0xE8650A) with { OnEnemy = true, Strong = Rgb.From(0xFFB020), Bright = Rgb.From(0xFFF8DC), Streak = Rgb.From(0xFFE08A) };

    private static NumberStyle Glowing(float size, float peak, uint top, uint middle, uint bottom, uint glow) => new()
    {
        SizeRatio = size,
        Peak = peak,
        Top = Rgb.From(top),
        Middle = Rgb.From(middle),
        Bottom = Rgb.From(bottom),
        Glow = Rgb.From(glow),
    };

    private static NumberStyle Plain(float size, uint color, float maxAlpha) => new()
    {
        SizeRatio = size,
        MaxAlpha = maxAlpha,
        Top = Rgb.From(color),
        Middle = Rgb.From(color),
        Bottom = Rgb.From(color),
    };
}
