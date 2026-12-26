using System;
using System.Diagnostics;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin.Services;

namespace DamageWave.Rendering;

/// <summary>用意した文字の画像を並べて、数字を描く。</summary>
internal sealed class NumberRenderer : IDisposable
{
    private readonly ITextureProvider textures;
    private readonly IPluginLog log;
    private readonly IScene scene;
    private readonly string fontPath;
    private readonly CancellationTokenSource cancel = new();
    private readonly NumberBoard board = new();
    private readonly UiCover cover;
    private readonly ScreenSink screenSink = new();
    private readonly object gate = new();
    private Look look;
    private AnimationClock clock;
    private DrawCost cost;

    /// <summary>今使っている画像。描画の側だけが触る。</summary>
    private Atlas? atlas;

    /// <summary>できあがって、差し替えを待っている画像。</summary>
    private Atlas? next;
    private int atlasVersion;
    private bool building;
    private bool disposed;

    private sealed record Atlas(GlyphSheet Sheet, IDalamudTextureWrap Texture);

    public NumberRenderer(ITextureProvider textures, IScene scene, IPluginLog log, string fontPath, in Look look)
    {
        this.textures = textures;
        this.scene = scene;
        this.log = log;
        this.fontPath = fontPath;
        this.look = look;
        board.Limit = look.Limit;
        board.EnemyRaise = look.EnemyRaise;
        cover = new UiCover(textures, scene, log);
        RequestAtlas();
    }

    /// <summary>画像の準備に失敗した理由。成功または準備中なら null。</summary>
    public string? Failure { get; private set; }

    public bool Ready => atlas is not null;

    public GlyphSheet? Sheet => atlas?.Sheet;

    /// <summary>今の画像。差し替わるたびに Version が変わる。</summary>
    public (GlyphSheet Sheet, IDalamudTextureWrap Texture, int Version)? CurrentAtlas
        => atlas is { } current ? (current.Sheet, current.Texture, atlasVersion) : null;

    /// <summary>今の画像の、通常ダメージの文字の大きさ。</summary>
    public float BasePx => atlas?.Sheet.BasePx ?? look.BasePx;

    /// <summary>再生速度を掛けた時刻。数字を出した時刻と経過時間は、すべてこれで測る。</summary>
    public double AnimationMs => clock.Ms;

    /// <summary>位置、表示数、描画にかかった時間の計測結果。</summary>
    public string Stats => $"{board.Stats} {cover.Stats} {cost}";

    /// <summary>見た目の設定を変える。出ている途中の数字にも、次のフレームから効く。</summary>
    public void Apply(in Look value)
    {
        var repaint = value.BasePx != look.BasePx || value.Palette != look.Palette;
        lock (gate) look = value;
        board.Limit = value.Limit;
        board.EnemyRaise = value.EnemyRaise;

        // 文字の画像は作り直しに少しかかるので、できるまでは今の画像で描き続ける。
        if (repaint) RequestAtlas();
    }

    /// <summary>今の設定で画像を作り始める。作っている途中なら、終わったときに続けて作り直す。</summary>
    private void RequestAtlas()
    {
        lock (gate)
        {
            if (building || disposed) return;
            building = true;
        }

        _ = BuildAtlasAsync(cancel.Token);
    }

    /// <summary>毎フレーム、数字を足す前に呼ぶ。</summary>
    public void BeginFrame(double nowMs)
    {
        clock.Advance(nowMs, look.Speed);

        Atlas? ready;
        lock (gate)
        {
            ready = next;
            next = null;
        }

        if (ready is null) return;
        atlas?.Texture.Dispose();
        atlas = ready;
        atlasVersion++;
    }

    /// <summary>画面上の決まった位置に出す。</summary>
    public void Spawn(NumberKind kind, uint value, int bangs, Vector2 position)
        => board.Add(LiveNumber.Create(kind, value, look.Marks ? bangs : 0, position, clock.Ms));

    /// <summary>ゲーム内の対象に追従させる。</summary>
    public void Spawn(NumberKind kind, uint value, int bangs, Target target, Vector3 feet, float head)
        => board.Add(LiveNumber.Create(kind, value, look.Marks ? bangs : 0, target, feet, head, clock.Ms));

    public void Clear() => board.Clear();

    /// <summary>描き終わったゲームの画面の上に、数字を重ねる。</summary>
    public void Draw(ImDrawListPtr drawList, double nowMs, Vector2 screenTopLeft, Vector2 screenSize)
    {
        if (atlas is not { } current) return;

        var busy = !board.IsEmpty;
        var started = Stopwatch.GetTimestamp();
        screenSink.Begin(drawList, current.Texture.Handle);
        Lay(screenSink, current.Sheet, screenTopLeft, screenSize);

        var screen = new ScreenRect(screenTopLeft, screenTopLeft + screenSize);
        cover.Draw(drawList, board.Numbers, screen, look, current.Sheet.BasePx, nowMs);
        if (busy) cost.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    }

