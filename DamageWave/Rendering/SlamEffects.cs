using System;
using System.Numerics;

namespace DamageWave.Rendering;

/// <summary>火花の見た目。番号で保存されるので、並びを変えない。</summary>
public enum SparkStyle
{
    /// <summary>鋭い光が四方へ走り、そのあとに光の粒が残る。</summary>
    Burst,

    /// <summary>数字の後ろから、鋭い光が四方へ走る。</summary>
    Needle,

    /// <summary>先が白く光り、後ろへ細く消えていく尾を引く。</summary>
    Trail,

    /// <summary>大きさの違う光の粒が飛び散る。</summary>
    Ember,
}

/// <summary>
/// 数字に足すエフェクトの強さ。どれも 0 なら出さない。残像はどの動きにも付き、火花と走る光は叩きつけだけに付く。
/// Echo は残像の濃さ、EchoSpread は残像が広がりきったときの倍率、Sparks は火花の数、
/// SparkReach は火花が飛ぶ距離の倍率、Shine は左から右へ走る光の明るさ、EchoMs は残像が消えるまでの長さ。
/// </summary>
internal readonly record struct SlamEffects(float Echo, float EchoSpread, int Sparks, float SparkReach, SparkStyle SparkStyle, float Shine, float EchoMs = 700f);

/// <summary>自分の攻撃の種類ごとの、数字に足すエフェクト。ほかの種類には、いつも何も足さない。</summary>
internal readonly record struct KindEffects(SlamEffects Normal, SlamEffects Direct, SlamEffects Critical, SlamEffects CriticalDirect, SlamEffects DamageOverTime = default)
{
    public SlamEffects Of(NumberKind kind) => kind switch
    {
        NumberKind.Normal => Normal,
        NumberKind.Direct => Direct,
        NumberKind.Critical => Critical,
        NumberKind.CriticalDirect => CriticalDirect,
        NumberKind.DamageOverTime => DamageOverTime,
        _ => default,
    };
}

/// <summary>
/// 火花の画像の形。長さは文字サイズに対する比。
/// 画像は後ろの端(0)から先端(Length)へ横向きに描き、その前後と上下に、光がにじむ余白を付ける。
/// </summary>
internal readonly record struct SparkShape(float Length, float Tail, float Tip, float Half)
{
    public float Width => Tail + Length + Tip;

    public static SparkShape Of(SparkStyle style) => style switch
    {
        SparkStyle.Trail => new(1.2f, 0.05f, 0.20f, 0.20f),
        SparkStyle.Needle => new(2.4f, 0.05f, 0.05f, 0.15f),
        _ => new(0f, 0.25f, 0.25f, 0.25f),
    };
}

