using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using DamageWave.Rendering;
using DrawMethodKind = DamageWave.DrawMethod;

namespace DamageWave.Ui;

/// <summary>設定画面の中身。変えた内容はすぐ表示に効き、操作を終えたときに保存する。</summary>
internal sealed class SettingsView
{
    /// <summary>拡大率が1のときの、画面の大きさ。</summary>
    public const float Width = 940f;
    public const float Height = 690f;

    private const float Head = 56f;
    private const float Side = 184f;
    private const float Main = Width - Side;
    private const float StageHeight = 204f;
    private const float TabHeight = 66f;
    private const float Left = Side + 24f;
    private const float Right = Width - 24f;
    private const float Inner = Right - Left;

    /// <summary>並べる小さな数字の、文字の大きさ。</summary>
    private const float SamplePx = 20f;

    /// <summary>見本の数字を出し直す間隔。</summary>
    private const double LoopMs = 1900;

    private enum Page
    {
        Attack,
        Kinds,
        Look,
        Method,
    }

    private static readonly (Page Page, string Label)[] Pages =
    [
        (Page.Attack, "自分の攻撃"), (Page.Kinds, "表示する数字"), (Page.Look, "共通の見た目"), (Page.Method, "描画方式"),
    ];

    private static readonly (NumberKind Kind, string Label, string? Note)[] Kinds =
    [
        (NumberKind.Normal, "自分の攻撃", "通常"),
        (NumberKind.Critical, "自分の攻撃", "クリティカル、ダイレクトヒット"),
        (NumberKind.DamageOverTime, "自分の継続ダメージ", null),
        (NumberKind.Heal, "回復", "自分が受けた分と、かけた分"),
        (NumberKind.MpHeal, "MP回復", "自分が受けた分と、かけた分"),
        (NumberKind.Taken, "自分が受けたダメージ", null),
        (NumberKind.Other, "他人の攻撃", null),
        (NumberKind.Ally, "味方が受けたダメージ", null),
    ];

    /// <summary>種類を選ぶボタンの幅。Settings.AttackKinds と同じ並びで、名前の長さに合わせる。</summary>
    private static readonly float[] TabWidths = [118f, 142f, 152f, 188f, 156f];

    private static readonly DisplayMode[] AllModes = [DisplayMode.Replace, DisplayMode.Standard, DisplayMode.Hidden];
    private static readonly DisplayMode[] WithoutReplace = [DisplayMode.Standard, DisplayMode.Hidden];
    private static readonly string[] AllModeNames = [.. AllModes.Select(NameOf)];
    private static readonly string[] WithoutReplaceNames = [.. WithoutReplace.Select(NameOf)];

    private static readonly MotionStyle[] MotionStyles = [MotionStyle.Wave, MotionStyle.Count, MotionStyle.Slam, MotionStyle.Pop];
    private static readonly string[] MotionNames = ["波打つ", "カウントアップ", "叩きつける", "桁ごとに弾む"];
    private static readonly NumberFace[] Faces = Enum.GetValues<NumberFace>();
    private static readonly string[] FaceNames = ["角ばった文字", "丸文字", "ドット", "石碑", "魔導書", "角ばった文字(細め)", "シンプル"];
    private static readonly SparkStyle[] SparkStyles = [SparkStyle.Burst, SparkStyle.Trail, SparkStyle.Needle, SparkStyle.Ember];
    private static readonly string[] SparkNames = ["閃光と粒", "光の尾", "鋭い閃光", "光の粒"];

    private readonly Settings settings;
    private readonly NumberRenderer renderer;
    private readonly SampleGlyphs samples;
    private readonly TestDisplay test;
    private readonly Panel ui;
    private readonly Func<(string Text, bool IsProblem)> status;
    private readonly Func<(string Text, bool IsProblem)> methodStatus;
    private readonly Action apply;
    private readonly Func<bool> save;

    private Page page = Page.Attack;
    private NumberKind kind = NumberKind.CriticalDirect;

    /// <summary>見本の数字を出した時刻と、火花のばらつきを決める番号。</summary>
    private double shownMs = double.NegativeInfinity;
    private uint seed;

    /// <summary>スライダーを動かしている途中の大きさ。文字の画像を何度も作り直さないよう、離したときに決める。</summary>
    private float? sizeDraft;
    private float? scaleDraft;
    private string copied = string.Empty;
    private bool confirmReset;

    /// <summary>変えたあと、まだ保存していない。操作している間は待ち、手を離したときに一度だけ保存する。</summary>
    private bool unsaved;
    private bool saveFailed;

    public SettingsView(
        Settings settings, NumberRenderer renderer, SampleGlyphs samples, TestDisplay test, IUiFonts fonts,
        Func<(string Text, bool IsProblem)> status, Func<(string Text, bool IsProblem)> methodStatus, Action apply, Func<bool> save)
    {
        this.settings = settings;
        this.renderer = renderer;
        this.samples = samples;
        this.test = test;
        this.status = status;
        this.methodStatus = methodStatus;
        this.apply = apply;
        this.save = save;
        ui = new Panel(fonts);
    }

