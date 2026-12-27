using System;

namespace DamageWave.Capture;

/// <summary>敵に付いている継続ダメージの効果1つ。Source は付けた人、Mine は自分(かペット)が付けたものか。</summary>
internal readonly record struct Dot(uint Source, uint Status, bool Mine);

/// <summary>
/// 全員分をまとめて届く継続ダメージのうち、自分の分がどれだけかを推定する。
/// 効果ごとの1回分の量を、届いた合計と、そのとき付いていた効果の組み合わせから少しずつ割り出す(カルマンフィルター)。
/// 自分の効果だけのときは、届いた値がそのまま自分の分になる。混ざっているときは推定で、クリティカルなどのぶれは分からない。
/// </summary>
internal sealed class DotEstimate
{
    /// <summary>覚えておく効果の数。超えたら、いちばん長く見ていないものを忘れる。</summary>
    private const int Capacity = 48;

    /// <summary>1回ごとのぶれ(クリティカルと乱数)と、強化などで量そのものが変わっていく速さ。どちらも量に対する比。</summary>
    private const double TickSpread = 0.22;
    private const double Drift = 0.05;

    /// <summary>初めて見る効果の、量の見当の不確かさ。</summary>
    private const double FirstSpread = 0.8;

    private readonly (uint Source, uint Status)[] keys = new (uint, uint)[Capacity];
    private readonly double[] amount = new double[Capacity];
    private readonly double[,] spread = new double[Capacity, Capacity];
    private readonly long[] seen = new long[Capacity];
    private readonly double[] shared = new double[Capacity];
    private readonly int[] active = new int[Capacity];
    private int count;
    private long turn;
    private int level;

    /// <summary>1回分の value のうち、自分の分。dots は、その敵に付いている継続ダメージの効果のすべて。</summary>
    public uint Share(ReadOnlySpan<Dot> dots, uint value, int myLevel)
    {
        // レベルが変わる(シンクされる)と量が大きく変わるので、覚え直す。
        if (myLevel != level) count = 0;
        level = myLevel;

        if (dots.Length > Capacity) dots = dots[..Capacity];
        var mine = 0;
        foreach (var dot in dots) mine += dot.Mine ? 1 : 0;
        if (value == 0 || dots.Length == 0) return 0;

        // 自分の効果がないときの合計からも、ほかの人の量が分かるので、いつも覚える。
        turn++;
        Find(dots, value);
        var share = Learn(dots, value);
        if (mine == 0) return 0;

        // 自分の分だけのときは、推定しない。
        return mine == dots.Length ? value : (uint)Math.Clamp(Math.Round(share), 1, value);
    }

    /// <summary>今の効果に、覚えている場所を割り当てる。初めて見る効果の量は、分かっている分を引いた残りを等分して見当をつける。</summary>
    private void Find(ReadOnlySpan<Dot> dots, uint value)
    {
        var known = 0.0;
        var fresh = 0;
        for (var i = 0; i < dots.Length; i++)
        {
            active[i] = IndexOf(dots[i]);
            if (active[i] < 0)
            {
                fresh++;
                continue;
            }

            seen[active[i]] = turn;
            known += amount[active[i]];
        }

        if (fresh == 0) return;

        // 分かっている分が多すぎても、残りを0にはしない。
        var guess = Math.Max(value - known, 0.3 * value * fresh / dots.Length) / fresh;
        for (var i = 0; i < dots.Length; i++)
        {
            if (active[i] >= 0) continue;
            var slot = count < Capacity ? count++ : Oldest();
            keys[slot] = (dots[i].Source, dots[i].Status);
            amount[slot] = guess;
            seen[slot] = turn;
            for (var j = 0; j < Capacity; j++) spread[slot, j] = spread[j, slot] = 0;
            spread[slot, slot] = Square(guess * FirstSpread);
            active[i] = slot;
        }
    }

    /// <summary>届いた合計と見込みの差を、不確かな効果ほど多く割り振って、自分の分を求める。同じ差で、覚えている量も直す。</summary>
    private double Learn(ReadOnlySpan<Dot> dots, uint value)
    {
        var expected = 0.0;
        for (var i = 0; i < dots.Length; i++)
        {
            var slot = active[i];
            spread[slot, slot] += Square(amount[slot] * Drift);
            expected += amount[slot];
        }

        for (var j = 0; j < count; j++)
        {
            shared[j] = 0;
            for (var i = 0; i < dots.Length; i++) shared[j] += spread[active[i], j];
        }

        var total = 0.0;
        for (var i = 0; i < dots.Length; i++) total += shared[active[i]] + Square(amount[active[i]] * TickSpread);
        if (total <= 0) return (double)value / dots.Length;

        var gap = value - expected;
        var share = 0.0;
        for (var i = 0; i < dots.Length; i++)
        {
            if (!dots[i].Mine) continue;
            var slot = active[i];
            share += amount[slot] + ((shared[slot] + Square(amount[slot] * TickSpread)) / total * gap);
        }

        for (var j = 0; j < count; j++) amount[j] = Math.Max(1, amount[j] + (shared[j] / total * gap));
        for (var j = 0; j < count; j++)
            for (var k = 0; k < count; k++) spread[j, k] -= shared[j] * shared[k] / total;
        return share;
    }

    private int IndexOf(in Dot dot)
    {
        for (var i = 0; i < count; i++)
        {
            if (keys[i].Source == dot.Source && keys[i].Status == dot.Status) return i;
        }

        return -1;
    }

    private int Oldest()
    {
        var oldest = 0;
        for (var i = 1; i < count; i++)
        {
            if (seen[i] < seen[oldest]) oldest = i;
        }

        return oldest;
    }

    private static double Square(double x) => x * x;
}
