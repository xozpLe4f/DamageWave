using System;
using System.Numerics;

namespace DamageWave.Rendering;

/// <summary>
/// 画面に出ている数字の一覧。対象への追従、重なりの回避、表示数の上限を受け持つ。
/// 長さの定数は、文字の基準サイズに対する比。
/// </summary>
internal sealed class NumberBoard
{
    public const int Capacity = 100;
    public const int DefaultLimit = 40;

    /// <summary>対象の頭から数字までの間隔。</summary>
    private const float Lift = 1.2f;

    /// <summary>頭上に出す数字を、画面の上端からこれだけ離す。3段まで積んでも画面に収まる。</summary>
    private const float HeadMargin = 5.2f;
    private const float HeadBottomMargin = 0.3f;

    /// <summary>体の位置に出す数字を、画面の上端と下端から離す長さ。下は、並べる高さの分だけ空ける。</summary>
    private const float BodyMargin = 1.0f;
    private const float BodyBottomMargin = 2.2f;

    /// <summary>隣り合う数字の左右の隙間。</summary>
    private const float Gap = 0.15f;

    /// <summary>頭上の数字を上に積む高さと、上が詰まっているときに下へずらす高さの限度。</summary>
    private const float MaxUp = 4.7f;
    private const float MaxDown = 3.5f;

    /// <summary>体の位置の数字を、1列に並べる高さの限度。超えたら左右の列を使う。</summary>
    private const float MaxColumn = 1.9f;

    /// <summary>継続ダメージの合計を、ほかの数字の段のすぐ下に置くときの隙間と、文字の高さ(その文字の大きさに対する比)。</summary>
    private const float TotalGap = 0.2f;
    private const float TextHeight = 0.72f;

    /// <summary>これより短い間に続けて届いた継続ダメージは、1回の動きにまとめる。</summary>
    private const double SameTickMs = 60;

    /// <summary>対象が画面に見えているかを調べるときの、頭から足元までの分割数。</summary>
    private const int BodySamples = 12;

    private readonly LiveNumber[] numbers = new LiveNumber[Capacity];
    private WobbleStats wobble;
    private long located;
    private long lost;
    private long dropped;
    private int most;
    private Drift drift;

    /// <summary>同時に表示する数の上限。</summary>
    public int Limit { get; set; } = DefaultLimit;

    /// <summary>
    /// 敵の上に出る数字の高さの調整。0 なら頭の上、-1 なら足元で、その間を画面上で割合に応じて動かす。
    /// 決まった距離で動かすと、大きな敵に合わせたときに小さな敵では足元より下に出てしまう。
    /// 実際の身長で動かすと、頭が画面の外にある巨大な敵では、かなり下げるまで何も変わらない。
    /// </summary>
    public float EnemyRaise { get; set; }

    /// <summary>動き終わった数字を、消え始めるまで余分に残す長さ。再生速度を掛けた時計で測る。控えめな数字と、継続ダメージの合計には使わない。</summary>
    public double LingerMs { get; set; }

    /// <summary>種類ごとのエフェクト。数字が消えたあとも、残像が消えるまでは一覧から外さない。</summary>
    public KindEffects Effects { get; set; }

    public Span<LiveNumber> Numbers => numbers;

    public bool IsEmpty
    {
        get
        {
            foreach (ref readonly var number in numbers.AsSpan())
            {
                if (number.Active) return false;
            }

            return true;
        }
    }

    /// <summary>画面座標の揺れ、対象が見つかった回数と見つからなかった回数、省いた数、同時に出た最大数。</summary>
    public string Stats => $"{wobble} located={located} lost={lost} dropped={dropped} most={most} {drift}";

    public void Clear()
    {
        foreach (ref var number in numbers.AsSpan()) number.Active = false;
    }

    /// <summary>画像の書体が変わったら、出ている途中の数字の間隔も合わせる。</summary>
    public void Use(NumberFace face)
    {
        foreach (ref var number in numbers.AsSpan()) number.Face = face;
    }

