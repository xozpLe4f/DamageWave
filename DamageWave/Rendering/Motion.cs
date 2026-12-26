using System;

namespace DamageWave.Rendering;

/// <summary>1文字の状態。高さは文字サイズに対する比、上が正。</summary>
internal readonly record struct GlyphPose(float Height, float Alpha);

/// <summary>
/// 仕様書5章の動き。経過時間(ミリ秒)だけから決まるので、フレームレートに左右されない。
/// </summary>
internal static class Motion
{
    public const float WaveLifeMs = 1145f;

    private const float StepMs = 38.4f;
    private const float OpaqueMs = 37f;
    private const float PeakMs = 124f;
    private const float LandMs = 246f;
    private const float ReboundMs = 323f;
    private const float RestMs = 401f;
    private const float ReboundRatio = 0.28f;
    private const float FadeFromMs = 923f;

    private static readonly float[] EaseOutTable = BuildBezier(0f, 0f, 0.58f, 1f);
    private static readonly float[] EaseInTable = BuildBezier(0.42f, 0f, 1f, 1f);

    /// <summary>左から index 番目の文字のウェーブ。peak は最高点の高さ。</summary>
    public static GlyphPose Wave(float ageMs, int index, float peak)
    {
        if (ageMs < 0f || ageMs >= WaveLifeMs) return default;

        var t = ageMs - (index * StepMs);
        if (t <= 0f) return default;

        var fade = 1f - Progress(ageMs, FadeFromMs, WaveLifeMs);
        return new GlyphPose(WaveHeight(t) * peak, EaseOut(t / OpaqueMs) * fade);
    }

    private static float WaveHeight(float t)
    {
        if (t < PeakMs) return EaseOut(t / PeakMs);
        if (t < LandMs) return 1f - EaseIn((t - PeakMs) / (LandMs - PeakMs));
        if (t < ReboundMs) return ReboundRatio * EaseOut((t - LandMs) / (ReboundMs - LandMs));
        if (t < RestMs) return ReboundRatio * (1f - EaseIn((t - ReboundMs) / (RestMs - ReboundMs)));
        return 0f;
    }

    private static float Progress(float t, float from, float to) => Math.Clamp((t - from) / (to - from), 0f, 1f);

    private static float EaseOut(float x) => Sample(EaseOutTable, x);

    private static float EaseIn(float x) => Sample(EaseInTable, x);

    private static float Sample(float[] table, float x)
    {
        var position = Math.Clamp(x, 0f, 1f) * (table.Length - 1);
        var index = Math.Min((int)position, table.Length - 2);
        return float.Lerp(table[index], table[index + 1], position - index);
    }

    /// <summary>CSSの cubic-bezier(x1, y1, x2, y2) を、描画中に解かなくて済むよう表にする。</summary>
    private static float[] BuildBezier(double x1, double y1, double x2, double y2)
    {
        var table = new float[513];
        for (var i = 0; i < table.Length; i++)
        {
            var x = i / (double)(table.Length - 1);
            double low = 0, high = 1;
            for (var step = 0; step < 40; step++)
            {
                var middle = (low + high) / 2;
                if (Curve(x1, x2, middle) < x) low = middle;
                else high = middle;
            }

            table[i] = (float)Curve(y1, y2, (low + high) / 2);
        }

        table[0] = 0f;
        table[^1] = 1f;
        return table;

        static double Curve(double a, double b, double s)
            => (3 * a * s * (1 - s) * (1 - s)) + (3 * b * s * s * (1 - s)) + (s * s * s);
    }
}
