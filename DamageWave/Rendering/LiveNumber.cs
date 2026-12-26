using System;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace DamageWave.Rendering;

/// <summary>文字の番号の並び。10桁の数字と「!!」が入る長さ。</summary>
[InlineArray(LiveNumber.MaxLength)]
internal struct GlyphRow
{
    private byte first;
}

/// <summary>画面に出ている数字1つ。使い回す配列に置くので、出すたびにメモリを確保しない。</summary>
internal struct LiveNumber
{
    public const int MaxLength = 12;

    private const float DigitAdvance = 1.07f;
    private const float BangAdvance = 0.50f;

    public bool Active;
    public NumberKind Kind;
    public double StartMs;

    /// <summary>数字の左右中央とベースラインの交点(画面上のピクセル)。必ず整数にする。</summary>
    public Vector2 Position;

    /// <summary>今のフレームで描くかどうか。</summary>
    public bool Visible;

    /// <summary>true なら対象に追従する。false なら Position に出し続ける。</summary>
    public bool InWorld;

    public Target Target;

    /// <summary>対象の足元の、最後に分かった位置。対象が消えたあとも、ここで最後まで再生する。</summary>
    public Vector3 Feet;

    /// <summary>足元から頭までの高さ。出したときの値のまま変えない。</summary>
    public float Head;

    /// <summary>対象の画面座標から、揺れを除いた位置。</summary>
    public ScreenAnchor Anchor;

    /// <summary>他の数字との重なりを避けるためのずれ。最初に描くときに一度だけ決める。</summary>
    public Vector2 Offset;
    public bool Placed;

    private GlyphRow glyphs;
    private int digits;

    public int Length { get; private set; }

    /// <summary>左右の幅。文字サイズに対する比。</summary>
    public readonly float WidthRatio => (digits * DigitAdvance) + ((Length - digits) * BangAdvance);

    /// <summary>跳ねる高さと光まで含めた、数字が描かれうる範囲。</summary>
    public readonly ScreenRect Bounds(float basePx, float bounce = 1f)
    {
        var style = NumberStyle.Of(Kind);
        var px = basePx * style.SizeRatio;
        var half = (WidthRatio / 2f) + 0.5f;
        return new ScreenRect(
            Position - (new Vector2(half, 1.3f + (style.Peak * bounce)) * px),
            Position + (new Vector2(half, 0.9f) * px));
    }

    /// <summary>画面上の決まった位置に出す数字。</summary>
    public static LiveNumber Create(NumberKind kind, uint value, int bangs, Vector2 position, double startMs)
    {
        var number = new LiveNumber { Active = true, Visible = true, Kind = kind, StartMs = startMs, Position = ScreenAnchor.Round(position) };

        var digits = 1;
        for (var rest = value / 10; rest > 0; rest /= 10) digits++;
        for (var i = digits - 1; i >= 0; i--)
        {
            number.glyphs[i] = (byte)(value % 10);
            value /= 10;
        }

        bangs = Math.Clamp(bangs, 0, 2);
        for (var i = 0; i < bangs; i++)
            number.glyphs[digits + i] = GlyphRasterizer.BangGlyph;

        number.digits = digits;
        number.Length = digits + bangs;
        return number;
    }

    /// <summary>ゲーム内の対象に追従する数字。</summary>
    public static LiveNumber Create(NumberKind kind, uint value, int bangs, Target target, Vector3 feet, float head, double startMs)
        => Create(kind, value, bangs, default, startMs) with { Visible = false, InWorld = true, Target = target, Feet = feet, Head = head };

    /// <summary>index 番目の文字の、<see cref="GlyphSheet.Sprites"/> での番号。</summary>
    public readonly int SpriteIndex(int index, bool glow) => GlyphSheet.IndexOf(Kind, glyphs[index], glow);

    /// <summary>index 番目の文字を、どの画像でどこに描くか。描くものがなければ false。</summary>
    public readonly bool TryPlace(GlyphSheet sheet, int index, bool glow, float ageMs, out Sprite sprite, out Vector2 topLeft, out float alpha, float bounce = 1f)
    {
        var style = NumberStyle.Of(Kind);
        var pose = style.Pose(ageMs, index, bounce);
        sprite = sheet.Get(Kind, glyphs[index], glow);
        alpha = pose.Alpha;
        topLeft = default;
        if (sprite.IsEmpty || alpha <= 0f) return false;

        var px = sheet.BasePx * style.SizeRatio;
        var left = -WidthRatio / 2f;
        var center = index < digits
            ? left + ((index + 0.5f) * DigitAdvance)
            : left + (digits * DigitAdvance) + ((index - digits + 0.5f) * BangAdvance);

        // 止まっているときににじまないよう、ピクセルの境目に合わせる。
        // Position を足す前に丸めるので、数字全体が動いても桁の間隔は変わらない。
        topLeft = Position + new Vector2(MathF.Round(center * px), -pose.Height * px) + sprite.Offset;
        return true;
    }
}