    /// <summary>数字を足す。上限に達していたら、重要でないものから省く。足した数字そのものを省いたら false。</summary>
    public bool Add(in LiveNumber number)
    {
        int free = -1, victim = -1, count = 0;
        for (var i = 0; i < numbers.Length; i++)
        {
            if (!numbers[i].Active)
            {
                if (free < 0) free = i;
                continue;
            }

            count++;
            if (victim < 0 || ShouldDropFirst(numbers[i], numbers[victim])) victim = i;
        }

        if (count < Math.Clamp(Limit, 1, Capacity) && free >= 0)
        {
            Put(free, number);
            most = Math.Max(most, count + 1);
            return true;
        }

        dropped++;
        if (Importance(number.Kind) < Importance(numbers[victim].Kind)) return false;
        Put(victim, number);
        return true;
    }

    /// <summary>
    /// 継続ダメージの合計を出す。同じ敵の合計がもう出ていれば、場所はそのままで、新しい合計に替えて動かし直す。
    /// number の CountFrom は、足す前の合計。0 なら、数え直しの始まり。
    /// </summary>
    public void Renew(LiveNumber number, in KindMotions motions)
    {
        for (var i = 0; i < numbers.Length; i++)
        {
            ref var old = ref numbers[i];
            if (!old.Active || !old.IsTotal || old.InWorld != number.InWorld || old.Target != number.Target) continue;
            if (number.CountFrom == 0)
            {
                old.Active = false;
                break;
            }

            // 0 のダメージでは動かさず、残しておく時間だけを延ばす。
            if (number.Value == old.Value)
            {
                old.KeepUntilMs = number.KeepUntilMs;
                return;
            }

            var age = number.StartMs - old.StartMs;
            if (age < SameTickMs)
            {
                (number.StartMs, number.Continued, number.CountFrom) = (old.StartMs, old.Continued, old.CountFrom);
            }
            else
            {
                number.Continued = true;
                var counting = old.MotionIn(motions) == MotionStyle.Count && age < Motion.CountToMs;
                number.CountFrom = counting ? Motion.Count((float)age, old.Value, old.CountFrom).Value : old.Value;
            }

            if (number.InWorld) (number.Position, number.Visible) = (old.Position, old.Visible);
            (number.Anchor, number.Offset, number.Placed) = (old.Anchor, old.Offset, old.Placed);
            Put(i, number);
            return;
        }

        // 画面に出ていなければ、普通に現れる動きで出す。最初の分は、値の15分の1から数える。
        Add(number);
    }

    /// <summary>残してある合計を、次のフレームから消し始める。</summary>
    public void ReleaseTotals()
    {
        foreach (ref var number in numbers.AsSpan()) number.KeepUntilMs = 0;
    }

    /// <summary>数字を置く。画面の火花が多くなりすぎるときは、新しい数字の火花だけを減らす。</summary>
    private void Put(int slot, in LiveNumber number)
    {
        numbers[slot] = number;
        if (number.Sparks == 0) return;

        var total = 0;
        foreach (ref readonly var other in numbers.AsSpan())
        {
            if (other.Active && number.StartMs - other.StartMs < Motion.SparkLifeMs) total += other.Sparks;
        }

        if (total > Spark.MaxTotal) numbers[slot].Sparks = Math.Min(number.Sparks, Spark.FewCount);
    }

    /// <summary>省く順。他人の攻撃、味方の被ダメージ、継続ダメージとMP回復、残りの順で、同じなら古いものから。</summary>
    private static int Importance(NumberKind kind) => kind switch
    {
        NumberKind.Other => 0,
        NumberKind.Ally => 1,
        NumberKind.DamageOverTime or NumberKind.MpHeal => 2,
        _ => 3,
    };

    private static bool ShouldDropFirst(in LiveNumber a, in LiveNumber b)
    {
        var difference = Importance(a.Kind) - Importance(b.Kind);
        return difference < 0 || (difference == 0 && a.StartMs < b.StartMs);
    }

