using DamageWave.Rendering;

namespace DamageWave.Capture;

/// <summary>数字を出した側が、自分から見て誰か。</summary>
internal enum SourceRole : byte
{
    /// <summary>捉えられなかった。</summary>
    Unknown,
    Me,
    MyPet,

    /// <summary>自分以外の味方。</summary>
    Other,
    Enemy,
}

/// <summary>数字を受けた側が、自分から見て誰か。</summary>
internal enum TargetRole : byte
{
    Unknown,
    Me,
    Friend,
    Enemy,
}

/// <summary>1件の表示をどう扱うか。Show と Hide 以外は、標準の表示のまま残す。</summary>
internal enum Verdict : byte
{
    /// <summary>標準の表示を止め、波打つ数字を出す。</summary>
    Show,

    /// <summary>標準の表示を止め、何も出さない。</summary>
    Hide,

    /// <summary>ダメージでも回復でもない。ミス、無効、バフとデバフなど。</summary>
    NotNumber,

    /// <summary>値が負。</summary>
    NoValue,

    /// <summary>誰が誰に出した数字か、はっきりしない。</summary>
    Unclear,

    /// <summary>設定で「標準のまま」が選ばれている。</summary>
    KeptStandard,
}

/// <summary>判定に使う値。IsTick は継続ダメージと継続回復。</summary>
internal readonly record struct Hit(int Kind, int Value, bool IsTick, SourceRole Source, TargetRole Target);

internal readonly record struct Decision(Verdict Verdict, NumberKind Number = NumberKind.Normal, int Bangs = 0);

/// <summary>ゲームから受け取った値だけで決まる判定。迷うものは標準の表示に任せる。</summary>
internal static class DamageJudge
{
    // Dalamud の FlyTextKind と同じ番号。0〜3はオートアタックと継続ダメージ、4〜7は技のダメージ。
    // それぞれ、通常、ダイレクトヒット、クリティカル、両方の順。
    private const int LastTickDamage = 3;
    private const int LastDamage = 7;
    private const int DirectHit = 1;
    private const int Critical = 2;
    private const int CriticalDirectHit = 3;
    private const int Healing = 21;
    private const int MpRecovery = 22;
    private const int HealingCritical = 34;

    /// <summary>技の番号が、どの表の番号かを表す値のうち、技を表すもの。</summary>
    private const byte FromAction = 1;

    /// <summary>
    /// 数字の左に技の名前を出す1件か。自分が受けた技のダメージだけで、オートアタックと継続ダメージは、標準の表示と同じく名前を出さない。
    /// actionKind は、一緒に届く番号が何の番号か。
    /// </summary>
    public static bool IsNamed(in Hit hit, in Decision decision, byte actionKind)
        => decision is { Verdict: Verdict.Show, Number: NumberKind.Taken } && !hit.IsTick && hit.Kind is > LastTickDamage and <= LastDamage && actionKind == FromAction;

    public static bool IsNumber(int kind) => IsDamage(kind) || kind is Healing or HealingCritical or MpRecovery;

    public static Decision Decide(in Hit hit)
    {
        if (!IsNumber(hit.Kind)) return new Decision(Verdict.NotNumber);

        // バリアなどで全部防いだときは、標準でも「0」と出る。0は普通の数字として扱う。
        if (hit.Value < 0) return new Decision(Verdict.NoValue);
        if (IsDamage(hit.Kind)) return DecideDamage(hit);
        return hit.Kind == MpRecovery ? DecideMp(hit) : DecideHeal(hit);
    }

    /// <summary>継続ダメージの番号か。オートアタックも同じ番号なので、継続ダメージの処理の中で届いたものだけに使う。</summary>
    public static bool IsTickDamage(int kind) => kind is >= 0 and <= LastTickDamage;

    private static bool IsDamage(int kind) => kind is >= 0 and <= LastDamage;

    private static Decision DecideDamage(in Hit hit)
    {
        var quality = hit.Kind % 4;

        // ゲームの標準と同じく、ダイレクトヒットだけなら「!」は付かない。
        var bangs = quality switch
        {
            Critical => 1,
            CriticalDirectHit => 2,
            _ => 0,
        };

        if (hit.Target == TargetRole.Me) return new Decision(Verdict.Show, NumberKind.Taken, bangs);

        if (hit.Source is SourceRole.Me or SourceRole.MyPet)
        {
            // ワイルドファイアの爆発は、継続ダメージと同じ処理の中で届くが、技のダメージの番号が付いている。
            var kind = hit.IsTick && IsTickDamage(hit.Kind) ? NumberKind.DamageOverTime : quality switch
            {
                DirectHit => NumberKind.Direct,
                Critical => NumberKind.Critical,
                CriticalDirectHit => NumberKind.CriticalDirect,
                _ => NumberKind.Normal,
            };
            return new Decision(Verdict.Show, kind, bangs);
        }

        if (hit.Target == TargetRole.Friend) return new Decision(Verdict.Show, NumberKind.Ally, bangs);
        if (hit.Target == TargetRole.Enemy && hit.Source == SourceRole.Other) return new Decision(Verdict.Show, NumberKind.Other, bangs);
        return new Decision(Verdict.Unclear);
    }

    /// <summary>自分が受けた分とかけた分だけを出す。ほかの人どうしの分は、標準の表示に任せる。</summary>
    private static Decision DecideMp(in Hit hit)
        => hit.Target == TargetRole.Me || hit.Source is SourceRole.Me or SourceRole.MyPet
            ? new Decision(Verdict.Show, NumberKind.MpHeal)
            : new Decision(Verdict.Unclear);

    private static Decision DecideHeal(in Hit hit)
    {
        var bangs = hit.Kind == HealingCritical ? 1 : 0;
        if (hit.Target == TargetRole.Me || hit.Source is SourceRole.Me or SourceRole.MyPet)
            return new Decision(Verdict.Show, NumberKind.Heal, bangs);

        // 他人が他人にかけた回復は出さない。
        if (hit.Target == TargetRole.Friend && hit.Source == SourceRole.Other) return new Decision(Verdict.Hide);
        return new Decision(Verdict.Unclear);
    }
}
