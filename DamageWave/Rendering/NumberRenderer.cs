using System;
using System.Diagnostics;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin.Services;
using DamageWave.Names;

namespace DamageWave.Rendering;

/// <summary>用意した文字の画像を並べて、数字を描く。</summary>
internal sealed class NumberRenderer : IDisposable
{
    /// <summary>
    /// 継続ダメージの合計を、最後に足してから残しておく時間(実時間)。継続ダメージは約3秒ごとに届くので、それより長くする。
    /// テスト表示は、再生速度を遅くすると間隔が延びるので、さらに長くする。
    /// </summary>
    private const double KeepTotalMs = 4000;
    private const double KeepTestTotalMs = 6000;

    private readonly IScene scene;
    private readonly GlyphAtlas atlas;

    /// <summary>技の名前の画像。ゲームの文字を読めないところ(検証の道具など)では null。</summary>
    private readonly NameAtlas? names;
    private readonly NumberBoard board = new();
    private readonly DamageTally tally = new();
    private readonly UiCover cover;
    private readonly ScreenSink screenSink = new();
    private Look look;
    private AnimationClock clock;
    private DrawCost cost;
    private uint seed;
    private double realMs;

    private int atlasVersion;
    private int namesVersion;
    private bool disposed;

    /// <summary>letters は、技の名前を描くゲームの文字を読む関数。名前を出すと決まったときに、別スレッドで一度だけ呼ぶ。</summary>
    public NumberRenderer(ITextureProvider textures, IScene scene, IPluginLog log, string fontFolder, in Look look, Func<ILetters>? letters = null)
    {
        this.scene = scene;
        this.look = look;
        atlas = new GlyphAtlas(textures, log, fontFolder, "glyphs");
        names = letters is null ? null : new NameAtlas(textures, log, letters);
        board.Limit = look.Limit;
        board.EnemyRaise = look.EnemyRaise;
        board.LingerMs = LingerMs;
        board.Effects = look.Effects;
        cover = new UiCover(textures, scene, log);
        RequestAtlas();
        if (look.Names) names?.Start();
    }

    /// <summary>画像の準備に失敗した理由。成功または準備中なら null。</summary>
    public string? Failure => atlas.Failure;

    public bool Ready => atlas.Current is not null;

    public GlyphSheet? Sheet => atlas.Current?.Sheet;

    /// <summary>今の画像。差し替わるたびに Version が変わる。</summary>
    public (GlyphSheet Sheet, IDalamudTextureWrap Texture, int Version)? CurrentAtlas
        => atlas.Current is { } current ? (current.Sheet, current.Texture, atlasVersion) : null;

    /// <summary>今の、技の名前の画像。まだ1つも名前が出ていなければ null。</summary>
    public (NameSheet Sheet, IDalamudTextureWrap Texture, int Version)? CurrentNames
        => names?.Current is { } current ? (current.Sheet, current.Texture, namesVersion) : null;

    /// <summary>今の画像の文字の大きさ。</summary>
    public GlyphSizes Sizes => Sheet?.Sizes ?? look.Sizes;

    /// <summary>今選ばれている、種類ごとの動き。</summary>
    public KindMotions Motions => look.Motions;

    /// <summary>再生速度を掛けた時刻。数字を出した時刻と経過時間は、すべてこれで測る。</summary>
    public double AnimationMs => clock.Ms;

    /// <summary>動き終わった数字を余分に残す長さ。再生速度を変えても、選ばれた秒数だけ残るようにする。</summary>
    public double LingerMs => look.Linger * 1000.0 * look.Speed;

    /// <summary>位置、表示数、描画にかかった時間の計測結果。</summary>
    public string Stats => $"{board.Stats} {cover.Stats} {cost}";

