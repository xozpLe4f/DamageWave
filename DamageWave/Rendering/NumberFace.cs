using System;

namespace DamageWave.Rendering;

/// <summary>数字の書体。番号で保存されるので、並びを変えない。</summary>
public enum NumberFace
{
    /// <summary>角ばった文字(Zen Dots)。</summary>
    Angular,

    /// <summary>丸文字(Maru Damage)。</summary>
    Round,

    /// <summary>ドット(Press Start 2P)。</summary>
    Dot,

    /// <summary>石碑(Cinzel Black)。</summary>
    Stone,

    /// <summary>魔導書(New Rocker)。</summary>
    Grimoire,

    /// <summary>角ばった文字(細め)。Angular と同じ書体で、本体を太らせない。</summary>
    AngularThin,

    /// <summary>シンプル(Simple Damage)。細い線でできていて、太らせない。新しく入れた人の初めの書体。</summary>
    Simple,
}

/// <summary>
/// 書体ごとのファイルと寸法。長さは文字サイズに対する比。Digit、Bang、Comma は、数字、「!」、カンマの1文字分の横幅。
/// Mp は、数字のあとに付く小さな「MP」の横幅で、数字との間の <see cref="MpGap"/> を含む。
/// Tight は、桁ごとに弾む動きで文字が出た瞬間の、左どなりとの間隔(整列したときに対する比)。
/// 書体を足すときは、縁まで含めた字の幅に合わせて決める(「桁ごとに弾む」の仕様に求め方がある)。
/// </summary>
internal sealed record FaceMetrics(string File, float Digit, float Bang, float Comma, float Tight, float Mp)
{
    /// <summary>マス目に寄せるときに、変わってよい大きさの割合。これを超えるなら寄せず、大小の差を保つ。</summary>
    private const float MaxGridChange = 0.15f;
    private const float MinCell = 2f;

    /// <summary>「MP」の字の大きさ(数字に対する比)と、数字との間。</summary>
    public const float MpZoom = 0.62f;
    public const float MpGap = 0.12f;

    private static readonly FaceMetrics[] All =
    [
        new("ZenDots-Regular.ttf", 1.07f, 0.50f, 0.42f, 0.71f, 1.30f),
        new("MaruDamage-Regular.ttf", 0.66f, 0.31f, 0.28f, 0.82f, 0.89f),
        new("PressStart2P-Regular.ttf", 0.85f, 0.62f, 0.44f, 0.81f, 1.07f)
        {
            Zoom = 0.819f, Drop = 0.102375f, SquareCorners = true, Cells = 8,
            DigitMiddles = [437.5f, 437.5f, 437.5f, 437.5f, 437.5f, 437.5f, 437.5f, 437.5f, 437.5f, 437.5f],
        },
        new("Cinzel-Black.ttf", 0.72f, 0.36f, 0.30f, 0.81f, 1.19f)
        {
            Zoom = 1.02f, DigitMiddles = [345f, 212f, 329f, 301f, 321.5f, 295.5f, 337.5f, 286f, 318f, 337.5f],
        },
        new("NewRocker-Regular.ttf", 0.62f, 0.34f, 0.26f, 0.72f, 1.13f)
        {
            Bold = 0f, DigitMiddles = [274f, 208.5f, 275f, 252f, 279.5f, 258.5f, 258.5f, 255.5f, 265.5f, 257.5f],
        },
        new("ZenDots-Regular.ttf", 1.07f, 0.50f, 0.42f, 0.69f, 1.30f) { Bold = 0f },
        new("SimpleDamage-102.ttf", 0.91f, 0.36f, 0.34f, 0.73f, 1.15f) { Bold = 0f },
    ];

    /// <summary>書体の1emを、文字サイズの何倍で描くか。</summary>
    public float Zoom { get; init; } = 1f;

    /// <summary>字形を下げる長さ。下の端が、ほかの書体とそろう。</summary>
    public float Drop { get; init; }

    /// <summary>本体を太らせる線の幅。0 なら線を引かない。</summary>
    public float Bold { get; init; } = 0.035f;

    /// <summary>輪郭に沿って引く線の角を、丸めずに直角にするか。</summary>
    public bool SquareCorners { get; init; }

    /// <summary>1em が何マスでできているか。0 なら、マス目のない書体。</summary>
    public int Cells { get; init; }

    /// <summary>数字ごとの、文字枠の中央に合わせる位置。書体の中の文字の左の原点から測る(1em = 1000)。null なら、字形の左右の中央を合わせる。</summary>
    public float[]? DigitMiddles { get; init; }

    public static FaceMetrics Of(NumberFace face) => (uint)face < (uint)All.Length ? All[(int)face] : All[0];

    /// <summary>1マスが画面の何ピクセルになるか。</summary>
    private float CellOf(float px) => px * Zoom / Cells;

    /// <summary>マス目のある書体では、1マスが整数ピクセルになる大きさへ寄せる。</summary>
    public float Fit(float px)
    {
        if (Cells == 0) return px;
        var cell = CellOf(px);
        var whole = MathF.Max(MinCell, MathF.Round(cell, MidpointRounding.AwayFromZero));
        return MathF.Abs((whole / cell) - 1f) <= MaxGridChange ? whole * Cells / Zoom : px;
    }

    /// <summary>その大きさで、1マスが整数ピクセルになっているか。</summary>
    public bool OnGrid(float px) => Cells > 0 && MathF.Abs(CellOf(px) - MathF.Round(CellOf(px))) < 0.001f;
}
