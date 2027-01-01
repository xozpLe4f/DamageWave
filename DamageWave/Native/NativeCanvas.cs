using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin.Services;
using Dalamud.Utility;
using DamageWave.Rendering;
using FFXIVClientStructs.FFXIV.Client.Graphics.Kernel;

namespace DamageWave.Native;

/// <summary>
/// 数字を、ゲームのUIの部品として描く。攻撃のエフェクトより手前、ホットバーや窓より下になる。
/// 部品の取り付けと取り外しは Dalamud の公式機能に任せる。
/// エラーが起きたら自分から退き、画面に重ねて描く方式に戻す。
/// </summary>
internal sealed class NativeCanvas : IGlyphSink, IDisposable
{
    /// <summary>この時間だけ描けていなければ、標準の表示に任せる。</summary>
    private const double StallMs = 500;

    /// <summary>数字の入れ物1つに入れる部品の数。</summary>
    private const int ChunkSize = 256;

    /// <summary>上限いっぱいの数字が、いちばん長い桁で出ても足りる数。</summary>
    private const int MaxChunks = ((NumberBoard.Capacity * LiveNumber.MaxLength * GlyphSheet.LayerCount) + ChunkSize - 1) / ChunkSize;

    /// <summary>ゲームや他のプラグインの部品と重ならない番号の始まり。技の名前の番号は、数字の番号の続きにする。</summary>
    private const uint FirstNodeId = 260_000_000;
    private const uint FirstNameId = FirstNodeId + (MaxChunks * (ChunkSize + 1));

    /// <summary>数字はこれらより下に出す。</summary>
    private static readonly string[] HudNames = ["_ActionBar", "_PartyList", "_ParameterWidget", "ChatLog", "_EnemyList", "_TargetInfo", "_TargetInfoMainTarget"];

    private readonly INativeOverlayProvider overlay;
    private readonly IFramework framework;
    private readonly ITextureProvider textures;
    private readonly IPluginLog log;
    private readonly NumberRenderer renderer;
    private readonly CrashMark mark;
    private readonly Func<double> now;
    private readonly List<GlyphChunk> chunks = [];
    private GlyphBank? bank;
    private int bankVersion;

    /// <summary>技の名前の入れ物と画像。名前が初めて出るときに作る。</summary>
    private GlyphChunk? nameChunk;
    private GlyphBank? nameBank;
    private int nameVersion;
    private int usedNames;
    private bool namesFailed;
    private int layer;
    private int used;
    private int ticks;
    private double lastDrawnMs = double.NegativeInfinity;
    private Vector2 screenTopLeft;
    private Vector2 screenSize;
    private bool wanted;
    private bool disposed;

    public NativeCanvas(
        INativeOverlayProvider overlay, IFramework framework, ITextureProvider textures, IPluginLog log, NumberRenderer renderer, CrashMark mark, Func<double> now)
    {
        this.overlay = overlay;
        this.framework = framework;
        this.textures = textures;
        this.log = log;
        this.renderer = renderer;
        this.mark = mark;
        this.now = now;
        framework.Update += OnFrame;
    }

    /// <summary>途中でエラーが起きて退いた理由。</summary>
    public string? Failure { get; private set; }

    /// <summary>この方式で描くか。false なら、画面に重ねて描く方式で描く。</summary>
    public bool Active => wanted && Failure is null && !disposed;

    /// <summary>今、実際に描けているか。</summary>
    public bool Ready => Active && now() - lastDrawnMs <= StallMs;

    public string Stats => $"native={(Failure is not null ? "failed" : Ready ? "on" : wanted ? "waiting" : "off")} layer={layer} chunks={chunks.Count} used={used} names={(namesFailed ? "failed" : nameChunk is null ? "none" : usedNames.ToString())}";

    /// <summary>この方式を使うかどうかを選ぶ。選び直せば、エラーで退いたあとでももう一度試す。</summary>
    public void Select(bool on)
    {
        if (wanted == on) return;
        wanted = on;
        Failure = null;
        namesFailed = false;
    }