    /// <summary>時間切れの数字を消し、残りの位置を今のカメラと対象に合わせる。motions は、時間切れを決める種類ごとの動き。realMs は、再生速度を掛けない実時間。毎フレーム1回呼ぶ。</summary>
    public void Update(IScene scene, double nowMs, Vector2 screenTopLeft, Vector2 screenSize, in GlyphSizes sizes, in KindMotions motions = default, double realMs = 0)
    {
        foreach (ref var number in numbers.AsSpan())
        {
            if (!number.Active) continue;

            Hold(ref number, nowMs, realMs, motions);
            var passed = nowMs - number.StartMs;
            if (passed - number.HeldMs >= number.LifeMs(motions) && passed >= number.EchoEndMs(motions, Effects.Of(number.Kind)))
            {
                number.Active = false;
                continue;
            }

            if (!number.InWorld) continue;
            if (scene.TryLocate(number.Target, out var feet))
            {
                number.Feet = feet;
                located++;
            }
            else
            {
                // いなくなった対象の合計は、もう増えない。
                lost++;
                number.KeepUntilMs = 0;
            }

            number.Visible = TryFindAnchor(scene, number, screenTopLeft, screenSize, sizes, out var raw);
            if (!number.Visible) continue;

            var moved = number.Anchor.Follow(raw);
            wobble.Add(number.Anchor, moved);
        }

        // すべての数字の位置がそろってから、新しい数字の置き場所を決める。
        foreach (ref var number in numbers.AsSpan())
        {
            if (!number.Active || !number.InWorld || !number.Visible) continue;
            if (!number.Placed) Place(ref number, screenTopLeft.Y, screenTopLeft.Y + screenSize.Y, sizes);
            number.Position = Origin(number, sizes.Base) + number.Offset;
        }

        drift.Remember(scene, numbers);
    }

    /// <summary>残しておく数字は、動き終わったところで時間を止める。</summary>
    private void Hold(ref LiveNumber number, double nowMs, double realMs, in KindMotions motions)
    {
        var over = nowMs - number.StartMs - Motion.KeepAtMs(number.MotionIn(motions));
        if (over <= number.HeldMs) return;
        var linger = number.IsTotal || NumberStyle.Of(number.Kind).AtBody ? 0 : LingerMs;
        var longest = number.KeepUntilMs > realMs ? over : Math.Max(number.HeldMs, linger);
        number.HeldMs = Math.Min(over, longest);
    }

    /// <summary>位置を決めてから画面に出るまでの間に、カメラがどれだけ動いたかを測る。画面に出る直前に呼ぶ。</summary>
    public void MeasureDrift(IScene scene) => drift.Measure(scene);

    // ------------------------------------------------------------------
    // 対象の画面座標
    // ------------------------------------------------------------------

    /// <summary>頭上か体の位置の画面座標に、高さの調整を加えたもの。対象が画面のどこにも見えていなければ false。</summary>
    private bool TryFindAnchor(IScene scene, in LiveNumber number, Vector2 topLeft, Vector2 size, in GlyphSizes sizes, out Vector2 anchor)
    {
        var basePx = sizes.Base;
        var style = NumberStyle.Of(number.Kind);
        var up = new Vector3(0f, number.Head, 0f);
        var front = scene.Project(number.Feet + (up * (style.AtBody ? 0.5f : 1f)), out anchor, out var inView);
        if (!front || !inView)
        {
            // 大きな敵は、出したい位置が画面の外でも体は見えていることがある。頭から足元まで順に調べる。
            Vector2 highest = default, lowest = default;
            var seen = false;
            for (var i = BodySamples; i >= 0; i--)
            {
                if (!scene.Project(number.Feet + (up * (i / (float)BodySamples)), out var point, out var pointInView) || !pointInView) continue;
                if (!seen) highest = point;
                lowest = point;
                seen = true;
            }

            if (!seen) return false;
            if (style.AtBody) anchor = (highest + lowest) / 2f;
            else if (!front) anchor = highest;
        }

        // 数字だけは、いつも画面の中に収める。
        var half = (WidthPx(number, sizes) / 2f) + (Gap * basePx);
        var low = topLeft + new Vector2(half + NamePx(number, sizes), (style.AtBody ? BodyMargin : HeadMargin) * basePx);
        var high = topLeft + size - new Vector2(half, (style.AtBody ? BodyBottomMargin : HeadBottomMargin) * basePx);
        anchor = Clamp(anchor, low, high);

        // 足元がカメラの後ろにあるときは、画面の下の端を足元とみなす。
        if (!style.OnEnemy || EnemyRaise == 0f) return true;
        var foot = scene.Project(number.Feet, out var feet, out _) ? Clamp(feet, low, high) : new Vector2(anchor.X, high.Y);
        anchor = Clamp(Vector2.Lerp(anchor, foot, -EnemyRaise), low, high);
        return true;
    }