    /// <summary>同じ数字を、ほかの描き先に渡す。画面の上への重ね描きはしない。</summary>
    public void DrawTo(IGlyphSink sink, double nowMs, Vector2 screenTopLeft, Vector2 screenSize)
    {
        cover.Rest();
        if (atlas is not { } current) return;

        clock.Advance(nowMs, look.Speed);
        var busy = !board.IsEmpty;
        var started = Stopwatch.GetTimestamp();
        Lay(sink, current.Sheet, screenTopLeft, screenSize);
        if (busy) cost.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    }

    public void MeasureDrift() => board.MeasureDrift(scene);

    /// <summary>数字の位置を決め、文字を奥から順に渡す。</summary>
    private void Lay(IGlyphSink sink, GlyphSheet sheet, Vector2 screenTopLeft, Vector2 screenSize)
    {
        board.Update(scene, clock.Ms, screenTopLeft, screenSize, sheet.BasePx);

        // 自分に関わる数字が手前に来るよう、控えめな数字を先に描く。
        LayGroup(sink, sheet, atBody: true);
        LayGroup(sink, sheet, atBody: false);
    }

    private void LayGroup(IGlyphSink sink, GlyphSheet sheet, bool atBody)
    {
        foreach (ref readonly var number in board.Numbers)
        {
            if (!number.Active || !number.Visible || NumberStyle.Of(number.Kind).AtBody != atBody) continue;

            // 隣の文字の光が数字の上にかからないよう、先に光をすべて描く。
            var age = (float)(clock.Ms - number.StartMs);
            if (look.Glow) LayGlyphs(sink, sheet, number, age, look.Bounce, glow: true);
            LayGlyphs(sink, sheet, number, age, look.Bounce, glow: false);
        }
    }

    private static void LayGlyphs(IGlyphSink sink, GlyphSheet sheet, in LiveNumber number, float age, float bounce, bool glow)
    {
        for (var i = 0; i < number.Length; i++)
        {
            if (!number.TryPlace(sheet, i, glow, age, out var sprite, out var topLeft, out var alpha, bounce)) continue;
            sink.Add(number.SpriteIndex(i, glow), sprite, topLeft, (byte)((Math.Clamp(alpha, 0f, 1f) * 255f) + 0.5f));
        }
    }

    /// <summary>描き終わった画面の上に重ねる描き先。</summary>
    private sealed class ScreenSink : IGlyphSink
    {
        private ImDrawListPtr drawList;
        private ImTextureID texture;

        public void Begin(ImDrawListPtr list, ImTextureID handle)
        {
            drawList = list;
            texture = handle;
        }

        public void Add(int spriteIndex, in Sprite sprite, Vector2 topLeft, byte alpha)
            => drawList.AddImage(texture, topLeft, topLeft + sprite.Size, sprite.UvMin, sprite.UvMax, ((uint)alpha << 24) | 0x00FFFFFFu);
    }

    private async Task BuildAtlasAsync(CancellationToken token)
    {
        try
        {
            while (true)
            {
                float basePx;
                Palette palette;
                lock (gate) (basePx, palette) = (look.BasePx, look.Palette);

                var sheet = await Task.Run(() => GlyphRasterizer.Build(fontPath, basePx, palette), token).ConfigureAwait(false);
                var texture = await textures.CreateFromRawAsync(
                    RawImageSpecification.Rgba32(sheet.Width, sheet.Height), sheet.Pixels, "DamageWave glyphs", token).ConfigureAwait(false);

                lock (gate)
                {
                    if (disposed)
                    {
                        texture.Dispose();
                        return;
                    }

                    next?.Texture.Dispose();
                    next = new Atlas(sheet, texture);
                    Failure = null;

                    // 作っている間に設定がまた変わっていたら、最新の設定で作り直す。
                    if (basePx == look.BasePx && palette == look.Palette)
                    {
                        building = false;
                        break;
                    }
                }
            }

            log.Information("Glyphs ready");
        }
        catch (OperationCanceledException)
        {
            // 準備中にプラグインが無効にされた。
        }
        catch (Exception ex)
        {
            lock (gate) building = false;
            Failure = ex.Message;
            log.Error(ex, "Could not prepare the glyphs");
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            cancel.Cancel();
            next?.Texture.Dispose();
            next = null;
            atlas?.Texture.Dispose();
            atlas = null;
        }

        cover.Dispose();
        cancel.Dispose();
    }

    /// <summary>数字が出ているフレームで、このプラグインの描画にかかった時間。</summary>
    private struct DrawCost
    {
        private long frames;
        private double total;
        private double worst;

        public void Add(double ms)
        {
            frames++;
            total += ms;
            worst = Math.Max(worst, ms);
        }

        public override readonly string ToString()
            => FormattableString.Invariant($"draw={(frames == 0 ? 0 : total / frames):0.000}ms worst={worst:0.00}ms over {frames} frames");
    }
}
