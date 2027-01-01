namespace DamageWave.Rendering;

/// <summary>
/// 自分の攻撃に選ばれた色(0xRRGGBB)。null なら、仕様書で決めた既定の色を使う。
/// Vivid は、選ばれた色から、くすまない濃淡を作る種類。
/// </summary>
internal readonly record struct Palette(uint? Normal = null, uint? Direct = null, uint? Critical = null, uint? CriticalDirect = null, uint? DamageOverTime = null, KindSwitches Vivid = default)
{
    /// <summary>選ばれた色を反映した見た目。</summary>
    public NumberStyle StyleOf(NumberKind kind)
    {
        var style = NumberStyle.Of(kind);
        if (ChosenFor(kind) is not { } hex) return style;

        // 通常ダメージの色に合わせる継続ダメージは、濃淡の作り方も合わせる。
        var vivid = kind == NumberKind.DamageOverTime && DamageOverTime is null ? Vivid.Normal : Vivid.Of(kind);
        return style.WithColor(Rgb.From(hex), vivid);
    }

    public uint? ChosenFor(NumberKind kind) => kind switch
    {
        // 継続ダメージの色を選んでいなければ、通常ダメージに合わせる。
        NumberKind.DamageOverTime => DamageOverTime ?? Normal,
        NumberKind.Normal => Normal,
        NumberKind.Direct => Direct,
        NumberKind.Critical => Critical,
        NumberKind.CriticalDirect => CriticalDirect,
        _ => null,
    };
}