    /// <summary>ゲームの画面の位置と大きさを伝える。毎フレーム呼ぶ。</summary>
    public void SetScreen(Vector2 topLeft, Vector2 size)
    {
        screenTopLeft = topLeft;
        screenSize = size;
    }

    void IGlyphSink.Add(int spriteIndex, in Sprite sprite, in Placement place)
    {
        // 足りない分は次のフレームまでに増やすので、今は数えるだけにする。
        var index = used++;
        if (index >= chunks.Count * ChunkSize) return;
        chunks[index / ChunkSize].Set(index % ChunkSize, spriteIndex, sprite, place with { TopLeft = place.TopLeft - screenTopLeft });
    }

    void IGlyphSink.AddName(int index, in Sprite sprite, in Placement place)
    {
        if (nameChunk is null || namesFailed || usedNames >= nameChunk.Size) return;
        nameChunk.Set(usedNames++, index, sprite, place with { TopLeft = place.TopLeft - screenTopLeft });
    }

    /// <summary>部品を増やす、外すのは、ゲームがUIを処理していないこのタイミングだけで行う。</summary>
    private void OnFrame(IFramework _)
    {
        try
        {
            if (!Active)
            {
                // 始める途中で失敗すると、画像だけが残っていることがある。
                if (chunks.Count > 0 || bank is not null) Stop();
            }
            else if (chunks.Count == 0)
            {
                // ログイン前はHUDがない。毎フレーム探す必要はないので間を空ける。
                if (ticks++ % 30 == 0) TryStart();
            }
            else if (used * 2 > chunks.Count * ChunkSize && chunks.Count < MaxChunks)
            {
                // 叩きつけは出た瞬間がいちばん大事なので、足りなくなる前に増やしておく。
                AddChunk();
            }
            else if (nameChunk is null && !namesFailed && renderer.CurrentNames is not null)
            {
                AddNameChunk();
            }
        }
        catch (Exception ex)
        {
            Fail(ex, "changing the game UI");
        }
    }

    private void TryStart()
    {
        if (renderer.Sheet is null || screenSize.X <= 0f || FindLayer() is not { } found) return;

        layer = found;
        mark.Set();
        SwapBank();
        AddChunk();
        log.Information("Drawing through the game UI on layer {Layer}", layer);
    }

    /// <summary>ホットバーなどのうち、いちばん下にあるものの、さらに1つ下。まだ何もなければ null。</summary>
    private static int? FindLayer()
    {
        int? lowest = null;
        foreach (var name in HudNames)
        {
            if (GameUi.LayerOf(name) is { } found) lowest = Math.Min(lowest ?? found, found);
        }

        return lowest is { } hud ? Math.Max(0, hud - 1) : null;
    }

    private void AddChunk()
    {
        var chunk = new GlyphChunk(bank!, FirstNodeId + ((uint)chunks.Count * (ChunkSize + 1)), ChunkSize, OnChunkUpdate);
        chunks.Add(chunk);
        overlay.AddNode(chunk, layer);
    }

    /// <summary>技の名前の入れ物を作る。失敗したら、名前だけをあきらめて、数字は描き続ける。</summary>
    private void AddNameChunk()
    {
        try
        {
            SwapNameBank();
            nameChunk = new GlyphChunk(nameBank!, FirstNameId, NumberBoard.Capacity, OnChunkUpdate);
            overlay.AddNode(nameChunk, layer);
        }
        catch (Exception ex)
        {
            FailNames(ex);
        }
    }

    private void FailNames(Exception ex)
    {
        namesFailed = true;
        log.Error(ex, "Could not draw action names through the game UI; only the numbers are shown");
    }

    /// <summary>今の文字の画像を、ゲームのUIが使える形にして差し替える。</summary>
    private void SwapBank()
    {
        var (sheet, texture, version) = renderer.CurrentAtlas ?? throw new InvalidOperationException("The glyphs are not ready");
        var old = bank;
        bank = Convert(sheet, texture);
        bankVersion = version;
        foreach (var chunk in chunks) chunk.Use(bank);
        old?.Free();
    }

    private void SwapNameBank()
    {
        var (sheet, texture, version) = renderer.CurrentNames ?? throw new InvalidOperationException("The action names are not ready");
        var old = nameBank;
        nameBank = Convert(sheet, texture);
        nameVersion = version;
        nameChunk?.Use(nameBank);
        old?.Free();
    }

