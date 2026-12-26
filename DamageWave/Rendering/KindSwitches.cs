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
}