    /// <summary>見た目の設定を変える。出ている途中の数字にも、次のフレームから効く。</summary>
    public void Apply(in Look value)
    {
        if (look.Totals && !value.Totals)
        {
            tally.Clear();
            board.ReleaseTotals();
        }

        look = value;
        board.Limit = value.Limit;
        board.EnemyRaise = value.EnemyRaise;
        board.LingerMs = LingerMs;
        board.Effects = value.Effects;
        RequestAtlas();
        if (value.Names) names?.Start();
    }

    /// <summary>今の設定の画像を頼む。文字の画像は作り直しに少しかかるので、できるまでは今の画像で描き続ける。</summary>
    private void RequestAtlas() => atlas.Request(new GlyphOrder(look.Sizes, look.Palette, look.Motions, look.Face, KindSwitches.Echoes(look.Motions, look.Effects)));

    /// <summary>毎フレーム、数字を足す前に呼ぶ。</summary>
    public void BeginFrame(double nowMs)
    {
        realMs = nowMs;
        clock.Advance(nowMs, look.Speed);
        if (names?.Swap() == true) namesVersion++;
        if (!atlas.Swap()) return;
        atlasVersion++;
        board.Use(atlas.Current!.Sheet.Face);
    }

    /// <summary>画面上の決まった位置に出す。name は技の名前。</summary>
    public void Spawn(NumberKind kind, uint value, int bangs, Vector2 position, string? name = null)
    {
        if (!AsTotal(kind))
        {
            Add(Named(LiveNumber.Create(kind, value, look.Marks ? bangs : 0, look.Commas, position, clock.Ms), name));
            return;
        }

        var (before, total) = tally.Add(default, value, realMs, KeepTestTotalMs);
        Add(Total(LiveNumber.Create(kind, total, 0, look.Commas, position, clock.Ms), before, realMs + KeepTestTotalMs));
    }

    /// <summary>ゲーム内の対象に追従させる。name は技の名前。</summary>
    public void Spawn(NumberKind kind, uint value, int bangs, Target target, Vector3 feet, float head, string? name = null)
    {
        if (!AsTotal(kind))
        {
            Add(Named(LiveNumber.Create(kind, value, look.Marks ? bangs : 0, look.Commas, target, feet, head, clock.Ms), name));
            return;
        }

        var (before, total) = tally.Add(target, value, realMs, KeepTotalMs);
        Add(Total(LiveNumber.Create(kind, total, 0, look.Commas, target, feet, head, clock.Ms), before, realMs + KeepTotalMs));
    }

    /// <summary>名前を出せるなら、数字に名前を付ける。名前が付くのは、自分が受けたダメージだけ。</summary>
    private LiveNumber Named(in LiveNumber number, string? name)
    {
        if (name is null || names is null || !look.Names || number.Kind != NumberKind.Taken) return number;
        var width = names.Want(name, LiveNumber.NamePx(number.Kind, Sizes));
        return width > 0f ? number with { Name = name, NameWidth = width } : number;
    }

    private void Add(LiveNumber number)
    {
        number.Face = Sheet?.Face ?? look.Face;
        number.Seed = seed++;
        number.Sparks = SparksOf(number.Kind);
        if (number.IsTotal) board.Renew(number, Sheet?.Motions ?? look.Motions);
        else board.Add(number);
    }

    /// <summary>継続ダメージを、敵ごとの合計に足して出すか。</summary>
    private bool AsTotal(NumberKind kind) => look.Totals && kind == NumberKind.DamageOverTime;

    /// <summary>合計を出す数字の設定。合計にはクリティカルなどの区別がないので、「!」は付けない。</summary>
    private static LiveNumber Total(in LiveNumber number, uint before, double keepUntilMs)
        => number with { IsTotal = true, CountFrom = before, KeepUntilMs = keepUntilMs };

    private int SparksOf(NumberKind kind) => look.Motions.Of(kind) == MotionStyle.Slam ? look.Effects.Of(kind).Sparks : 0;

    public void Clear()
    {
        board.Clear();
        tally.Clear();
    }

