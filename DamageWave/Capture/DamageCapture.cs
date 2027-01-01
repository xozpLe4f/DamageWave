using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using Dalamud.Game.Gui.FlyText;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using DamageWave.Rendering;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.STD;

namespace DamageWave.Capture;

/// <summary>置き換える数字1つ。Feet と Head は、対象の足元の位置と、そこから頭までの高さ。ActionId は、名前を出す技の番号で、出さないなら 0。</summary>
internal readonly record struct PendingNumber(NumberKind Kind, uint Value, int Bangs, Target Target, Vector3 Feet, float Head, uint ActionId);

/// <summary>
/// ゲームが数字の表示を依頼するところに割り込み、置き換えるものだけ標準の表示を止める。
/// 外側の関数で「誰が誰に」を覚え、その中で呼ばれる内側の関数で、1件ずつ止めるかどうかを決める。
/// 継続ダメージと継続回復は、外側の関数では出した側が受けた側自身になるので、さらに外側の関数で持ち主を覚える。
/// </summary>
internal sealed unsafe class DamageCapture : IDisposable
{
    /// <summary>描画がこの時間止まっていたら、数字を取りこぼさないよう標準の表示に任せる。</summary>
    private const double DrawStallMs = 500;

    private const int QueueCapacity = 64;

    /// <summary>「対象なし」を表す番号。</summary>
    private const uint NoEntity = 0xE0000000;

    /// <summary>1体の敵から読む、継続ダメージの効果の数の上限。</summary>
    private const int MaxDots = 48;

    private readonly IPluginLog log;
    private readonly IFlyTextGui flyText;
    private readonly Stopwatch clock;
    private readonly CaptureLog records;
    private readonly Settings settings;
    private readonly HashSet<uint> dotStatuses;
    private readonly DotEstimate estimate = new();
    private readonly Hook<StatusManager.Delegates.ProcessHotDot> tickHook;
    private readonly Hook<BattleLog.Delegates.AddToScreenLogWithScreenLogKind> requestHook;
    private readonly Hook<ScreenLog.Delegates.AddScreenLogEntry> entryHook;
    private readonly ErrorBreaker breaker = new();
    private readonly PendingNumber[] queue = new PendingNumber[QueueCapacity];
    private readonly object gate = new();
    private Tick tick;
    private Request current;
    private int queued;
    private double lastDrawMs = double.NegativeInfinity;
    private volatile bool replacing;
    private volatile bool disposed;

    /// <summary>継続ダメージか継続回復を処理している間だけ有効な、持ち主の番号。</summary>
    private struct Tick
    {
        public bool Active;
        public uint OwnerId;
        public uint StatusId;
        public TickOwner Owner;
    }

    /// <summary>外側の関数を処理している間だけ有効な、出した側と受けた側。</summary>
    private struct Request
    {
        public bool Active;
        public BattleChara* Source;
        public BattleChara* Target;
        public int Entries;
        public bool Handled;

        /// <summary>MP回復は、HPの数字と同じ依頼で届いても、別の1件として扱う。</summary>
        public bool HandledMp;
    }

    public DamageCapture(IGameInteropProvider interop, IFlyTextGui flyText, IPluginLog log, Stopwatch clock, CaptureLog records, Settings settings, HashSet<uint> dotStatuses)
    {
        this.flyText = flyText;
        this.log = log;
        this.clock = clock;
        this.records = records;
        this.settings = settings;
        this.dotStatuses = dotStatuses;

        var tickAddress = StatusManager.Addresses.ProcessHotDot.Value;
        var requestAddress = BattleLog.Addresses.AddToScreenLogWithScreenLogKind.Value;
        var entryAddress = ScreenLog.Addresses.AddScreenLogEntry.Value;
        if (tickAddress == 0 || requestAddress == 0 || entryAddress == 0)
            throw new InvalidOperationException("The game functions for damage numbers were not found. The game may have been updated.");

        try
        {
            tickHook = interop.HookFromAddress<StatusManager.Delegates.ProcessHotDot>(tickAddress, OnTick);
            requestHook = interop.HookFromAddress<BattleLog.Delegates.AddToScreenLogWithScreenLogKind>(requestAddress, OnRequest);
            entryHook = interop.HookFromAddress<ScreenLog.Delegates.AddScreenLogEntry>(entryAddress, OnEntry);
            tickHook.Enable();
            requestHook.Enable();
            entryHook.Enable();
        }
        catch
        {
            entryHook?.Dispose();
            requestHook?.Dispose();
            tickHook?.Dispose();
            throw;
        }

        flyText.FlyTextCreated += OnFlyTextCreated;
    }

