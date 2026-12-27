using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace DamageWave.Capture;

/// <summary>継続ダメージと継続回復の持ち主を、どこまで捉えられたか。</summary>
internal enum TickOwner : byte
{
    NotTick,

    /// <summary>ゲームが持ち主の番号を渡さなかった。</summary>
    NoId,

    /// <summary>番号はあるが、その相手が近くにいない。</summary>
    Missing,
    Found,
}

/// <summary>判定の確認用の1件。キャラクターの名前や番号は残さない。</summary>
internal struct CaptureRecord
{
    public double TimeMs;

    /// <summary>true なら、標準の飛び出す数字が実際に作られた記録。false なら、その前段の表示の依頼。</summary>
    public bool IsFlyText;

    public int Kind;
    public byte Option;
    public byte SourceRelation;
    public byte TargetRelation;
    public byte ActionKind;
    public uint ActionId;
    public int Value1;
    public int Value2;
    public int Value3;
    public Hit Hit;
    public TickOwner Owner;

    /// <summary>継続ダメージと継続回復の、元になった効果の番号。</summary>
    public uint StatusId;

    /// <summary>持ち主の番号の先頭だけ。プレイヤーか敵かなどの種類は分かるが、誰かは分からない。</summary>
    public byte OwnerType;
    public Decision Decision;
    public float TargetHeight;
    public float TargetNameplate;

    /// <summary>1回の依頼の中で何件目か。</summary>
    public int Order;

    public bool Replaced;

    /// <summary>敵に付いていた継続ダメージの効果の数と、そのうち自分の分の数。誰が付けたかは残さない。</summary>
    public int Dots;
    public int OwnDots;
}

/// <summary>直近の記録を決まった大きさの配列に持つ。戦闘中にメモリもファイルも使わない。</summary>
internal sealed class CaptureLog
{
    private const int Capacity = 2048;
    private const int UnownedCapacity = 256;

    private readonly CaptureRecord[] records = new CaptureRecord[Capacity];

    /// <summary>持ち主が分からなかったもの。ほかの記録に押し出されないよう、別に残す。</summary>
    private readonly CaptureRecord[] unowned = new CaptureRecord[UnownedCapacity];
    private readonly object gate = new();
    private int total;
    private int unownedTotal;

    public int Count
    {
        get
        {
            lock (gate) return Math.Min(total, Capacity);
        }
    }

    public void Add(in CaptureRecord record)
    {
        lock (gate)
        {
            records[total % Capacity] = record;
            total++;
            if (record.Owner is not (TickOwner.NoId or TickOwner.Missing)) return;
            unowned[unownedTotal % UnownedCapacity] = record;
            unownedTotal++;
        }
    }

    /// <summary>古い順に、タブ区切りで書き出す。</summary>
    public int Save(string path, string header) => Write(path, header, records, ref total);

    /// <summary>持ち主が分からなかったものだけを書き出す。</summary>
    public int SaveUnowned(string path, string header) => Write(path, header, unowned, ref unownedTotal);

    private int Write(string path, string header, CaptureRecord[] ring, ref int written)
    {
        CaptureRecord[] copy;
        lock (gate)
        {
            var count = Math.Min(written, ring.Length);
            copy = new CaptureRecord[count];
            for (var i = 0; i < count; i++)
                copy[i] = ring[(written - count + i) % ring.Length];
        }

        var text = new StringBuilder();
        text.Append("# ").AppendLine(header);
        text.AppendLine("ms\tfrom\tkind\toption\tsrcRel\ttgtRel\tactKind\tactId\tv1\tv2\tv3\ttick\tsource\ttarget\tverdict\tnumber\tbangs\theight\tnameplate\torder\treplaced\towner\tstatus\townerType\tdots\tmyDots\tshare");
        foreach (var r in copy)
        {
            text.Append(CultureInfo.InvariantCulture, $"{r.TimeMs:0}\t{(r.IsFlyText ? "flytext" : "entry")}\t{r.Kind}\t{r.Option}\t{r.SourceRelation}\t{r.TargetRelation}\t")
                .Append(CultureInfo.InvariantCulture, $"{r.ActionKind}\t{r.ActionId}\t{r.Value1}\t{r.Value2}\t{r.Value3}\t");
            if (r.IsFlyText)
            {
                text.AppendLine("-\t-\t-\t-\t-\t-\t-\t-\t-\t-\t-\t-\t-\t-\t-\t-");
                continue;
            }

            var number = r.Decision.Verdict == Verdict.Show ? r.Decision.Number.ToString() : "-";
            text.Append(CultureInfo.InvariantCulture, $"{(r.Hit.IsTick ? 1 : 0)}\t{r.Hit.Source}\t{r.Hit.Target}\t{r.Decision.Verdict}\t{number}\t{r.Decision.Bangs}\t")
                .Append(CultureInfo.InvariantCulture, $"{r.TargetHeight:0.00}\t{r.TargetNameplate:0.00}\t{r.Order}\t{(r.Replaced ? 1 : 0)}\t{r.Owner}\t{r.StatusId}\t{r.OwnerType:X2}\t{r.Dots}\t{r.OwnDots}\t{r.Hit.Value}")
                .AppendLine();
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text.ToString(), new UTF8Encoding(false));
        return copy.Length;
    }
}