    /// <summary>
    /// 設定画面の中に、見本の数字を1つ描く。ageMs は出してからの時間、sampleSeed は火花のばらつきを決める番号。
    /// center は数字の高さの真ん中。波打つ数字は、跳ねる分だけ下に置く。
    /// from は、合計を足していく見本での、足す前の合計。keep なら、動き終わっても消さない。
    /// </summary>
    public void DrawSample(ImDrawListPtr drawList, NumberKind kind, uint value, int bangs, Vector2 center, float ageMs, uint sampleSeed, uint from = 0, bool keep = false)
    {
        if (atlas.Current is not { } current) return;

        var px = current.Sheet.Sizes.PxOf(kind);
        var rise = current.Sheet.Motions.Of(kind) == MotionStyle.Wave ? NumberStyle.Of(kind).Peak * look.Bounce / 2f : 0f;
        var number = LiveNumber.Create(kind, value, look.Marks ? bangs : 0, look.Commas, center + new Vector2(0f, (LiveNumber.Middle + rise) * px), 0);
        number.Face = current.Sheet.Face;
        number.Sparks = SparksOf(kind);
        number.Seed = sampleSeed;
        (number.CountFrom, number.Continued) = (from, from > 0);
        var over = ageMs - Motion.KeepAtMs(number.MotionOn(current.Sheet));
        if (over > 0f) number.HeldMs = keep ? over : Math.Min(over, LingerMs);
        screenSink.Begin(drawList, current.Texture.Handle);
        LayNumber(screenSink, current.Sheet, number, ageMs);
    }

    /// <summary>描き終わったゲームの画面の上に、数字を重ねる。</summary>
    public void Draw(ImDrawListPtr drawList, double nowMs, Vector2 screenTopLeft, Vector2 screenSize)
    {
        if (atlas.Current is not { } current) return;

        var busy = !board.IsEmpty;
        var started = Stopwatch.GetTimestamp();
        screenSink.Begin(drawList, current.Texture.Handle, names?.Current is { } words ? words.Texture.Handle : default);
        Lay(screenSink, current.Sheet, screenTopLeft, screenSize);

        var screen = new ScreenRect(screenTopLeft, screenTopLeft + screenSize);
        cover.Draw(drawList, board.Numbers, screen, look, current.Sheet, nowMs);
        if (busy) cost.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    }

    /// <summary>同じ数字を、ほかの描き先に渡す。画面の上への重ね描きはしない。</summary>
    public void DrawTo(IGlyphSink sink, double nowMs, Vector2 screenTopLeft, Vector2 screenSize)
    {
        cover.Rest();
        if (atlas.Current is not { } current) return;

        realMs = nowMs;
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
        board.Update(scene, clock.Ms, screenTopLeft, screenSize, sheet.Sizes, sheet.Motions, realMs);

        // 自分に関わる数字が手前に来るよう、控えめな数字を先に描く。叩きつける数字は、いちばん手前にする。
        for (var depth = 0; depth <= 2; depth++) LayGroup(sink, sheet, depth);
        if (names?.Current is { } words) LayNames(sink, sheet, words.Sheet);
    }

    private void LayNames(IGlyphSink sink, GlyphSheet sheet, NameSheet words)
    {
        foreach (ref readonly var number in board.Numbers)
        {
            if (!number.Active || !number.Visible || number.Name is null) continue;
            var age = (float)(clock.Ms - number.StartMs - number.HeldMs);
            if (number.TryPlaceName(words, sheet.Sizes, age, out var index, out var sprite, out var place)) sink.AddName(index, sprite, place);
        }
    }

    private static int DepthOf(NumberKind kind, GlyphSheet sheet)
    {
        if (NumberStyle.Of(kind).AtBody) return 0;
        return sheet.Motions.Of(kind) == MotionStyle.Slam ? 2 : 1;
    }

