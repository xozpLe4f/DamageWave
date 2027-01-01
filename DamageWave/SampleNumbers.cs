using DamageWave.Rendering;

namespace DamageWave;

/// <summary>見た目を確かめるための、種類ごとの決まった数字。</summary>
internal static class SampleNumbers
{
    /// <summary>自分が受けたダメージの左に出す、技の名前の見本。</summary>
    public const string ActionName = "技の名前";

    /// <summary>motions は種類ごとの動き。カウントアップは、桁の多い数字のほうが増え方が分かりやすい。</summary>
    public static (uint Value, int Bangs) Of(NumberKind kind, in KindMotions motions) => kind switch
    {
        NumberKind.Normal when motions.Normal == MotionStyle.Count => (94502, 0),
        NumberKind.Normal => (48207, 0),
        NumberKind.Direct => (60482, 0),
        NumberKind.Critical => (76315, 1),
        NumberKind.CriticalDirect => (152092, 2),
        NumberKind.Heal => (24680, 0),
        NumberKind.Taken => (38417, 0),
        NumberKind.DamageOverTime => (8203, 0),
        NumberKind.MpHeal => (1500, 0),
        NumberKind.Other => (64105, 0),
        _ => (29350, 0),
    };
}
