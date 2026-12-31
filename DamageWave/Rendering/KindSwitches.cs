namespace DamageWave.Rendering;

/// <summary>自分の攻撃の種類ごとのオンとオフ。ほかの種類は、いつもオフ。</summary>
internal readonly record struct KindSwitches(bool Normal, bool Direct, bool Critical, bool CriticalDirect, bool DamageOverTime = false)
{
    public bool Of(NumberKind kind) => kind switch
    {
        NumberKind.Normal => Normal,
        NumberKind.Direct => Direct,
        NumberKind.Critical => Critical,
        NumberKind.CriticalDirect => CriticalDirect,
        NumberKind.DamageOverTime => DamageOverTime,
        _ => false,
    };

    /// <summary>叩きつけのほかの動きで、残像を出す種類。</summary>
    public static KindSwitches Echoes(KindMotions motions, KindEffects effects)
    {
        return new(On(NumberKind.Normal), On(NumberKind.Direct), On(NumberKind.Critical), On(NumberKind.CriticalDirect), On(NumberKind.DamageOverTime));

        bool On(NumberKind kind) => motions.Of(kind) != MotionStyle.Slam && effects.Of(kind).Echo > 0f;
    }
}