    private unsafe GlyphBank Convert(ISheet sheet, IDalamudTextureWrap texture)
    {
        var kernel = (Texture*)textures.ConvertToKernelTexture(texture, true);
        if (kernel == null) throw new InvalidOperationException("The texture could not be converted");
        return new GlyphBank(sheet, kernel);
    }

    /// <summary>ゲームがこの画面を更新するたびに、入れ物ごとに呼ばれる。先頭の入れ物のときに、まとめて描く。</summary>
    private void OnChunkUpdate(GlyphChunk chunk)
    {
        if (chunks.Count == 0 || chunk != chunks[0]) return;
        try
        {
            Draw();
        }
        catch (Exception ex)
        {
            Fail(ex, "drawing through the game UI");
        }
    }

    private void Draw()
    {
        (used, usedNames) = (0, 0);
        if (Active)
        {
            if (renderer.CurrentAtlas is { } current && current.Version != bankVersion) SwapBank();
            foreach (var chunk in chunks) chunk.Align();
            PrepareNames();
            renderer.DrawTo(this, now(), screenTopLeft, screenSize);
            lastDrawnMs = now();
        }

        for (var i = 0; i < chunks.Count; i++) chunks[i].HideFrom(used - (i * ChunkSize));
        nameChunk?.HideFrom(usedNames);
    }

    /// <summary>名前の画像が新しくなっていれば、差し替える。</summary>
    private void PrepareNames()
    {
        if (nameChunk is null || namesFailed) return;
        try
        {
            if (renderer.CurrentNames is { } current && current.Version != nameVersion) SwapNameBank();
            nameChunk.Align();
        }
        catch (Exception ex)
        {
            FailNames(ex);
        }
    }

    private void Fail(Exception ex, string what)
    {
        if (Failure is not null) return;
        Failure = ex.Message;
        log.Error(ex, "Failed while {What}; going back to drawing over the screen", what);
    }

    /// <summary>先にゲームの画面から外し、そのあとで部品と画像を片付ける。</summary>
    private void Stop()
    {
        // ゲームの終了中は、本体以外のスレッドから呼ばれることがある。そこで部品に触ると危険なので、
        // Dalamud がゲームの画面を閉じるときに外すのに任せる。
        if (!ThreadSafety.IsMainThread)
        {
            log.Information("Leaving the game UI to be closed by the game");
            return;
        }

        var leaked = false;
        List<GlyphChunk> all = nameChunk is null ? chunks : [.. chunks, nameChunk];
        foreach (var chunk in all)
        {
            try
            {
                overlay.RemoveNode(chunk, layer);
            }
            catch (Exception ex)
            {
                log.Error(ex, "Could not take a part out of the game UI");
            }

            // 外しきれなかった部品を消すと、ゲームが消えたものを描こうとして落ちる。残すほうが安全。
            if (chunk.Linked) leaked = true;
            else chunk.Free();
        }

        chunks.Clear();
        nameChunk = null;
        (used, usedNames) = (0, 0);
        lastDrawnMs = double.NegativeInfinity;
        if (leaked)
        {
            log.Error("Some parts were left in the game UI");
        }
        else
        {
            bank?.Free();
            nameBank?.Free();
        }

        (bank, nameBank) = (null, null);
        mark.Clear();
        log.Information("Stopped drawing through the game UI");
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        framework.Update -= OnFrame;
        try
        {
            // 部品をゲームに残したままプラグインが消えると落ちるので、外し終わるまで待つ。
            var stopping = framework.RunOnFrameworkThread(() =>
            {
                if (chunks.Count > 0 || bank is not null) Stop();
            });
            if (!stopping.Wait(TimeSpan.FromSeconds(5))) log.Error("Could not leave the game UI in time");
        }
        catch (Exception ex)
        {
            log.Error(ex, "Could not leave the game UI at unload");
        }

        // ここまで来たゲームの終了は正常なもの。印が残ると、次に始めたとき落ちたと間違える。
        if (framework.IsFrameworkUnloading) mark.Clear();
    }
}
