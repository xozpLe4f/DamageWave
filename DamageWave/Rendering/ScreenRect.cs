using System;
using System.Numerics;

namespace DamageWave.Rendering;

/// <summary>画面上の長方形(ピクセル)。</summary>
internal readonly record struct ScreenRect(Vector2 Min, Vector2 Max)
{
    public bool IsEmpty => !(Max.X > Min.X && Max.Y > Min.Y);

    public ScreenRect Intersect(in ScreenRect other) => new(Vector2.Max(Min, other.Min), Vector2.Min(Max, other.Max));

    public ScreenRect Union(in ScreenRect other)
    {
        if (IsEmpty) return other;
        return other.IsEmpty ? this : new(Vector2.Min(Min, other.Min), Vector2.Max(Max, other.Max));
    }

    /// <summary>ui のうち、数字がかかっている部分。なければ空。ピクセルの境目に合わせる。</summary>
    public static ScreenRect CoveredPart(in ScreenRect ui, ReadOnlySpan<LiveNumber> numbers, in ScreenRect screen, GlyphSheet sheet, float bounce = 1f, KindEffects effects = default)
    {
        var visible = ui.Intersect(screen);
        ScreenRect covered = default;
        if (visible.IsEmpty) return covered;

        foreach (ref readonly var number in numbers)
        {
            if (!number.Active || !number.Visible) continue;
            var shared = visible.Intersect(number.Bounds(sheet, bounce, effects.Of(number.Kind)));
            if (!shared.IsEmpty) covered = covered.Union(shared);
        }

        if (covered.IsEmpty) return default;
        var min = screen.Min + Floor(covered.Min - screen.Min);
        var max = screen.Min + Ceiling(covered.Max - screen.Min);
        return new ScreenRect(min, max).Intersect(screen);
    }

    private static Vector2 Floor(Vector2 v) => new(MathF.Floor(v.X), MathF.Floor(v.Y));

    private static Vector2 Ceiling(Vector2 v) => new(MathF.Ceiling(v.X), MathF.Ceiling(v.Y));
}