    /// <summary>「×」が押されたか。</summary>
    public bool CloseRequested { get; private set; }

    public void OnClose()
    {
        test.Stop();
        if (unsaved) Save();
        sizeDraft = null;
        scaleDraft = null;
        confirmReset = false;
        copied = string.Empty;
    }

    /// <summary>今の ImGui の窓に描く。</summary>
    public void Draw(Vector2 topLeft, float scale)
    {
        CloseRequested = false;
        samples.Prepare(SamplePx * scale, settings.Palette, settings.Face);
        ui.Begin(topLeft, scale);
        ui.Accent = Theme.Pick;

        DrawHead();
        DrawSide();
        ui.Fill(0f, Head - 1f, Width, 1f, Theme.Line);
        ui.Fill(Side - 1f, Head, 1f, Height - Head, Theme.Line);
        switch (page)
        {
            case Page.Attack: DrawAttack(); break;
            case Page.Kinds: DrawKinds(); break;
            case Page.Look: DrawLook(); break;
            default: DrawMethod(); break;
        }

        ui.Frame(0f, 0f, Width, Height, Theme.Line, Theme.WindowCorner, 1f);
        if (unsaved && !ImGui.IsAnyItemActive()) Save();
    }

    // ------------------------------------------------------------------
    // 枠
    // ------------------------------------------------------------------

    private void DrawHead()
    {
        const string label = "数字を置き換える";
        ui.Fill(0f, 0f, Width, Head, Theme.Side, Theme.WindowCorner, ImDrawFlags.RoundCornersTop);
        ui.Text(24f, Head / 2f, "DamageWave", Theme.Text, UiFont.Brand);

        var close = Width - 48f;
        var toggle = close - 16f - 48f - ui.Measure(label, UiFont.Body);
        DragWindow(toggle - 12f);
        if (ui.Switch("enabled", label, toggle, Head / 2f, settings.Enabled, labelFirst: true))
        {
            settings.Enabled = !settings.Enabled;
            Commit();
        }

        if (ui.Press("close", close, 11f, 34f, 34f, out var hovered)) CloseRequested = true;
        if (hovered) ui.Fill(close, 11f, 34f, 34f, Theme.Hover, Theme.Corner);
        var cross = hovered ? Theme.Text : Theme.Sub;
        ui.Stroke(close + 12f, 23f, close + 22f, 33f, cross, 2f);
        ui.Stroke(close + 22f, 23f, close + 12f, 33f, cross, 2f);

        // 伝えるべき問題があるときだけ、上の空いているところに出す。
        var (text, isProblem) = status();
        if (!isProblem && saveFailed) (text, isProblem) = ("設定を保存できませんでした。今の設定は、ゲームを終えると失われます。", true);
        if (isProblem) ui.Paragraph(Left, 19f, toggle - 24f - Left, text, Theme.Warn, 18f);
    }

    /// <summary>上の帯をつかんで、窓を動かす。題名の帯がない窓なので、自分で動かす。</summary>
    private void DragWindow(float width)
    {
        ui.Press("drag", 0f, 0f, width, Head, out _);
        if (!ImGui.IsItemActive() || !ImGui.IsMouseDragging(ImGuiMouseButton.Left, 0f)) return;

        var place = ImGui.GetWindowPos() + ImGui.GetIO().MouseDelta;
        var viewport = ImGui.GetMainViewport();
        var keep = new Vector2(Side, Head) * ui.Scale;
        if ((ImGui.GetIO().ConfigFlags & ImGuiConfigFlags.ViewportsEnable) == 0)
            place = Vector2.Max(new Vector2(viewport.Pos.X, viewport.Pos.Y), Vector2.Min(place, viewport.Pos + viewport.Size - keep));
        ImGui.SetWindowPos(place);
    }

