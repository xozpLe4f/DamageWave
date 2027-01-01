using System;
using System.Numerics;

namespace DamageWave.Rendering;

/// <summary>1文字の状態。高さは文字サイズに対する比、上が正。</summary>
internal readonly record struct GlyphPose(float Height, float Alpha);

/// <summary>
/// 叩きつけている数字全体の状態。長さは文字サイズに対する比で、下と右が正。
/// Flash は文字そのものの輝き、Strong は外側へ広がる光、Streak は横に走る光の線の強さ。
/// </summary>
internal readonly record struct SlamPose(float Scale, float Alpha, float Flash, float Strong, Vector2 Shake, Vector2 StreakScale, float Streak);

/// <summary>カウントアップの状態。Value は今見せる値、Settled は値が揃ったか、Light は揃ったときの光の強さ(0〜1)。</summary>
internal readonly record struct CountPose(uint Value, bool Settled, float Alpha, float Height, float Light);

/// <summary>
/// 桁ごとに弾む1文字の状態。Slide は、左へのずれがどれだけ残っているか(1から0)。
/// Settled は揺れが終わったか。そのあとは止まり、最後に縮みながら消える。
/// </summary>
internal readonly record struct PopPose(Vector2 Scale, float Alpha, float Slide, bool Settled);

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
    private const float NameAppearMs = 90f;

    private const float LightFromMs = 220f;
    private const float LightToMs = 460f;

    /// <summary>叩きつけた数字の大きさが落ち着く時刻。ここからは、止まったまま消えるのを待つ。</summary>
    public const float SlamSettleMs = 270f;

    /// <summary>叩きつけの、いちばん大きいときの倍率。</summary>
    public const float SlamStartScale = 1.75f;

    private const float SlamHoldMs = 50f;
    private const float SlamHitMs = 140f;
    private const float SlamReboundMs = 200f;
    private const float FlashToMs = 360f;
    private const float StrongToMs = 500f;
    private const float StreakToMs = 400f;

    /// <summary>数字を出してから、火花の大半が消えるまでの時間。</summary>
    public const float SparkLifeMs = 460f;

    /// <summary>カウントアップの段階の数と、値が揃う時刻。仕様書では467ミリ秒だが、遅く感じたので縮めてある。そのあとの長さは変えない。</summary>
    public const int CountSteps = 15;
    public const float CountToMs = 350f;
    private const float CountRiseFromMs = CountToMs + 303f;
    public const float CountEndMs = CountRiseFromMs + 370f;
    private const float CountLightMs = 240f;
    private const float CountAppearMs = 100f;

    /// <summary>カウントアップの数字が、消えながら上がる高さ。</summary>
    public const float CountRise = 1.27f;

    /// <summary>桁ごとに弾む動きの、隣の文字との時間差。</summary>
    public const float PopStepMs = 25f;

    private const float PopAppearMs = 20f;
    private const float PopLandMs = 143f;
    private const float PopSettleMs = 485f;
    private const float PopFadeFromMs = 1050f;
    private const float PopEndMs = 1150f;

    /// <summary>消えるときに縮む割合。</summary>
    private const float PopShrink = 0.6f;

    private static readonly (float Ms, float Scale)[] PopWidth =
    [
        (0f, 2.50f), (60f, 1.55f), (PopLandMs, 1.65f), (222f, 0.98f), (320f, 1.25f), (410f, 0.91f), (PopSettleMs, 1f),
    ];

    private static readonly (float Ms, float Scale)[] PopHeight =
    [
        (0f, 2f), (55f, 2f), (PopLandMs, 1f), (215f, 1.26f), (325f, 1.01f), (410f, 1.13f), (PopSettleMs, 1f),
    ];

    private const float ShineStepMs = 35f;
    private const float ShineFromMs = 400f;
    private const float ShinePeakMs = 460f;
    private const float ShineToMs = 600f;

    private static readonly (float Ms, Vector2 Offset)[] ShakeSteps =
    [
        (SlamHitMs, default), (166f, new(-0.20f, 0.12f)), (196f, new(0.16f, -0.08f)), (226f, new(-0.08f, 0.04f)), (260f, default),
    ];

    private static readonly float[] EaseTable = BuildBezier(0.25f, 0.1f, 0.25f, 1f);
    private static readonly float[] EaseOutTable = BuildBezier(0f, 0f, 0.58f, 1f);
    private static readonly float[] EaseInTable = BuildBezier(0.42f, 0f, 1f, 1f);
    private static readonly float[] EaseInOutTable = BuildBezier(0.42f, 0f, 0.58f, 1f);
    private static readonly float[] StrikeTable = BuildBezier(0.5f, 0f, 0.9f, 0.6f);
    private static readonly float[] EchoTable = BuildBezier(0.15f, 0.7f, 0.4f, 1f);

    /// <summary>動き終わって止まり、まだ消え始めていない時刻。数字を残しておくときは、ここで時間を止める。</summary>
    public static float KeepAtMs(MotionStyle motion) => motion switch
    {
        MotionStyle.Count => CountRiseFromMs,
        MotionStyle.Pop => PopFadeFromMs,
        _ => FadeFromMs,
    };

    /// <summary>左から index 番目の文字のウェーブ。peak は最高点の高さ。shown なら、もう出ていた数字を動かし直すので、順番が来ていない桁も見せておく。</summary>
    public static GlyphPose Wave(float ageMs, int index, float peak, bool shown = false)
    {
        if (ageMs < 0f || ageMs >= WaveLifeMs) return default;

        var t = ageMs - (index * StepMs);
        if (t <= 0f) return shown ? new GlyphPose(0f, 1f) : default;

        var fade = 1f - Progress(ageMs, FadeFromMs, WaveLifeMs);
        return new GlyphPose(WaveHeight(t) * peak, shown ? fade : EaseOut(t / OpaqueMs) * fade);
    }

    /// <summary>技の名前の濃さ。動かずに現れ、数字と同じときに薄くなって消える。</summary>
    public static float NameAlpha(float ageMs)
        => ageMs < 0f || ageMs >= WaveLifeMs ? 0f : EaseOut(MathF.Min(1f, ageMs / NameAppearMs)) * (1f - Progress(ageMs, FadeFromMs, WaveLifeMs));

    /// <summary>左から index 番目の文字が着地したときの光の強さ(0〜1)。跳ねる動きと同じだけ遅れて始まる。</summary>
    public static float LandingLight(float ageMs, int index)
    {
        var t = ageMs - (index * StepMs);
        if (t <= LightFromMs || t >= LightToMs) return 0f;
        return t < LandMs ? Ease(Progress(t, LightFromMs, LandMs)) : 1f - EaseOut(Progress(t, LandMs, LightToMs));
    }

    /// <summary>叩きつけ。桁ごとの時間差はなく、数字全体が1つのかたまりで動く。</summary>
    public static SlamPose Slam(float ageMs)
    {
        if (ageMs < 0f || ageMs >= WaveLifeMs) return default;

        var streak = ageMs < SlamHitMs ? 0f : 1f - EaseOut(Progress(ageMs, SlamHitMs, StreakToMs));
        return new SlamPose(
            SlamScale(ageMs),
            1f - Ease(Progress(ageMs, FadeFromMs, WaveLifeMs)),
            1f - EaseOut(Progress(ageMs, SlamHitMs, FlashToMs)),
            ageMs < SlamHitMs ? 0.7f + (0.3f * Ease(ageMs / SlamHitMs)) : 1f - EaseOut(Progress(ageMs, SlamHitMs, StrongToMs)),
            Shake(ageMs),
            new Vector2(float.Lerp(1f, 0.55f, streak), float.Lerp(0.30f, 1f, streak)),
            streak);
    }

    /// <summary>
    /// 残像の濃さ(1から0)と、広がりがどこまで進んだか(0から1)。fromMs は広がり始める時刻、lastMs は、そこから消えるまでの長さ。
    /// 濃いままで広がり、終わりに近づくほど早く薄くなる。
    /// </summary>
    public static (float Strength, float Step) Echo(float ageMs, float lastMs, float fromMs = SlamHitMs)
    {
        if (ageMs < fromMs || ageMs >= fromMs + lastMs) return default;
        var passed = (ageMs - fromMs) / lastMs;
        return (1f - (passed * passed), Sample(EchoTable, passed));
    }

    /// <summary>
    /// 残像が広がり始める時刻。叩きつけはぶつかった瞬間、カウントアップは値が揃った瞬間で、数字全体が一度に広がる。
    /// ほかの動きでは、turn 番目の文字が着地した瞬間に、その文字だけが広がる。
    /// </summary>
    public static float EchoFromMs(MotionStyle motion, int turn) => motion switch
    {
        MotionStyle.Slam => SlamHitMs,
        MotionStyle.Count => CountToMs,
        MotionStyle.Pop => (turn * PopStepMs) + PopLandMs,
        _ => (turn * StepMs) + LandMs,
    };

    /// <summary>
    /// カウントアップ。value の15分の1から15段階で増え、揃ったあと、上へ動きながら消える。
    /// from があれば、もう出ている数字がそこから増えるので、15分の1ずつ近づき、薄くはしない。
    /// </summary>
    public static CountPose Count(float ageMs, uint value, uint from = 0)
    {
        if (ageMs < 0f || ageMs >= CountEndMs) return default;

        var settled = ageMs >= CountToMs;
        var step = settled ? CountSteps : Math.Min(CountSteps - 1, (int)(ageMs * (CountSteps - 1) / CountToMs) + 1);

        // 最後は必ず元の値にする。途中は、桁があふれないよう大きな型で掛けてから割る。
        var start = Math.Min(from, value);
        var shown = settled ? value : (uint)Math.Max(1UL, start + ((ulong)(value - start) * (uint)step / CountSteps));
        var rising = Progress(ageMs, CountRiseFromMs, CountEndMs);
        return new CountPose(
            shown,
            settled,
            ageMs < CountAppearMs && start == 0 ? 0.2f + (0.8f * ageMs / CountAppearMs) : 1f - rising,
            CountRise * rising * rising * (3f - (2f * rising)),
            settled ? 1f - Progress(ageMs, CountToMs, CountToMs + CountLightMs) : 0f);
    }

    /// <summary>桁ごとに弾む動き。turn は、左から数えた順番。</summary>
    public static PopPose Pop(float ageMs, int turn)
    {
        var t = ageMs - (turn * PopStepMs);
        if (t <= 0f || t >= PopEndMs) return default;

        var gone = Progress(t, PopFadeFromMs, PopEndMs);
        return new PopPose(
            new Vector2(Along(PopWidth, t, rushed: true), Along(PopHeight, t, rushed: false)) * (1f - (PopShrink * gone)),
            MathF.Min(1f, t / PopAppearMs) * (1f - (gone * gone)),
            PopSlide(t),
            t >= PopSettleMs);
    }

    /// <summary>文字が出てから t ミリ秒の、左へのずれの残り(1から0)。勢いを落としながら、着地と同時に 0 になる。</summary>
    public static float PopSlide(float t)
    {
        var left = 1f - Progress(t, 0f, PopLandMs);
        return left * left * MathF.Sqrt(left);
    }

    /// <summary>桁ごとに弾む数字の、最後の文字が消える時刻。turns は、順番の数。</summary>
    public static float PopLifeMs(int turns) => ((turns - 1) * PopStepMs) + PopEndMs;

    /// <summary>表の間をなめらかにつなぐ。rushed なら、最初の区間だけは一気に変わり始める。</summary>
    private static float Along((float Ms, float Scale)[] keys, float t, bool rushed)
    {
        for (var i = 1; i < keys.Length; i++)
        {
            if (t >= keys[i].Ms) continue;
            var p = Progress(t, keys[i - 1].Ms, keys[i].Ms);
            return float.Lerp(keys[i - 1].Scale, keys[i].Scale, rushed && i == 1 ? 1f - ((1f - p) * (1f - p)) : p * p * (3f - (2f * p)));
        }

        return 1f;
    }

    /// <summary>叩きつけのあと、左から右へ走る光が index 番目の文字を照らす強さ(0〜1)。</summary>
    public static float ShineLight(float ageMs, int index)
    {
        var t = ageMs - (index * ShineStepMs);
        if (t <= ShineFromMs || t >= ShineToMs) return 0f;
        return t < ShinePeakMs ? EaseOut(Progress(t, ShineFromMs, ShinePeakMs)) : 1f - EaseIn(Progress(t, ShinePeakMs, ShineToMs));
    }

    private static float SlamScale(float t)
    {
        if (t < SlamHoldMs) return SlamStartScale;
        if (t < SlamHitMs) return float.Lerp(SlamStartScale, 0.90f, Sample(StrikeTable, Progress(t, SlamHoldMs, SlamHitMs)));
        if (t < SlamReboundMs) return float.Lerp(0.90f, 1.06f, EaseOut(Progress(t, SlamHitMs, SlamReboundMs)));
        if (t < SlamSettleMs) return float.Lerp(1.06f, 1f, Sample(EaseInOutTable, Progress(t, SlamReboundMs, SlamSettleMs)));
        return 1f;
    }

    private static Vector2 Shake(float t)
    {
        for (var i = 1; i < ShakeSteps.Length; i++)
        {
            var (from, start) = ShakeSteps[i - 1];
            var (to, end) = ShakeSteps[i];
            if (t >= from && t < to) return Vector2.Lerp(start, end, Ease(Progress(t, from, to)));
        }

        return default;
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

    private static float Ease(float x) => Sample(EaseTable, x);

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
