namespace DamageWave.Capture;

/// <summary>判定の結果に、設定で選ばれた種類ごとの扱いを当てはめる。</summary>
internal static class DisplayRule
{
    public static Decision Apply(in Decision decision, Settings settings)
    {
        // Hide と判定されるのは、他人が他人にかけた回復だけ。
        var mode = decision.Verdict switch
        {
            Verdict.Show => settings.ModeOf(decision.Number),
            Verdict.Hide => settings.OthersHeal,
            _ => (DisplayMode?)null,
        };

        return mode switch
        {
            DisplayMode.Standard => decision with { Verdict = Verdict.KeptStandard },
            DisplayMode.Hidden => decision with { Verdict = Verdict.Hide },
            _ => decision,
        };
    }
}
