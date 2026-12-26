namespace DamageWave.Rendering;

/// <summary>自分の攻撃に選ばれた色(0xRRGGBB)。null なら、仕様書で決めた既定の色を使う。</summary>
internal readonly record struct Palette(uint? Normal = null, uint? Direct = null, uint? Critical = null, uint? CriticalDirect = null)
{
    /// <summary>選ばれた色を反映した見た目。</summary>
    public NumberStyle StyleOf(NumberKind kind)
    {
        var style = NumberStyle.Of(kind);
        return ChosenFor(kind) is { } hex ? style.WithColor(Rgb.From(hex)) : style;
    }

    public uint? ChosenFor(NumberKind kind) => kind switch
    {
        // 継続ダメージの色は、いつも通常ダメージに合わせる。
        NumberKind.Normal or NumberKind.DamageOverTime => Normal,
        NumberKind.Direct => Direct,
        NumberKind.Critical => Critical,
        NumberKind.CriticalDirect => CriticalDirect,
        _ => null,
    };
}
