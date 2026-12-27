using System;
using DamageWave.Rendering;

namespace DamageWave;

/// <summary>叩きつけに足すエフェクトの、保存する設定。自分の攻撃の種類ごとに1つずつ持つ。</summary>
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

    /// <summary>残像。濃さと、広がりきったときの大きさは%。</summary>
    public bool Echo { get; set; } = true;

    public int EchoStrength { get; set; } = 100;

    public int EchoSpread { get; set; } = 170;

    /// <summary>残像が、ぶつかってから消えるまでの長さ(ミリ秒)。1.19.1 までは 380 だった。</summary>
    public int EchoTime { get; set; } = 700;

    /// <summary>火花。数は上下に同じだけ出すので、必ず偶数にする。飛ぶ距離は%。</summary>
    public bool Sparks { get; set; } = true;

    public SparkStyle SparkStyle { get; set; } = SparkStyle.Burst;

    public int SparkCount { get; set; } = 26;

    public int SparkDistance { get; set; } = 130;

    /// <summary>左から右へ走る光。明るさは%。</summary>
    public bool Shine { get; set; }

    public int ShineStrength { get; set; } = 100;

    internal SlamEffects ToEffects() => new(
        Echo ? EchoStrength / 100f : 0f, EchoSpread / 100f, Sparks ? SparkCount : 0, SparkDistance / 100f, SparkStyle, Shine ? ShineStrength / 100f : 0f, EchoTime);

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