    private void LayGroup(IGlyphSink sink, GlyphSheet sheet, int depth)
    {
        foreach (ref readonly var number in board.Numbers)
        {
            if (!number.Active || !number.Visible || DepthOf(number.Kind, sheet) != depth) continue;

            LayNumber(sink, sheet, number, (float)(clock.Ms - number.StartMs));
        }
    }

    /// <summary>passed は出してからの時間。動きには、止めていた分を引いた時間を使う。</summary>
    private void LayNumber(IGlyphSink sink, GlyphSheet sheet, in LiveNumber number, float passed)
    {
        var age = (float)(passed - number.HeldMs);
        switch (number.MotionOn(sheet))
        {
            case MotionStyle.Slam:
                LaySlam(sink, sheet, number, age, passed);
                return;
            case MotionStyle.Count:
                LayEcho(sink, sheet, number, passed, default);
                LayCount(sink, sheet, number, age);
                return;
            case MotionStyle.Pop:
                LayEcho(sink, sheet, number, passed, default);

                // 重なった桁の境目が見えるよう、本体は左から順に、右の文字ほど手前に描く。
                if (look.Glow) LayPop(sink, sheet, number, age, glow: true);
                LayPop(sink, sheet, number, age, glow: false);
                return;
        }

        // 隣の文字の光が数字の上にかからないよう、先に光をすべて描く。
        LayEcho(sink, sheet, number, passed, default);
        var landing = look.Landing.Of(number.Kind);
        if (look.Glow) LayGlyphs(sink, sheet, number, age, look.Bounce, GlyphLayer.Glow);
        if (look.Glow && landing) LayGlyphs(sink, sheet, number, age, look.Bounce, GlyphLayer.LandingGlow);
        LayGlyphs(sink, sheet, number, age, look.Bounce, GlyphLayer.Body);
        if (landing) LayGlyphs(sink, sheet, number, age, look.Bounce, GlyphLayer.LandingFlash);
    }

    private static void LayGlyphs(IGlyphSink sink, GlyphSheet sheet, in LiveNumber number, float age, float bounce, GlyphLayer layer)
    {
        for (var i = 0; i < number.Length; i++)
        {
            if (!number.TryPlace(sheet, i, layer, age, out var sprite, out var topLeft, out var alpha, bounce)) continue;
            sink.Add(number.SpriteIndex(i, layer), sprite, new Placement(topLeft, Vector2.One, alpha));
        }
    }

    private static void LayPop(IGlyphSink sink, GlyphSheet sheet, in LiveNumber number, float age, bool glow)
    {
        // 文字は1つずつ違う時刻に出て消えるので、描かないものがあっても続ける。
        for (var i = 0; i < number.Length; i++)
        {
            if (number.TryPlacePop(sheet, i, glow, age, out var layer, out var sprite, out var place)) sink.Add(number.SpriteIndex(i, layer), sprite, place);
        }
    }

    /// <summary>カウントアップの数字。奥から、いつもの光、揃ったときの強い光、本体、文字の輝きの順に描く。</summary>
    private void LayCount(IGlyphSink sink, GlyphSheet sheet, in LiveNumber number, float age)
    {
        var pose = Motion.Count(age, number.Value, number.CountFrom);
        if (pose.Alpha <= 0f) return;

        var shown = number.Counting(pose);
        var settle = pose.Light > 0f && look.Settle.Of(number.Kind);
        if (look.Glow) LayCountGlyphs(sink, sheet, shown, pose, GlyphLayer.Glow);
        if (look.Glow && settle) LayCountGlyphs(sink, sheet, shown, pose, GlyphLayer.SettleGlow);
        LayCountGlyphs(sink, sheet, shown, pose, GlyphLayer.Body);
        if (settle) LayCountGlyphs(sink, sheet, shown, pose, GlyphLayer.SettleFlash);
    }