/// <summary>
/// 火花1本の、ある時刻の状態。長さは文字サイズに対する比で、下と右が正。
/// Look は使う画像の種類、Tip は数字の中心から見た先端の位置、Size は画像の長さと太さに掛ける倍率。
/// </summary>
internal readonly record struct Spark(SparkStyle Look, Vector2 Tip, Vector2 Direction, Vector2 Size, float Alpha)
{
    /// <summary>同時に出ている火花がこの数を超えるときは、新しい数字の火花を減らす。</summary>
    public const int MaxTotal = 104;
    public const int FewCount = 8;

    /// <summary>飛ぶ距離の倍率が1のときに、数字の端からいちばん遠くまで届く長さ。</summary>
    public const float Farthest = 4.3f;

    private const float HitMs = 140f;
    private const float Degree = MathF.PI / 180f;

    /// <summary>数字の後ろに描くか。鋭い光は長いので、手前に描くと数字が読みにくくなる。</summary>
    public bool Behind => Look == SparkStyle.Needle;

    /// <summary>
    /// index 番目の火花。まだ出ていないか、もう消えていれば false。width は数字全体の幅、seed は数字ごとに変わる番号。
    /// ばらつきは決まった式で作るので、出ている間は同じ火花が続いて動く。
    /// </summary>
    public static bool TryPose(int index, in SlamEffects effects, int count, float width, uint seed, float ageMs, out Spark spark)
    {
        var reach = effects.SparkReach;
        var rays = ((count * 3) + 2) / 5;
        spark = effects.SparkStyle switch
        {
            SparkStyle.Burst when index < rays => Needle(index, rays, width, reach, seed, ageMs),
            SparkStyle.Burst => Ember(index - rays, count - rays, width, reach, seed, ageMs),
            SparkStyle.Trail => Trail(index, count, width, reach, seed, ageMs),
            SparkStyle.Needle => Needle(index, count, width, reach, seed, ageMs),
            _ => Ember(index, count, width, reach, seed, ageMs),
        };
        return spark.Alpha > 0f;
    }

    private static Spark Trail(int index, int count, float width, float reach, uint seed, float ageMs)
    {
        // 大きな火花は少なく、小さな火花を多くする。
        var big = Random(index, seed, 1);
        big *= big;
        if (!Alive(ageMs, Random(index, seed, 4) * 12f, float.Lerp(240f, 400f, Random(index, seed, 3)), out var p)) return default;

        var (start, direction) = Leave(index, count, width, seed, 55f, 18f, 0.22f);
        var left = 1f - p;
        var distance = float.Lerp(1.1f, 3.6f, (0.35f * Random(index, seed, 5)) + (0.65f * big)) * reach * Burst(p, 5f);

        // 尾は速いほど長い。飛び出したばかりのときは、飛んだ距離より長くならない。
        var length = MathF.Min(distance + 0.15f, float.Lerp(0.8f, 2.3f, big) * (0.24f + (0.76f * left * left)));
        return new Spark(SparkStyle.Trail, start + (direction * distance), direction, new Vector2(length / 1.2f, float.Lerp(0.65f, 1.35f, big)), 1f - (p * p * p));
    }

    private static Spark Ember(int index, int count, float width, float reach, uint seed, float ageMs)
    {
        if (!Alive(ageMs, Random(index, seed, 4) * 16f, float.Lerp(300f, 500f, Random(index, seed, 3)), out var p)) return default;

        var big = Random(index, seed, 1);
        var (start, direction) = Leave(index, count, width, seed, 50f, 26f, 0.25f);
        var left = 1f - p;
        var fast = left * left * left * left;
        var distance = float.Lerp(0.8f, 3.4f, Random(index, seed, 5)) * reach * Burst(p, 5f);
        var size = float.Lerp(0.6f, 1.8f, big * big) * (1f - (0.55f * p));
        var twinkle = 0.78f + (0.22f * MathF.Sin((p * 26f) + (big * 6.283f)));
        return new Spark(SparkStyle.Ember, start + (direction * distance), direction, new Vector2(size * (1f + (2.6f * fast)), size), (1f - (p * p)) * twinkle);
    }

    private static Spark Needle(int index, int count, float width, float reach, uint seed, float ageMs)
    {
        if (!Alive(ageMs, Random(index, seed, 4) * 8f, float.Lerp(200f, 330f, Random(index, seed, 3)), out var p)) return default;

        var around = (index + (Random(index, seed, 0) * 0.9f)) / count * MathF.Tau;
        var direction = new Vector2(MathF.Cos(around), MathF.Sin(around));
        var start = new Vector2(direction.X * width * 0.34f, direction.Y * 0.12f);
        var big = Random(index, seed, 1);
        var full = float.Lerp(1.3f, 3.7f, big * MathF.Sqrt(big)) * reach;
        var tip = full * Burst(p, 4.5f);
        var tail = full * 0.92f * p * p;
        if (tip - tail < 0.02f) return default;
        return new Spark(SparkStyle.Needle, start + (direction * tip), direction, new Vector2((tip - tail) / 2.4f, float.Lerp(0.8f, 1.6f, big) * (1f - (0.4f * p))), 1f - (p * p));
    }

    /// <summary>数字の上下から飛び出す位置と向き。端へ行くほど外側へ傾け、並びも少し崩す。</summary>
    private static (Vector2 Start, Vector2 Direction) Leave(int index, int count, float width, uint seed, float edgeTilt, float jitter, float height)
    {
        var place = (((index / 2) + Random(index, seed, 0)) / Math.Max(1, count / 2)) - 0.5f;
        var tilt = ((place * 2f * edgeTilt) + ((Random(index, seed, 2) - 0.5f) * 2f * jitter)) * Degree;
        var side = index % 2 == 0 ? 1f : -1f;
        return (new Vector2(place * width * 0.96f, side * height), new Vector2(MathF.Sin(tilt), side * MathF.Cos(tilt)));
    }

    /// <summary>はじめから少し進んでいて、一気に飛び出し、だんだん遅くなる動き(0から1)。</summary>
    private static float Burst(float progress, float power) => 1f - (0.82f * MathF.Pow(1f - progress, power));

    private static bool Alive(float ageMs, float delayMs, float lifeMs, out float progress)
    {
        progress = (ageMs - HitMs - delayMs) / lifeMs;
        return progress is >= 0f and < 1f;
    }

    /// <summary>0 以上 1 未満の、ばらついた値。同じ引数なら、いつも同じ値になる。</summary>
    private static float Random(int index, uint seed, uint salt)
    {
        var mixed = ((uint)index * 73856093u) ^ (seed * 19349663u) ^ ((salt + 1u) * 83492791u);
        mixed ^= mixed >> 13;
        mixed *= 0x5BD1E995u;
        mixed ^= mixed >> 15;
        mixed *= 0x27D4EB2Du;
        mixed ^= mixed >> 13;
        return (mixed & 0xFFFFFFu) / 16777216f;
    }
}