    private static Vector2 Clamp(Vector2 value, Vector2 low, Vector2 high)
        => new(Clamp(value.X, low.X, high.X), Clamp(value.Y, low.Y, high.Y));

    private static float Clamp(float value, float low, float high) => low >= high ? (low + high) / 2f : Math.Clamp(value, low, high);

    /// <summary>重なりを避ける前の、数字の基準の位置。</summary>
    private static Vector2 Origin(in LiveNumber number, float basePx)
        => number.Anchor.Pixel - new Vector2(0f, NumberStyle.Of(number.Kind).AtBody ? 0f : MathF.Round(Lift * basePx));

    // ------------------------------------------------------------------
    // 重なりの回避
    // ------------------------------------------------------------------

    private void Place(ref LiveNumber number, float screenTop, float screenBottom, in GlyphSizes sizes)
    {
        var origin = Origin(number, sizes.Base);
        var place = number.IsTotal ? PlaceTotal(number, origin, sizes)
            : NumberStyle.Of(number.Kind).AtBody ? PlaceAtBody(number, origin, sizes)
            : PlaceAtHead(number, origin, screenTop, screenBottom, sizes);
        number.Offset = ScreenAnchor.Round(place - origin);
        number.Placed = true;
    }

    /// <summary>空いている段まで上に積む。上が詰まっていれば、頭の下も使う。</summary>
    private Vector2 PlaceAtHead(in LiveNumber number, Vector2 origin, float screenTop, float screenBottom, in GlyphSizes sizes)
    {
        var basePx = sizes.Base;
        var up = Stack(number, origin, -1, sizes);
        var upShift = origin.Y - up.Y;
        
        // 大きくした数字は、その分だけ上に余裕がいる。
        var upFits = up.Y >= screenTop + (basePx * MathF.Max(1f, sizes.ScaleOf(number.Kind)));
        if (upFits && upShift <= MaxUp * basePx) return up;

        var down = Stack(number, origin, +1, sizes);
        var downShift = down.Y - origin.Y;
        var downFits = down.Y <= screenBottom - (HeadBottomMargin * basePx);
        if (downFits && downShift <= MaxDown * basePx) return down;

        // どちらも詰まっていれば、画面に収まるほう、両方収まるなら対象に近いほうにする。
        if (upFits != downFits) return upFits ? up : down;
        return upShift <= downShift ? up : down;
    }

    /// <summary>出続ける合計でほかの数字の場所をふさがないよう、頭と、ほかの数字の段との間に置く。</summary>
    private Vector2 PlaceTotal(in LiveNumber number, Vector2 origin, in GlyphSizes sizes)
    {
        var text = NumberStyle.Of(number.Kind).SizeRatio * sizes.Base * sizes.ScaleOf(number.Kind) * sizes.GrowthOf(number.Kind);
        return Stack(number, origin + new Vector2(0f, MathF.Ceiling((TotalGap * sizes.Base) + (TextHeight * text))), +1, sizes);
    }

    /// <summary>体の位置から下に並べる。1列が埋まったら、左、右の列を使う。</summary>
    private Vector2 PlaceAtBody(in LiveNumber number, Vector2 origin, in GlyphSizes sizes)
    {
        var basePx = sizes.Base;
        var column = MathF.Ceiling((WidthPx(number, sizes) + (Gap * basePx)));
        var center = Stack(number, origin, +1, sizes);
        if (center.Y - origin.Y <= MaxColumn * basePx) return center;

        var left = Stack(number, origin - new Vector2(column, 0f), +1, sizes);
        if (left.Y - origin.Y <= MaxColumn * basePx) return left;

        var right = Stack(number, origin + new Vector2(column, 0f), +1, sizes);
        if (right.Y - origin.Y <= MaxColumn * basePx) return right;

        // どの列も埋まっていれば、いちばん体に近いところに出す。
        var best = left.Y < center.Y ? left : center;
        return right.Y < best.Y ? right : best;
    }

