using System;
using DamageWave.Rendering;

namespace DamageWave;

/// <summary>数字に足すエフェクトの、保存する設定。自分の攻撃の種類ごとに1つずつ持つ。</summary>
public sealed class EffectSettings
{
    public const int MinStrength = 10;
    public const int MinEchoSpread = 120;
    public const int MaxEchoSpread = 220;
    public const int MinEchoTime = 300;
    public const int MaxEchoTime = 1000;
    public const int MinSparks = 6;
    public const int MaxSparks = 40;
    public const int MinSparkDistance = 50;
    public const int MaxSparkDistance = 200;

    /// <summary>叩きつけの残像を出すか。</summary>
    public bool Echo { get; set; } = true;

    /// <summary>ほかの動きでの残像。1.21.0 までは出なかったので、選ばれるまでは出さない。</summary>
    public bool WaveEcho { get; set; }

    public bool CountEcho { get; set; }

    public bool PopEcho { get; set; }

    /// <summary>残像の濃さと、広がりきったときの大きさ(%)。どの動きの残像にも使う。</summary>
    public int EchoStrength { get; set; } = 100;

    public int EchoSpread { get; set; } = 170;

    /// <summary>残像が、広がり始めてから消えるまでの長さ(ミリ秒)。1.19.1 までは 380 だった。</summary>
    public int EchoTime { get; set; } = 700;

    /// <summary>火花。数は上下に同じだけ出すので、必ず偶数にする。飛ぶ距離は%。</summary>
    public bool Sparks { get; set; } = true;

    public SparkStyle SparkStyle { get; set; } = SparkStyle.Burst;

    public int SparkCount { get; set; } = 26;

    public int SparkDistance { get; set; } = 130;

    /// <summary>左から右へ走る光。明るさは%。</summary>
    public bool Shine { get; set; }

    public int ShineStrength { get; set; } = 100;

    internal bool HasEcho(MotionStyle motion) => motion switch
    {
        MotionStyle.Slam => Echo,
        MotionStyle.Count => CountEcho,
        MotionStyle.Pop => PopEcho,
        _ => WaveEcho,
    };

    internal void SetEcho(MotionStyle motion, bool on)
    {
        switch (motion)
        {
            case MotionStyle.Slam: Echo = on; break;
            case MotionStyle.Count: CountEcho = on; break;
            case MotionStyle.Pop: PopEcho = on; break;
            default: WaveEcho = on; break;
        }
    }

    /// <summary>motion は、その種類で選ばれている動き。</summary>
    internal SlamEffects ToEffects(MotionStyle motion) => new(
        HasEcho(motion) ? EchoStrength / 100f : 0f, EchoSpread / 100f, Sparks ? SparkCount : 0, SparkDistance / 100f, SparkStyle, Shine ? ShineStrength / 100f : 0f, EchoTime);

    /// <summary>同じ値の、別の設定。</summary>
    internal EffectSettings Copy() => (EffectSettings)MemberwiseClone();

    /// <summary>ありえない値を直す。</summary>
    internal void Repair()
    {
        if (!Enum.IsDefined(SparkStyle)) SparkStyle = SparkStyle.Burst;
        EchoStrength = Math.Clamp(EchoStrength, MinStrength, 100);
        EchoSpread = Math.Clamp(EchoSpread, MinEchoSpread, MaxEchoSpread);
        EchoTime = Math.Clamp(EchoTime, MinEchoTime, MaxEchoTime);
        SparkCount = Math.Clamp(SparkCount / 2 * 2, MinSparks, MaxSparks);
        SparkDistance = Math.Clamp(SparkDistance, MinSparkDistance, MaxSparkDistance);
        ShineStrength = Math.Clamp(ShineStrength, MinStrength, 100);
    }
}