    private void DrawSide()
    {
        ui.Fill(0f, Head, Side, Height - Head, Theme.Side, Theme.WindowCorner, ImDrawFlags.RoundCornersBottomLeft);
        for (var i = 0; i < Pages.Length; i++)
        {
            var (target, label) = Pages[i];
            var top = 64f + (i * 46f);
            var here = target == page;
            var pressed = ui.Press($"page.{i}", 12f, top, 160f, 42f, out var hovered);
            if (here) ui.Fill(0f, top, Side, 42f, Theme.Raise);
            ui.Text(24f, top + 21f, label, here || hovered ? Theme.Text : Theme.Sub);
            if (!pressed || here) continue;
            page = target;
            confirmReset = false;
            copied = string.Empty;
            shownMs = double.NegativeInfinity;
        }

        ui.Text(24f, 522f, "ゲーム画面で試す", Theme.Sub, UiFont.Small);
        if (ui.Button("try.one", test.Mode == TestMode.Single ? "止める" : "選んだ種類を出す", 12f, 540f, 160f))
        {
            test.Kind = kind;
            test.Toggle(TestMode.Single);
        }

        if (ui.Button("try.all", test.Mode == TestMode.All ? "止める" : "全種類を出す", 12f, 584f, 160f)) test.Toggle(TestMode.All);

        var (text, isProblem) = status();
        if (isProblem) return;
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++) ui.Text(24f, 666f - ((lines.Length - 1 - i) * 18f), lines[i], Theme.Sub, UiFont.Small);
    }

    /// <summary>数字が動く場所。後ろのゲーム画面が透けるので、実際の背景での見え方が分かる。</summary>
    private void DrawStage()
    {
        ui.Fill(Side, Head, Main, StageHeight, Theme.Shade, alpha: Theme.StageShade);
        var now = renderer.AnimationMs;
        if (now - shownMs < 0 || now - shownMs >= LoopMs + renderer.LingerMs)
        {
            shownMs = now;
            seed++;
        }

        var (value, bangs) = SampleNumbers.Of(kind, settings.Motions);
        var (from, keep) = (0u, false);
        if (kind == NumberKind.DamageOverTime && settings.DamageOverTimeTotals)
        {
            // 5回足したところで消し、初めからやり直す。
            var step = seed % 5;
            (from, keep) = (value * step, step < 4);
            value *= step + 1;
        }

        ui.List.PushClipRect(ui.At(Side, Head), ui.At(Width, Head + StageHeight), true);
        renderer.DrawSample(ui.List, kind, value, bangs, ui.At(Side + (Main / 2f), Head + (StageHeight / 2f)), (float)(now - shownMs), seed, from, keep);
        ui.List.PopClipRect();
    }

    private void DrawSurface(float top) => ui.Fill(Side, top, Main, Height - top, Theme.Surface, Theme.WindowCorner, ImDrawFlags.RoundCornersBottomRight);

    // ------------------------------------------------------------------
    // 自分の攻撃
    // ------------------------------------------------------------------

    private void DrawAttack()
    {
        const float top = Head + StageHeight + TabHeight;
        DrawStage();
        DrawTabs(Head + StageHeight);
        DrawSurface(top);

        const float size = Left + 526f;
        var motion = settings.Motions.Of(kind);
        if (ui.Choose("motion", MotionNames, Left, top + 8f, 342f, Array.IndexOf(MotionStyles, motion), 2, 24f, UiFont.Small) is { } picked)
        {
            settings.SetMotion(kind, MotionStyles[picked]);
            Commit(replay: true);
        }

        DrawColor(Left + 366f, top + 26f);
        var scale = scaleDraft ?? settings.ScaleOf(kind);
        if (ui.Slider("scale", "大きさ", size, top + 26f, Right - size, ref scale, Settings.MinScale, Settings.MaxScale, 1f, $"{scale:0} %", out var released)) scaleDraft = scale;
        if (released && scaleDraft is { } chosen)
        {
            settings.SetScale(kind, (int)chosen);
            scaleDraft = null;
            Commit();
        }

        ui.Fill(Left, top + 72f, Inner, 1f, Theme.Line);
        switch (motion)
        {
            case MotionStyle.Slam: DrawSlamEffects(top + 100f); break;
            case MotionStyle.Count: DrawSettle(top + 100f); break;
            case MotionStyle.Pop: DrawPop(top + 100f); break;
            default: DrawLanding(top + 100f); break;
        }

        if (kind == NumberKind.DamageOverTime) DrawTotals(top + 222f);
        DrawFoot(Height - 58f);
    }

    /// <summary>それぞれの種類の数字そのものを、選ぶボタンにする。</summary>
    private void DrawTabs(float top)
    {
        var left = Side;
        ui.Fill(Side, top, Main, TabHeight, Theme.Shade, alpha: Theme.TabShade);
        for (var i = 0; i < Settings.AttackKinds.Length; i++)
        {
            var target = Settings.AttackKinds[i];
            var width = TabWidths[i];
            var here = target == kind;
            var pressed = ui.Press($"kind.{i}", left, top, width, TabHeight, out var hovered);
            if (here || hovered) ui.Fill(left, top, width, TabHeight, Theme.White, alpha: here ? 0.11f : 0.05f);
            if (here) ui.Fill(left, top + TabHeight - 3f, width, 3f, ui.Accent);
            DrawSample(target, left + (width / 2f), top + 22f, width * 0.86f);
            ui.TextCenter(left + (width / 2f), top + 49f, NameOf(target), here ? Theme.Text : Theme.Sub, UiFont.Small);
            left += width;
            if (!pressed || here) continue;
            kind = target;
            scaleDraft = null;
            copied = string.Empty;
            shownMs = double.NegativeInfinity;
            test.Kind = target;
        }
    }

    private void DrawSample(NumberKind sample, float x, float y, float width) => DrawSample(settings.Face, sample, x, y, width);

    private void DrawSample(NumberFace face, NumberKind sample, float x, float y, float width)
    {
        var (value, bangs) = SampleNumbers.Of(sample, settings.Motions);
        samples.Draw(ui.List, face, sample, value, settings.Marks ? bangs : 0, settings.Commas, settings.Glow, ui.At(x, y), width * ui.Scale);
    }

    /// <summary>見出しと、押すと色を選べる四角。y は見出しの真ん中の高さで、隣の「大きさ」とそろえる。</summary>
    private void DrawColor(float x, float y)
    {
        const float width = 56f;
        const float height = 22f;
        var middle = y + 22f;
        var top = middle - (height / 2f);
        var current = StyleOf(kind).Middle;
        if (ui.Press("color", x, top, width, height, out var hovered)) ImGui.OpenPopup("color.picker");
        ui.Text(x, y, "色", Theme.Sub, UiFont.Small);
        ui.Fill(x, top, width, height, current, Theme.Corner);
        ui.Frame(x, top, width, height, hovered ? Theme.Text : Theme.Line, Theme.Corner, 2f);

        ui.Enabled = settings.HasColor(kind);
        if (ui.Link("color.reset", kind == NumberKind.DamageOverTime ? "通常と同じ" : "既定に戻す", x + width + 10f, middle))
        {
            settings.SetColor(kind, null);
            Commit();
        }

        ui.Enabled = true;
        DrawColorPicker(current, x, middle + (height / 2f) + 6f);
    }

    private void DrawColorPicker(Rgb current, float x, float y)
    {
        ImGui.SetNextWindowPos(ui.At(x, y), ImGuiCond.Appearing);
        PushPopupStyle();
        if (ImGui.BeginPopup("color.picker"))
        {
            var color = new Vector3(current.R, current.G, current.B) / 255f;
            ImGui.SetNextItemWidth(220f * ui.Scale);
            if (ImGui.ColorPicker3("##color", ref color, ImGuiColorEditFlags.NoSidePreview | ImGuiColorEditFlags.NoLabel | ImGuiColorEditFlags.DisplayHex))
            {
                var chosen = ToRgb(color);
                if (chosen != current)
                {
                    settings.SetColor(kind, chosen.Hex);
                    Commit();
                }
            }

            ImGui.EndPopup();
        }

        PopPopupStyle();
    }

    private void DrawLanding(float y)
    {
        Toggle("landing", "着地の光", Left, y, settings.Landing.Of(kind), on => settings.SetLanding(kind, on));
        ui.Text(Left, y + 32f, "跳ねた桁が、着地した瞬間に光ります。", Theme.Sub, UiFont.Small);
        DrawEcho(y + 70f, MotionStyle.Wave, "着地した桁から順に、輪郭が広がって消えます。");
    }

    private void DrawSettle(float y)
    {
        Toggle("settle", "確定の光", Left, y, settings.Settle.Of(kind), on => settings.SetSettle(kind, on));
        var adding = kind == NumberKind.DamageOverTime && settings.DamageOverTimeTotals;
        ui.Text(Left, y + 32f, adding ? "前の合計から増えていき、値が揃った瞬間に、数字全体が光ります。" : "ダメージの15分の1から増えていき、値が揃った瞬間に、数字全体が光ります。", Theme.Sub, UiFont.Small);
        DrawEcho(y + 70f, MotionStyle.Count, "値が揃った瞬間に、数字全体の輪郭が広がって消えます。");
    }

    /// <summary>叩きつけのほかの動きでの残像。</summary>
    private void DrawEcho(float y, MotionStyle motion, string note)
    {
        var effects = settings.EffectsOf(kind);
        Toggle($"echo.{motion}", "残像", Left, y, effects.HasEcho(motion), on => effects.SetEcho(motion, on));
        ui.Text(Left, y + 28f, note, Theme.Sub, UiFont.Small);
        ui.Enabled = effects.HasEcho(motion);
        DrawEchoStrength(Left, y + 60f, 130f);
        DrawEchoSpread(Left + 150f, y + 60f, 130f);
        DrawEchoTime(Left + 300f, y + 60f, 180f);
        ui.Enabled = true;
    }

    private void DrawEchoStrength(float x, float y, float width)
    {
        var effects = settings.EffectsOf(kind);
        Slide("echo.strength", "濃さ", x, y, width, effects.EchoStrength, EffectSettings.MinStrength, 100, "%", value => effects.EchoStrength = value);
    }

    private void DrawEchoSpread(float x, float y, float width)
    {
        var effects = settings.EffectsOf(kind);
        Slide("echo.spread", "広がり", x, y, width, effects.EchoSpread, EffectSettings.MinEchoSpread, EffectSettings.MaxEchoSpread, "%", value => effects.EchoSpread = value);
    }

    private void DrawEchoTime(float x, float y, float width)
    {
        var effects = settings.EffectsOf(kind);
        var seconds = effects.EchoTime / 1000f;
        if (!ui.Slider("echo.time", "消えるまでの時間", x, y, width, ref seconds, EffectSettings.MinEchoTime / 1000f, EffectSettings.MaxEchoTime / 1000f, 0.05f, FormattableString.Invariant($"{seconds:0.00} 秒"), out _)) return;
        effects.EchoTime = (int)MathF.Round(seconds * 1000f);
        Commit();
    }

    /// <summary>継続ダメージだけの設定。どの動きでも同じ場所に出す。</summary>
    private void DrawTotals(float y)
    {
        const float right = Left + 518f;
        ui.Fill(right, y - 22f, 190f, 1f, Theme.Line);
        Toggle("totals", "蓄積表示", right, y, settings.DamageOverTimeTotals, on => settings.DamageOverTimeTotals = on);
        ui.Paragraph(right, y + 28f, 190f, "同じ敵への継続ダメージの合計を出します。ほかの人の分と混ざっている間は推定です。", Theme.Sub);
    }

    private void DrawPop(float y)
    {
        ui.Text(Left, y, "桁が左から順に大きく飛び出し、縮みながら並んで、軽く弾みます。", Theme.Sub, UiFont.Small);
        DrawEcho(y + 70f, MotionStyle.Pop, "並んだ桁から順に、輪郭が広がって消えます。");
    }

    private void DrawSlamEffects(float y)
    {
        const float middle = Left + 232f;
        const float right = Left + 518f;
        const float bottom = 198f;
        var effects = settings.EffectsOf(kind);
        ui.Fill(middle - 21f, y - 12f, 1f, bottom, Theme.Line);
        ui.Fill(right - 21f, y - 12f, 1f, bottom, Theme.Line);

        Toggle("echo", "残像", Left, y, effects.Echo, on => effects.Echo = on);
        ui.Enabled = effects.Echo;
        DrawEchoStrength(Left, y + 31f, 190f);
        DrawEchoSpread(Left, y + 79f, 190f);
        DrawEchoTime(Left, y + 127f, 190f);
        ui.Enabled = true;

        Toggle("sparks", "火花", middle, y, effects.Sparks, on => effects.Sparks = on);
        ui.Enabled = effects.Sparks;
        if (ui.Choose("sparks.style", SparkNames, middle, y + 21f, 244f, Array.IndexOf(SparkStyles, effects.SparkStyle), 2, 27f, UiFont.Small) is { } style)
        {
            effects.SparkStyle = SparkStyles[style];
            Commit(replay: true);
        }

        // 上下に同じ数だけ出すので、2本ずつ増やす。
        Slide("sparks.count", "数", middle, y + 102f, 244f, effects.SparkCount, EffectSettings.MinSparks, EffectSettings.MaxSparks, "本", value => effects.SparkCount = value, 2);
        Slide("sparks.distance", "飛ぶ距離", middle, y + 150f, 244f, effects.SparkDistance, EffectSettings.MinSparkDistance, EffectSettings.MaxSparkDistance, "%", value => effects.SparkDistance = value);
        ui.Enabled = true;

        Toggle("shine", "光の波", right, y, effects.Shine, on => effects.Shine = on);
        ui.Enabled = effects.Shine;
        Slide("shine.strength", "明るさ", right, y + 31f, 190f, effects.ShineStrength, EffectSettings.MinStrength, 100, "%", value => effects.ShineStrength = value);
        ui.Text(right, y + 79f, "左から右へ、光が走ります。", Theme.Sub, UiFont.Small);
        ui.Enabled = true;
    }

    private void DrawFoot(float y)
    {
        const float width = 252f;
        if (ui.Button("copy", "ほかの種類にも同じ動きを使う", Left, y, width)) ImGui.OpenPopup("copy.menu");
        DrawCopyMenu(y, width);
        if (copied.Length > 0) ui.Text(Left + width + 14f, y + 18f, copied, Theme.Sub, UiFont.Small);
        if (!ui.Link("reset", "この種類を初期値に戻す", Right, y + 18f, right: true)) return;
        settings.ResetKind(kind);
        scaleDraft = null;
        copied = string.Empty;
        Commit(replay: true);
    }

    private void DrawCopyMenu(float below, float width)
    {
        const float row = 36f;
        const float edge = 6f;
        var others = Array.FindAll(Settings.AttackKinds, other => other != kind);
        var size = new Vector2(width, (row * (others.Length + 1)) + (edge * 2f));
        var place = ui.At(Left, below - 8f - size.Y);
        ImGui.SetNextWindowPos(place);
        ImGui.SetNextWindowSize(size * ui.Scale);
        PushPopupStyle();
        if (ImGui.BeginPopup("copy.menu", ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoScrollbar))
        {
            // 小さな窓の中でも同じ部品を使い、終わったら元の画面に戻す。
            var (home, scale) = (ui.At(0f, 0f), ui.Scale);
            var accent = ui.Accent;
            ui.Begin(place, scale);
            for (var i = 0; i <= others.Length; i++)
            {
                var all = i == others.Length;
                var top = edge + (i * row);
                var pressed = ui.Press($"copy.{i}", edge, top, width - (edge * 2f), row, out var hovered);
                if (hovered) ui.Fill(edge, top, width - (edge * 2f), row, Theme.Hover, Theme.Corner);
                ui.Text(edge + 12f, top + (row / 2f), all ? $"{others.Length}つすべて" : NameOf(others[i]), Theme.Text);
                if (!pressed) continue;
                foreach (var to in all ? others : [others[i]]) settings.CopyMotion(kind, to);
                copied = all ? $"{others.Length}つすべてに写しました。" : $"{NameOf(others[i])}に写しました。";
                Commit();
                ImGui.CloseCurrentPopup();
            }

            ImGui.EndPopup();
            ui.Begin(home, scale);
            ui.Accent = accent;
        }

        PopPopupStyle();
    }

    // ------------------------------------------------------------------
    // 表示する数字
    // ------------------------------------------------------------------

    private void DrawKinds()
    {
        const float first = 108f;
        const float row = 57f;
        DrawSurface(Head);
        ui.Text(Left, 86f, "表示する数字", Theme.Text, UiFont.Heading);
        for (var i = 0; i < Kinds.Length; i++)
        {
            var (target, label, note) = Kinds[i];
            var top = first + (i * row);
            ui.Fill(Left, top, Inner, 1f, Theme.Line);
            ui.Fill(Left, top + 10f, 128f, 38f, Theme.Plate, Theme.Corner);
            DrawSample(target, Left + 64f, top + 29f, 110f);
            var named = target == NumberKind.Taken;
            ui.Text(Left + 146f, top + (named ? 17f : note is null ? 29f : 20f), label, Theme.Text);
            if (note is not null) ui.Text(Left + 146f, top + 40f, note, Theme.Sub, UiFont.Small);
            if (named) DrawNames(Left + 146f, top + 40f);
            ui.Accent = settings.ModeOf(target) == DisplayMode.Replace ? Theme.Usual : Theme.Pick;
            if (ui.Choose($"mode.{i}", AllModeNames, Right - 330f, top + 11f, 330f, Array.IndexOf(AllModes, settings.ModeOf(target)), 3, 30f, UiFont.Small) is not { } mode) continue;
            settings.SetMode(target, AllModes[mode]);
            Commit();
        }

        var last = first + (Kinds.Length * row);
        ui.Fill(Left, last, Inner, 1f, Theme.Line);
        ui.Text(Left + 146f, last + 29f, "他人が他人にかけた回復", Theme.Text);
        ui.Accent = settings.OthersHeal == DisplayMode.Hidden ? Theme.Usual : Theme.Pick;
        if (ui.Choose("mode.others", WithoutReplaceNames, Right - 330f, last + 11f, 330f, Array.IndexOf(WithoutReplace, settings.OthersHeal), 2, 30f, UiFont.Small) is { } others)
        {
            settings.OthersHeal = WithoutReplace[others];
            Commit();
        }

        ui.Text(Left, Height - 30f, "ミス、無効、他人が他人に回復したMP、バフとデバフは、いつも標準の表示です。", Theme.Sub, UiFont.Small);
    }

    /// <summary>自分が受けたダメージに、技の名前を付けるか。置き換えないなら、標準の表示に任せる。</summary>
    private void DrawNames(float x, float y)
    {
        ui.Accent = Theme.Pick;
        ui.Enabled = settings.Taken == DisplayMode.Replace;
        Toggle("names", "技の名前も出す", x, y, settings.TakenNames, on => settings.TakenNames = on);
        ui.Enabled = true;
    }

    // ------------------------------------------------------------------
    // 共通の見た目
    // ------------------------------------------------------------------

    private void DrawLook()
    {
        const float top = Head + StageHeight;
        const float width = 354f;
        const float right = Left + 402f;
        DrawStage();
        DrawSurface(top);

        var size = sizeDraft ?? settings.Size;
        if (ui.Slider("size", "文字の大きさ", Left, top + 28f, width, ref size, Settings.MinSize, Settings.MaxSize, 1f, $"{size:0} px", out var released)) sizeDraft = size;
        if (released && sizeDraft is { } chosen)
        {
            settings.Size = (int)chosen;
            sizeDraft = null;
            Commit();
        }

        var speed = settings.Speed;
        if (ui.Slider("speed", "再生速度", Left, top + 80f, width, ref speed, Settings.MinSpeed, Settings.MaxSpeed, 0.05f, FormattableString.Invariant($"{speed:0.00} 倍"), out _))
        {
            settings.Speed = speed;
            Commit();
        }

        var linger = settings.Linger;
        if (ui.Slider("linger", "消えるまでの時間", Left, top + 132f, width, ref linger, 0f, Settings.MaxLinger, 0.1f, linger < 0.05f ? "標準" : FormattableString.Invariant($"標準 + {linger:0.0} 秒"), out _))
        {
            settings.Linger = MathF.Round(linger, 1);
            Commit(replay: true);
        }

        Slide("bounce", "跳ねる高さ", Left, top + 184f, width, (int)MathF.Round(settings.Bounce * 100f), 0, (int)(Settings.MaxBounce * 100f), "%", value => settings.Bounce = value / 100f);

        var height = (float)settings.EnemyHeight;
        if (ui.Slider("height", "敵の上に出る数字の高さ", Left, top + 236f, width, ref height, Settings.MinEnemyHeight, Settings.MaxEnemyHeight, 1f, $"{height:+0;-0;0} %", out _))
        {
            settings.EnemyHeight = (int)height;
            Commit();
        }

        ui.Text(Left, top + 280f, "0 % が敵の頭の上、-100 % が足元です。", Theme.Sub, UiFont.Small);
        ui.Text(Left, top + 298f, "大きな敵ほど大きく動きます。", Theme.Sub, UiFont.Small);
        Slide("limit", "同時に表示する数の上限", Left, top + 334f, width, settings.Limit, Settings.MinLimit, Settings.MaxLimit, "個", value => settings.Limit = value);

        Toggle("glow", "数字のまわりを光らせる", right, top + 36f, settings.Glow, on => settings.Glow = on);
        Toggle("marks", "クリティカルに「!」「!!」を付ける", right, top + 78f, settings.Marks, on => settings.Marks = on);
        Toggle("commas", "3桁ごとにカンマを入れる", right, top + 120f, settings.Commas, on => settings.Commas = on);
        DrawFaces(right, top + 166f);
    }

    /// <summary>書体の選択。それぞれの書体で描いた数字を見て選ぶ。y は見出しの真ん中の高さ。</summary>
    private void DrawFaces(float x, float y)
    {
        const float side = 10f;
        const float gap = 8f;
        const float plate = 30f;
        const float height = 52f;
        var width = (Right - x - side) / 2f;
        ui.Text(x, y, "数字の書体", Theme.Sub, UiFont.Small);
        foreach (var face in Faces)
        {
            samples.Prepare(SamplePx * ui.Scale, settings.Palette, face);
            var (row, column) = Math.DivRem((int)face, 2);
            var left = x + (column * (width + side));
            var top = y + 18f + (row * (height + gap));
            var here = settings.Face == face;
            var pressed = ui.Press($"face.{face}", left, top, width, height, out var hovered);
            ui.Fill(left, top, width, plate, Theme.Plate, Theme.Corner, ImDrawFlags.RoundCornersTop);
            DrawSample(face, kind, left + (width / 2f), top + (plate / 2f), width - 24f);
            if (here) ui.Fill(left, top + plate, width, height - plate, ui.Accent);
            ui.TextCenter(left + (width / 2f), top + plate + ((height - plate) / 2f), FaceNames[(int)face], here ? Theme.On(ui.Accent) : hovered ? Theme.Text : Theme.Sub, UiFont.Small);
            ui.Frame(left, top, width, height, here ? ui.Accent : hovered ? Theme.Hover : Theme.Line, Theme.Corner, 1f);
            if (!pressed || here) continue;
            settings.Face = face;
            Commit(replay: true);
        }
    }

    // ------------------------------------------------------------------
    // 描画方式
    // ------------------------------------------------------------------

    private void DrawMethod()
    {
        DrawSurface(Head);
        ui.Text(Left, 86f, "描画方式", Theme.Text, UiFont.Heading);
        DrawChoice(DrawMethodKind.OverScreen, 108f, 96f, "画面に重ねて描く", ["エフェクト", "ホットバーなど", "数字"]);
        DrawChoice(DrawMethodKind.GameUi, 216f, 156f, "ゲームのUIとして描く", ["エフェクト", "数字", "ホットバーなど"]);
        ui.Text(Left + 48f, 312f, "不具合が生じた場合は「画面に重ねて描く」に変更してください。", Theme.Sub, UiFont.Small);
        var (text, isProblem) = methodStatus();
        ui.Paragraph(Left + 48f, 334f, Inner - 72f, text, isProblem ? Theme.Warn : Theme.Sub);

        if (settings.Method == DrawMethodKind.OverScreen)
            Toggle("under", "ゲームの窓(所持品など)の下に表示する", Left, 402f, settings.UnderUi, on => settings.UnderUi = on);

        ui.Fill(Left, 548f, Inner, 1f, Theme.Line);
        ui.Text(Left, 576f, "初期化", Theme.Text, UiFont.Heading);
        ui.Text(Left, 603f, "すべてのページの設定を、初期値に戻します。", Theme.Sub, UiFont.Small);
        if (!confirmReset)
        {
            if (ui.Button("wipe", "すべて初期値に戻す", Left, 624f, 180f)) confirmReset = true;
            return;
        }

        if (ui.Button("wipe.yes", "本当に戻す", Left, 624f, 120f))
        {
            settings.Reset();
            sizeDraft = null;
            scaleDraft = null;
            confirmReset = false;
            Commit();
        }

        if (ui.Button("wipe.no", "やめる", Left + 130f, 624f, 100f)) confirmReset = false;
    }

    private void DrawChoice(DrawMethodKind method, float top, float height, string label, ReadOnlySpan<string> order)
    {
        var here = settings.Method == method;
        var pressed = ui.Press($"method.{method}", Left, top, Inner, height, out var hovered);
        ui.Frame(Left, top, Inner, height, here ? ui.Accent : hovered ? Theme.Hover : Theme.Line, Theme.Corner, 1f);
        ui.Circle(Left + 28f, top + 28f, 10f, here ? ui.Accent : Theme.Sub);
        ui.Circle(Left + 28f, top + 28f, here ? 4f : 8f, Theme.Surface);
        ui.Text(Left + 48f, top + 28f, label, Theme.Text);

        // 重なる順を、奥から手前へ並べて見せる。
        var x = Left + 48f;
        var y = top + 64f;
        for (var i = 0; i < order.Length; i++)
        {
            if (i > 0)
            {
                ui.Stroke(x + 8f, y, x + 22f, y, Theme.Sub, 1.5f);
                ui.Stroke(x + 18f, y - 4f, x + 22.5f, y, Theme.Sub, 1.5f);
                ui.Stroke(x + 18f, y + 4f, x + 22.5f, y, Theme.Sub, 1.5f);
                x += 30f;
            }

            var isNumber = order[i] == "数字";
            var width = ui.Measure(order[i], UiFont.Small) + 20f;
            ui.Fill(x, y - 14f, width, 28f, isNumber ? ui.Accent : Theme.Raise, Theme.Corner);
            ui.Text(x + 10f, y, order[i], isNumber ? Theme.On(ui.Accent) : Theme.Sub, UiFont.Small);
            x += width;
        }

        ui.Text(x + 10f, y, "の順に手前", Theme.Sub, UiFont.Small);
        if (!pressed || here) return;
        settings.Method = method;
        Commit();
    }

    // ------------------------------------------------------------------
    // 共通
    // ------------------------------------------------------------------

    private void Toggle(string id, string label, float x, float y, bool on, Action<bool> set)
    {
        if (!ui.Switch(id, label, x, y, on)) return;
        set(!on);
        Commit(replay: true);
    }

    private void Slide(string id, string label, float x, float y, float width, int current, int min, int max, string unit, Action<int> set, int step = 1)
    {
        var value = (float)current;
        if (!ui.Slider(id, label, x, y, width, ref value, min, max, step, $"{current} {unit}", out _)) return;
        set((int)MathF.Round(value));
        Commit();
    }

    private NumberStyle StyleOf(NumberKind target) => settings.Palette.StyleOf(target);

    private static string NameOf(NumberKind target) => target switch
    {
        NumberKind.Normal => "通常",
        NumberKind.Direct => "ダイレクトヒット",
        NumberKind.Critical => "クリティカルヒット",
        NumberKind.DamageOverTime => "継続ダメージ",
        _ => "ダイレクト+クリティカル",
    };

    private static string NameOf(DisplayMode mode) => mode switch
    {
        DisplayMode.Replace => "置き換える",
        DisplayMode.Standard => "標準のまま",
        _ => "表示しない",
    };

    private static Rgb ToRgb(Vector3 color) => new(ToByte(color.X), ToByte(color.Y), ToByte(color.Z));

    private static byte ToByte(float value) => (byte)((Math.Clamp(value, 0f, 1f) * 255f) + 0.5f);

    private static Vector4 Vector(Rgb color) => new(color.R / 255f, color.G / 255f, color.B / 255f, 1f);

    private void PushPopupStyle()
    {
        ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, Theme.Corner * ui.Scale);
        ImGui.PushStyleVar(ImGuiStyleVar.PopupBorderSize, 1f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(12f * ui.Scale));
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, Theme.Corner * ui.Scale);
        ImGui.PushStyleColor(ImGuiCol.PopupBg, Vector(Theme.Raise));
        ImGui.PushStyleColor(ImGuiCol.Border, Vector(Theme.Line));
        ImGui.PushStyleColor(ImGuiCol.FrameBg, Vector(Theme.Surface));
        ImGui.PushStyleColor(ImGuiCol.Text, Vector(Theme.Text));
    }

    private static void PopPopupStyle()
    {
        ImGui.PopStyleColor(4);
        ImGui.PopStyleVar(4);
    }

    /// <summary>変えた内容を表示に反映する。保存は、操作が終わってから行う。replay なら、見本の数字を出し直す。</summary>
    private void Commit(bool replay = false)
    {
        apply();
        unsaved = true;
        if (replay) shownMs = double.NegativeInfinity;
    }

    private void Save()
    {
        unsaved = false;
        saveFailed = !save();
    }
}