    /// <summary>重なる数字がなくなるまで、上(-1)か下(+1)にずらす。</summary>
    private Vector2 Stack(in LiveNumber number, Vector2 from, int direction, in GlyphSizes sizes)
    {
        var basePx = sizes.Base;
        var position = from;
        var width = WidthPx(number, sizes);
        var name = NamePx(number, sizes);
        var row = RowPx(number, sizes);
        var atBody = NumberStyle.Of(number.Kind).AtBody;

        // 1回ごとに必ず1つ以上の数字を越えるので、数字の数だけ繰り返せば終わる。
        for (var step = 0; step < Capacity; step++)
        {
            var next = position.Y;
            foreach (ref readonly var other in numbers.AsSpan())
            {
                if (!other.Active || !other.InWorld || !other.Visible || !other.Placed) continue;

                // 合計は専用の場所に置くので、合計どうしだけを比べる。
                if (other.IsTotal != number.IsTotal) continue;

                // 控えめな数字は後ろに描くので、頭上の数字の置き場所には影響させない。
                if (!atBody && NumberStyle.Of(other.Kind).AtBody) continue;

                var there = Origin(other, basePx) + other.Offset;
                // 技の名前は左へはみ出すので、右にあるほうの名前の分だけ、左右の間隔を広げる。
                var side = there.X - position.X;
                if (MathF.Abs(side) >= ((width + WidthPx(other, sizes)) / 2f) + (Gap * basePx) + (side < 0f ? name : NamePx(other, sizes))) continue;

                // 上下の間隔は、下にある数字が跳ねる分だけ必要になる。
                var otherRow = RowPx(other, sizes);
                if (position.Y <= there.Y - otherRow || position.Y >= there.Y + row) continue;
                next = direction < 0 ? MathF.Min(next, there.Y - otherRow) : MathF.Max(next, there.Y + row);
            }

            if (next == position.Y) break;
            position.Y = next;
        }

        return position;
    }

    private static float WidthPx(in LiveNumber number, in GlyphSizes sizes)
        => number.WidthRatio * NumberStyle.Of(number.Kind).SizeRatio * sizes.Base * sizes.ScaleOf(number.Kind) * sizes.GrowthOf(number.Kind);

    /// <summary>技の名前が、数字の左へはみ出す長さ。名前がなければ 0。</summary>
    private static float NamePx(in LiveNumber number, in GlyphSizes sizes)
        => number.NameReach * NumberStyle.Of(number.Kind).SizeRatio * sizes.Base * sizes.ScaleOf(number.Kind) * sizes.GrowthOf(number.Kind);

    /// <summary>1段の高さ。</summary>
    private static float RowPx(in LiveNumber number, in GlyphSizes sizes)
        => MathF.Ceiling(NumberStyle.Of(number.Kind).RowRatio * sizes.Base * sizes.ScaleOf(number.Kind) * sizes.GrowthOf(number.Kind));

    /// <summary>位置を決めた時点と画面に出る時点の、カメラの動きによるずれ(ピクセル)の記録。</summary>
    private struct Drift
    {
        private Vector3 world;
        private Vector2 before;
        private bool waiting;
        private long frames;
        private double total;
        private float worst;

        public void Remember(IScene scene, ReadOnlySpan<LiveNumber> numbers)
        {
            waiting = false;
            foreach (ref readonly var number in numbers)
            {
                if (!number.Active || !number.InWorld || !number.Visible) continue;
                world = number.Feet;
                waiting = scene.Project(world, out before, out _);
                return;
            }
        }

        public void Measure(IScene scene)
        {
            if (!waiting || !scene.Project(world, out var after, out _)) return;
            waiting = false;
            var moved = Vector2.Distance(before, after);
            frames++;
            total += moved;
            worst = MathF.Max(worst, moved);
        }

        public override readonly string ToString()
            => FormattableString.Invariant($"drift={(frames == 0 ? 0 : total / frames):0.00}px worst={worst:0.0}px over {frames} frames");
    }
}