    /// <summary>置き換えるかどうか。false の間は記録だけを取り、標準の表示には触れない。</summary>
    public bool Replacing
    {
        get => replacing && !breaker.Tripped;
        set => replacing = value;
    }

    /// <summary>エラーが続いて標準の表示に戻した状態。</summary>
    public bool Tripped => breaker.Tripped;

    /// <summary>描画の側から毎フレーム呼ぶ。溜まった数字を渡し、描画が動いていることを記録する。</summary>
    public int Drain(Span<PendingNumber> destination, double nowMs, bool canDraw)
    {
        lock (gate)
        {
            lastDrawMs = canDraw ? nowMs : double.NegativeInfinity;
            var count = Math.Min(queued, destination.Length);
            queue.AsSpan(0, count).CopyTo(destination);
            queue.AsSpan(count, queued - count).CopyTo(queue);
            queued -= count;
            return count;
        }
    }

    public void ReportError(Exception ex, string where)
    {
        log.Error(ex, "{Where} failed", where);
        if (breaker.Report(clock.Elapsed.TotalMilliseconds))
            log.Error("Errors kept happening; the standard damage numbers are back until the plugin is reloaded");
    }

    private void OnTick(StatusManager* manager, BattleChara* target, uint statusId, int tickMode, uint value, uint sourceEntityId, int damageType)
    {
        var outer = tick;
        tick = new Tick { Active = true, OwnerId = sourceEntityId, StatusId = statusId };
        try
        {
            tickHook.OriginalDisposeSafe(manager, target, statusId, tickMode, value, sourceEntityId, damageType);
        }
        finally
        {
            tick = outer;
        }
    }

    private void OnRequest(BattleChara* target, BattleChara* source, int kind, byte option, byte actionKind, uint actionId, int value1, int value2, int value3)
    {
        var outer = current;
        current = new Request { Active = true, Source = source, Target = target };
        try
        {
            requestHook.OriginalDisposeSafe(target, source, kind, option, actionKind, actionId, value1, value2, value3);
        }
        finally
        {
            current = outer;
        }
    }

    private void OnEntry(StdDeque<ScreenLogEntry>* deque, ScreenLogEntry* entry)
    {
        var suppress = false;
        try
        {
            // 判定の途中で何か起きたら、suppress は false のままなので標準の表示が出る。
            suppress = !disposed && !breaker.Tripped && entry != null && TryReplace(entry);
        }
        catch (Exception ex)
        {
            ReportError(ex, "Reading a damage number");
        }

        if (!suppress)
            entryHook.OriginalDisposeSafe(deque, entry);
    }

