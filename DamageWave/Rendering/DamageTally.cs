namespace DamageWave.Rendering;

/// <summary>
/// 自分の継続ダメージの、敵ごとの合計。しばらく次が来なければ、その敵の合計は0に戻す。
/// 数字が表示数の上限で省かれても合計は続くよう、出ている数字とは別に数える。
/// </summary>
internal sealed class DamageTally
{
    private const int Capacity = 64;

    private readonly Entry[] entries = new Entry[Capacity];

    private struct Entry
    {
        public Target Target;
        public uint Total;
        public double KeepUntilMs;
    }

    /// <summary>value を足し、足す前と後の合計を返す。時刻は、再生速度を掛けない実時間。</summary>
    public (uint Before, uint Total) Add(Target target, uint value, double nowMs, double keepMs)
    {
        var slot = 0;
        for (var i = 0; i < entries.Length; i++)
        {
            if (entries[i].Target == target && entries[i].KeepUntilMs > nowMs)
            {
                slot = i;
                break;
            }

            // 見つからなければ、いちばん早く用済みになるところを使う。
            if (entries[i].KeepUntilMs < entries[slot].KeepUntilMs) slot = i;
        }

        ref var entry = ref entries[slot];
        var before = entry.Target == target && entry.KeepUntilMs > nowMs ? entry.Total : 0;
        var total = value > uint.MaxValue - before ? uint.MaxValue : before + value;
        entry = new Entry { Target = target, Total = total, KeepUntilMs = nowMs + keepMs };
        return (before, total);
    }

    public void Clear() => System.Array.Clear(entries);
}
