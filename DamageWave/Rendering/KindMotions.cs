namespace DamageWave.Rendering;

/// <summary>数字の動き。番号で保存されるので、並びを変えない。</summary>
public enum MotionStyle
{
    /// <summary>左の桁から順に跳ねる。</summary>
    Wave,

    /// <summary>小さな値から増えていき、揃ったあと、上へ動きながら消える。</summary>
    Count,

    /// <summary>大きく現れて、一気に縮む。</summary>
    Slam,
}

/// <summary>自分の攻撃の種類ごとの動き。ほかの種類は、いつも波打つ。</summary>
internal readonly record struct KindMotions(MotionStyle Normal, MotionStyle Direct, MotionStyle Critical, MotionStyle CriticalDirect)
{
    public MotionStyle Of(NumberKind kind) => kind switch
    {
        NumberKind.Normal => Normal,
        NumberKind.Direct => Direct,
        NumberKind.Critical => Critical,
        NumberKind.CriticalDirect => CriticalDirect,
        _ => MotionStyle.Wave,
    };
}