    private bool TryReplace(ScreenLogEntry* entry)
    {
        var order = current.Active ? current.Entries++ : 0;
        var me = Control.Instance()->LocalPlayer;
        var target = current.Active ? current.Target : null;
        var hit = new Hit(
            entry->ScreenLogKind,
            entry->Value1,
            tick.Active,
            tick.Active ? TickSource(me, target, entry->TargetRelation) : HitSource(me, entry->SourceRelation),
            TargetOf(me, target, entry->TargetRelation));

        var parts = SplitTick(me, target, ref hit);
        var decision = DisplayRule.Apply(DamageJudge.Decide(hit), settings);
        var replaced = Replacing && target != null && decision.Verdict switch
        {
            Verdict.Show => TryQueue(target, decision, (uint)hit.Value, DamageJudge.IsNamed(hit, decision, entry->ActionKind) ? entry->ActionId : 0),
            Verdict.Hide => IsDrawing(),
            _ => false,
        };

        // まとめて届いた継続ダメージのうち、自分の分を除いた残り。
        if (replaced && parts.Others > 0)
        {
            var rest = DisplayRule.Apply(new Decision(Verdict.Show, NumberKind.Other), settings);
            if (rest.Verdict == Verdict.Show) Enqueue(target, rest, parts.Others, 0);
        }

        records.Add(new CaptureRecord
        {
            TimeMs = clock.Elapsed.TotalMilliseconds,
            Kind = entry->ScreenLogKind,
            Option = entry->Option,
            SourceRelation = (byte)entry->SourceRelation,
            TargetRelation = (byte)entry->TargetRelation,
            ActionKind = entry->ActionKind,
            ActionId = entry->ActionId,
            Value1 = entry->Value1,
            Value2 = entry->Value2,
            Value3 = entry->Value3,
            Hit = hit,
            Owner = tick.Owner,
            StatusId = tick.StatusId,
            OwnerType = (byte)(tick.OwnerId >> 24),
            Decision = decision,
            TargetHeight = target != null ? target->Height : 0f,
            TargetNameplate = target != null ? target->NameplateOffset.Y : 0f,
            Order = order,
            Replaced = replaced,
            Dots = parts.Dots,
            OwnDots = parts.Own,
        });
        return replaced;
    }

    /// <summary>
    /// 敵への継続ダメージは、全員分がまとめて1件で届き、付いてくる番号はその中の誰か1人でしかない。
    /// そこで、敵に付いている効果を見て自分の分を推定し、hit を自分の分に書き換える。自分の分がなければ、ほかの人のものとする。
    /// 効果から分からないとき(効果が見えない、地面に置いたもの)は、番号を信じて何も変えない。
    /// </summary>
    private (int Dots, int Own, uint Others) SplitTick(BattleChara* me, BattleChara* target, ref Hit hit)
    {
        if (!hit.IsTick || hit.Target != TargetRole.Enemy || hit.Value < 0 || !DamageJudge.IsTickDamage(hit.Kind) || me == null || target == null) return default;

        Span<Dot> dots = stackalloc Dot[MaxDots];
        var (count, own, named) = ReadDots(me, target, dots);

        // 地面に置いた継続ダメージは、効果の番号付きで、1人分ずつ届く。
        if (count == 0 || (tick.StatusId != 0 && !named)) return (count, own, 0);

        var value = (uint)hit.Value;
        var share = estimate.Share(dots[..count], value, me->Level);
        if (own == 0)
        {
            hit = hit with { Source = SourceRole.Other };
            return (count, own, 0);
        }

        hit = hit with { Source = SourceRole.Me, Value = (int)share };
        return (count, own, value - share);
    }

    /// <summary>敵に付いている継続ダメージの効果を読む。Named は、今届いた分に付いている効果の番号が、その中にあるか。</summary>
    private (int Count, int Own, bool Named) ReadDots(BattleChara* me, BattleChara* target, Span<Dot> found)
    {
        var (count, own, named) = (0, 0, false);
        foreach (ref readonly var status in target->StatusManager.Status)
        {
            if (status.StatusId == 0 || count == found.Length || !dotStatuses.Contains(status.StatusId)) continue;
            named |= status.StatusId == tick.StatusId;
            var source = status.SourceObject.ObjectId;
            var mine = IsMine(me, source);
            if (mine) own++;
            found[count++] = new Dot(mine ? 0 : source, status.StatusId, mine);
        }

        return (count, own, named);
    }

    private static bool IsMine(BattleChara* me, uint source)
    {
        if (source is 0 or NoEntity) return false;
        if (source == me->EntityId) return true;
        var owner = GameObjectManager.Instance()->Objects.GetObjectByEntityId(source);
        return owner != null && RoleOf(me, owner, false) == SourceRole.MyPet;
    }

    private static TargetRole TargetOf(BattleChara* me, BattleChara* target, ScreenLogRelationKind relation)
    {
        if (me == null || target == null) return TargetRole.Unknown;
        if (target == me) return TargetRole.Me;
        return relation switch
        {
            ScreenLogRelationKind.PartyMember or ScreenLogRelationKind.Other => TargetRole.Friend,
            ScreenLogRelationKind.Enemy => TargetRole.Enemy,
            _ => TargetRole.Unknown,
        };
    }