    private static void LayCountGlyphs(IGlyphSink sink, GlyphSheet sheet, in LiveNumber shown, in CountPose pose, GlyphLayer layer)
    {
        for (var i = 0; i < shown.Length; i++)
        {
            if (shown.TryPlaceCount(sheet, i, layer, pose, out var sprite, out var place)) sink.Add(shown.SpriteIndex(i, layer), sprite, place);
        }
    }

    /// <summary>叩きつける数字。奥から、横の光の線、残像、強い光、いつもの光、本体、走る光、文字の輝き、火花の順に描く。</summary>
    private void LaySlam(IGlyphSink sink, GlyphSheet sheet, in LiveNumber number, float age, float passed)
    {
        var pose = Motion.Slam(age);
        var settled = age >= Motion.SlamSettleMs;
        var effects = look.Effects.Of(number.Kind);
        if (look.Glow && number.TryPlaceStreak(sheet, pose, out var streak, out var line))
            sink.Add(GlyphSheet.StreakIndex(number.Kind), streak, line);

        LaySparks(sink, sheet, number, passed, effects, behind: true);
        LayEcho(sink, sheet, number, passed, pose);

        if (look.Glow)
        {
            LaySlamGlyphs(sink, sheet, number, pose, GlyphLayer.SlamStrong);
            LaySlamGlyphs(sink, sheet, number, pose, settled ? GlyphLayer.Glow : GlyphLayer.SlamGlow);
        }

        LaySlamGlyphs(sink, sheet, number, pose, settled ? GlyphLayer.Body : GlyphLayer.SlamBody);
        if (effects.Shine > 0f)
        {
            if (look.Glow) LayShine(sink, sheet, number, passed, pose, effects, GlyphLayer.ShineGlow);
            LayShine(sink, sheet, number, passed, pose, effects, GlyphLayer.LandingFlash);
        }

        LaySlamGlyphs(sink, sheet, number, pose, GlyphLayer.SlamFlash);
        LaySparks(sink, sheet, number, passed, effects, behind: false);
    }

    /// <summary>残像。動きによっては1文字ずつ違う時刻に出て消えるので、描かないものがあっても続ける。</summary>
    private void LayEcho(IGlyphSink sink, GlyphSheet sheet, in LiveNumber number, float passed, in SlamPose pose)
    {
        var effects = look.Effects.Of(number.Kind);
        if (effects.Echo <= 0f) return;
        for (var i = 0; i < number.Length; i++)
        {
            if (number.TryPlaceEcho(sheet, i, passed, pose, effects, out var sprite, out var place)) sink.Add(number.SpriteIndex(i, GlyphLayer.SlamEcho), sprite, place);
        }
    }

    private void LaySparks(IGlyphSink sink, GlyphSheet sheet, in LiveNumber number, float age, in SlamEffects effects, bool behind)
    {
        // 火花は1本ずつ違う時刻に消えるので、描かないものがあっても続ける。
        for (var i = 0; i < number.Sparks; i++)
        {
            if (number.TryPlaceSpark(sheet, i, age, look.Glow, behind, effects, out var index, out var sprite, out var place)) sink.Add(index, sprite, place);
        }
    }

    private static void LayShine(IGlyphSink sink, GlyphSheet sheet, in LiveNumber number, float age, in SlamPose pose, in SlamEffects effects, GlyphLayer layer)
    {
        for (var i = 0; i < number.Length; i++)
        {
            if (!number.TryPlaceShine(sheet, i, layer, age, pose, effects, out var sprite, out var place)) continue;
            sink.Add(number.SpriteIndex(i, layer), sprite, place);
        }
    }

    private static void LaySlamGlyphs(IGlyphSink sink, GlyphSheet sheet, in LiveNumber number, in SlamPose pose, GlyphLayer layer)
    {
        for (var i = 0; i < number.Length; i++)
        {
            if (!number.TryPlaceSlam(sheet, i, layer, pose, out var sprite, out var place)) continue;
            sink.Add(number.SpriteIndex(i, layer), sprite, place);
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        atlas.Dispose();
        names?.Dispose();
        cover.Dispose();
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