    private SourceRole HitSource(BattleChara* me, ScreenLogRelationKind relation)
    {
        if (!current.Active || current.Source == null || me == null) return SourceRole.Unknown;
        return RoleOf(me, (GameObject*)current.Source, relation == ScreenLogRelationKind.Enemy);
    }

    private SourceRole TickSource(BattleChara* me, BattleChara* target, ScreenLogRelationKind targetRelation)
    {
        tick.Owner = TickOwner.NoId;
        if (me == null || tick.OwnerId is 0 or NoEntity) return SourceRole.Unknown;

        tick.Owner = TickOwner.Found;
        if (tick.OwnerId == me->EntityId) return SourceRole.Me;

        // 持ち主がもう近くにいなければ、誰のものか分からない。
        var owner = GameObjectManager.Instance()->Objects.GetObjectByEntityId(tick.OwnerId);
        if (owner == null)
        {
            tick.Owner = TickOwner.Missing;
            return SourceRole.Unknown;
        }

        // 敵が自分自身を持ち主として受けた分は、味方の攻撃ではない。
        var enemyItself = targetRelation == ScreenLogRelationKind.Enemy && owner == (GameObject*)target;
        return RoleOf(me, owner, enemyItself);
    }

    private static SourceRole RoleOf(BattleChara* me, GameObject* source, bool isEnemy)
    {
        if (source == (GameObject*)me) return SourceRole.Me;

        // コンテンツサポーターなどのNPCとバディも持ち主は自分になるが、ペットや設置物ではない。
        var owned = source->OwnerId == me->EntityId
            && source->ObjectKind == ObjectKind.BattleNpc
            && source->BattleNpcSubKind is not (BattleNpcSubKind.NpcPartyMember or BattleNpcSubKind.Buddy);
        if (owned) return SourceRole.MyPet;
        return isEnemy ? SourceRole.Enemy : SourceRole.Other;
    }

    private bool IsDrawing()
    {
        lock (gate) return clock.Elapsed.TotalMilliseconds - lastDrawMs <= DrawStallMs;
    }

    /// <summary>描画できる状態なら数字を渡す。渡せなければ false を返し、標準の表示に任せる。</summary>
    private bool TryQueue(BattleChara* target, in Decision decision, uint value, uint actionId)
    {
        // 1回の依頼で複数届いたときは、2件目からは止めるだけにして、二重に出さない。
        var isMp = decision.Number == NumberKind.MpHeal;
        if (isMp ? current.HandledMp : current.Handled) return true;
        if (!IsDrawing() || !Enqueue(target, decision, value, actionId)) return false;
        if (isMp) current.HandledMp = true;
        else current.Handled = true;
        return true;
    }

    private bool Enqueue(BattleChara* target, in Decision decision, uint value, uint actionId)
    {
        // Height は見た目の高さと合わないので、名前が出る高さを頭の位置とみなす。
        var head = target->NameplateOffset.Y;
        if (!float.IsFinite(head) || head is <= 0f or > 60f) head = 2f;

        lock (gate)
        {
            if (queued >= queue.Length) return false;
            queue[queued++] = new PendingNumber(
                decision.Number, value, decision.Bangs, new Target(target->EntityId, target->ObjectIndex), target->Position, head, actionId);
        }

        return true;
    }

    /// <summary>標準の飛び出す数字が実際に作られたことを、記録だけする。</summary>
    private void OnFlyTextCreated(ref FlyTextKind kind, ref int val1, ref int val2, ref SeString text1, ref SeString text2, ref uint color, ref uint icon, ref uint damageTypeIcon, ref float yOffset, ref bool handled)
    {
        if (!DamageJudge.IsNumber((int)kind)) return;
        records.Add(new CaptureRecord { TimeMs = clock.Elapsed.TotalMilliseconds, IsFlyText = true, Kind = (int)kind, Value1 = val1, Value2 = val2 });
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        replacing = false;
        flyText.FlyTextCreated -= OnFlyTextCreated;
        entryHook.Dispose();
        requestHook.Dispose();
        tickHook.Dispose();
    }
}
