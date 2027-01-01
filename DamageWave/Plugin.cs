using System;
using System.Diagnostics;
using System.IO;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Command;
using Dalamud.Game.Config;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using DamageWave.Capture;
using DamageWave.Names;
using DamageWave.Native;
using DamageWave.Rendering;
using DamageWave.Ui;

namespace DamageWave;

public sealed class Plugin : IDalamudPlugin
{
    private const string CommandName = "/dwave";

    private readonly IDalamudPluginInterface pluginInterface;
    private readonly ICommandManager commands;
    private readonly IChatGui chat;
    private readonly IGameConfig gameConfig;
    private readonly IPluginLog log;
    private readonly Settings settings;
    private readonly NumberRenderer renderer;
    private readonly TestDisplay test;
    private readonly UiReport uiReport;
    private readonly NativeCanvas native;
    private readonly CrashMark crashMark;
    private readonly WindowSystem windows = new("DamageWave");
    private readonly SettingsWindow settingsWindow;
    private readonly DalamudFonts uiFonts;
    private readonly SampleGlyphs samples;
    private readonly CaptureLog records = new();
    private readonly ActionNames actions;
    private readonly DamageCapture? capture;
    private readonly PendingNumber[] pending = new PendingNumber[64];
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly string version;
    private readonly bool commandRegistered;
    private bool stopAnnounced;

    /// <summary>チャット欄が使えるようになったら伝えること。</summary>
    private string? notice;
    private int noticeFrames;

    public Plugin(
        IDalamudPluginInterface pluginInterface,
        ICommandManager commands,
        IChatGui chat,
        IGameConfig gameConfig,
        IGameGui gameGui,
        IFlyTextGui flyText,
        IGameInteropProvider interop,
        ITextureProvider textures,
        ITextureReadbackProvider readback,
        IFramework framework,
        INativeOverlayProvider overlay,
        IDataManager data,
        IPluginLog log)
    {
        this.pluginInterface = pluginInterface;
        this.commands = commands;
        this.chat = chat;
        this.gameConfig = gameConfig;
        this.log = log;
        version = typeof(Plugin).Assembly.GetName().Version?.ToString(3) ?? "?";
        settings = LoadSettings();
        crashMark = new CrashMark(Path.Combine(pluginInterface.GetPluginConfigDirectory(), "native-in-use"));
        LeaveGameUiAfterCrash();

        var fontFolder = Path.Combine(pluginInterface.AssemblyLocation.DirectoryName!, "Assets");
        actions = new ActionNames(() => data.GetExcelSheet<Lumina.Excel.Sheets.Action>(), log);
        renderer = new NumberRenderer(textures, new GameScene(gameGui), log, fontFolder, settings.ToLook(), () => new GameLetters(data.GameData));
        test = new TestDisplay(renderer);
        uiReport = new UiReport(textures, readback, log);
        native = new NativeCanvas(overlay, framework, textures, log, renderer, crashMark, () => clock.Elapsed.TotalMilliseconds);
        uiFonts = new DalamudFonts(pluginInterface.UiBuilder, Path.Combine(fontFolder, FaceMetrics.Of(NumberFace.Angular).File));
        samples = new SampleGlyphs(textures, log, fontFolder);
        settingsWindow = new SettingsWindow(
            new SettingsView(settings, renderer, samples, test, uiFonts, DescribeStatus, DescribeMethod, ApplySettings, SaveSettings), uiFonts);
        windows.AddWindow(settingsWindow);

        commandRegistered = commands.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "設定画面を開きます。「/dwave on」と「/dwave off」で置き換えの切り替え、「/dwave test」と「/dwave test all」でテスト表示、「/dwave native」で描画方式の切り替え、「/dwave log」で不具合を調べるための記録の保存ができます。",
        });
        pluginInterface.UiBuilder.Draw += OnDraw;
        pluginInterface.UiBuilder.Draw += windows.Draw;
        pluginInterface.UiBuilder.OpenConfigUi += OpenSettings;
        pluginInterface.UiBuilder.OpenMainUi += OpenSettings;

        // 準備の途中で失敗しても割り込みが残らないよう、最後に始める。
        try
        {
            capture = new DamageCapture(interop, flyText, log, clock, records, settings, DotStatuses.Load(data, log));
        }
        catch (Exception ex)
        {
            // 捕捉できなくても標準の表示は変わらない。テスト表示だけ使える状態で続ける。
            log.Error(ex, "Could not start capturing damage numbers");
        }

        ApplySettings();
        if (commandRegistered)
            log.Information("DamageWave {Version} loaded, replacing: {On}", version, capture is { Replacing: true });
        else
            log.Error("{Command} is already used by another plugin", CommandName);
    }

    public void Dispose()
    {
        // 最初に割り込みを外し、標準の表示に戻す。
        capture?.Dispose();
        native.Dispose();
        pluginInterface.UiBuilder.OpenMainUi -= OpenSettings;
        pluginInterface.UiBuilder.OpenConfigUi -= OpenSettings;
        pluginInterface.UiBuilder.Draw -= windows.Draw;
        pluginInterface.UiBuilder.Draw -= OnDraw;
        windows.RemoveAllWindows();

        // 他のプラグインのコマンドを消さないよう、自分で登録できたときだけ外す。
        if (commandRegistered)
            commands.RemoveHandler(CommandName);

        uiFonts.Dispose();
        samples.Dispose();
        renderer.Dispose();
        log.Information("DamageWave unloaded");
    }

    private void OnDraw()
    {
        if (capture is { Tripped: true })
        {
            if (stopAnnounced) return;
            stopAnnounced = true;
            Print("エラーが続いたため、標準のダメージ表示に戻しました。プラグインを読み込み直すまで、このままです。");
            return;
        }

        try
        {
            var now = clock.Elapsed.TotalMilliseconds;
            renderer.BeginFrame(now);

            // どちらの方式でも、まだ描けない間は標準の表示に任せる。
            var byGameUi = native.Active;
            var canDraw = renderer.Ready && (!byGameUi || native.Ready);
            if (capture is not null)
            {
                var count = capture.Drain(pending, now, canDraw);
                for (var i = 0; i < count; i++)
                {
                    ref readonly var next = ref pending[i];
                    renderer.Spawn(next.Kind, next.Value, next.Bangs, next.Target, next.Feet, next.Head, settings.TakenNames ? actions.Of(next.ActionId) : null);
                }
            }

            var viewport = ImGui.GetMainViewport();
            native.SetScreen(viewport.Pos, viewport.Size);
            test.Update(viewport.Pos, viewport.Size);
            if (byGameUi) renderer.MeasureDrift();
            else renderer.Draw(ImGui.GetBackgroundDrawList(), now, viewport.Pos, viewport.Size);
            ShowNotice();
        }
        catch (Exception ex)
        {
            test.Stop();
            renderer.Clear();
            if (capture is not null)
                capture.ReportError(ex, "Drawing");
            else
                log.Error(ex, "Drawing failed");
        }
    }

    // ------------------------------------------------------------------
    // 設定
    // ------------------------------------------------------------------

    private Settings LoadSettings()
    {
        Settings? loaded = null;
        try
        {
            loaded = pluginInterface.GetPluginConfig() as Settings;
        }
        catch (Exception ex)
        {
            log.Error(ex, "Could not read the settings; using the defaults");
        }

        if (loaded is null && Settings.IsFirstUse(pluginInterface.ConfigFile)) return StartFirstUse();
        loaded ??= new Settings();
        loaded.Repair();
        return loaded;
    }

    /// <summary>初めて使う人の設定を作る。次に起動したときには初めてとみなされないので、すぐに保存する。</summary>
    private Settings StartFirstUse()
    {
        var first = Settings.ForNewUser();
        Save(first);
        log.Information("First use; starting with the typeface {Face}", first.Face);
        return first;
    }

    private bool SaveSettings() => Save(settings);

    private bool Save(Settings value)
    {
        try
        {
            pluginInterface.SavePluginConfig(value);
            return true;
        }
        catch (Exception ex)
        {
            log.Error(ex, "Could not save the settings");
            return false;
        }
    }

    private void ApplySettings()
    {
        if (capture is not null && capture.Replacing != settings.Enabled)
        {
            capture.Replacing = settings.Enabled;
            log.Information("Replacing: {On}", capture.Replacing);
        }

        renderer.Apply(settings.ToLook());
        native.Select(settings.Method == DrawMethod.GameUi);
    }

    /// <summary>ゲームのUIとして描いている間にゲームが落ちていたら、画面に重ねて描く方式に変えておく。</summary>
    private void LeaveGameUiAfterCrash()
    {
        try
        {
            if (!crashMark.Exists) return;
            crashMark.Clear();
        }
        catch (Exception ex)
        {
            // 落ちたかどうか分からないときも、安全なほうを選ぶ。
            log.Error(ex, "Could not check how the last session ended");
        }

        if (settings.Method != DrawMethod.GameUi) return;
        settings.Method = DrawMethod.OverScreen;
        SaveSettings();
        notice = "前回、「ゲームのUIとして描く」を使っている間にゲームが正常に終わらなかったため、「画面に重ねて描く」に変更しました。設定画面の「描画方式」で、もう一度選べます。";
        log.Warning("The game did not close normally while drawing through its UI; using the usual method");
    }

    /// <summary>ログイン前はチャット欄がないので、使えるようになってから伝える。</summary>
    private void ShowNotice()
    {
        if (notice is null || ++noticeFrames % 120 != 0 || GameUi.LayerOf("ChatLog") is null) return;
        Print(notice);
        notice = null;
    }

    private void OpenSettings() => settingsWindow.IsOpen = true;

    /// <summary>今どちらの表示になっているか。問題がないときは、設定画面の隅に出す短い2行。</summary>
    private (string Text, bool IsProblem) DescribeStatus()
    {
        if (capture is null)
            return ("ダメージを捕捉できないため、標準の表示のままです。ゲームの更新後は、プラグインの修正が必要なことがあります。", true);
        if (capture.Tripped)
            return ("エラーが続いたため、標準の表示に戻しています。プラグインを読み込み直してください。", true);
        if (!renderer.Ready && renderer.Failure is { } reason)
            return ($"文字の画像を準備できないため、標準の表示のままです: {reason}", true);
        if (!renderer.Ready)
            return ("文字の画像を準備中", false);
        return (capture.Replacing ? $"バージョン {version}\n置き換え中" : $"バージョン {version}\n標準の表示", false);
    }

    /// <summary>「ゲームのUIとして描く」の状態。</summary>
    private (string Text, bool IsProblem) DescribeMethod()
    {
        if (settings.Method != DrawMethod.GameUi) return (string.Empty, false);
        if (native.Failure is { } reason) return ($"エラーが起きたため、画面に重ねて描いています。選び直すと、もう一度試します: {reason}", true);
        return (native.Ready ? "この方式で描いています。" : "準備しています。ログインすると始まります。それまでは標準の表示です。", false);
    }

    // ------------------------------------------------------------------
    // コマンド
    // ------------------------------------------------------------------

    private void OnCommand(string command, string arguments)
    {
        switch (arguments.Trim().ToLowerInvariant())
        {
            case "":
                settingsWindow.Toggle();
                break;
            case "on":
                SetReplacing(true);
                break;
            case "off":
                SetReplacing(false);
                break;
            case "log":
                SaveRecords();
                break;
            case "test":
                test.Kind = NumberKind.Normal;
                ToggleTest(TestMode.Single);
                break;
            case "test all":
                ToggleTest(TestMode.All);
                break;
            case "native":
                settings.Method = settings.Method == DrawMethod.GameUi ? DrawMethod.OverScreen : DrawMethod.GameUi;
                ApplySettings();
                SaveSettings();
                Print(settings.Method == DrawMethod.GameUi ? "数字を、ゲームのUIとして描きます。もう一度「/dwave native」で、画面に重ねて描きます。" : "数字を、画面に重ねて描きます。もう一度「/dwave native」で、ゲームのUIとして描きます。");
                break;
            default:
                Print($"「{CommandName}」だけで設定画面を開きます。そのあとに付けられるのは、on、off、test、test all、native、log です。");
                break;
        }
    }

    private void SetReplacing(bool on)
    {
        settings.Enabled = on;
        ApplySettings();
        SaveSettings();

        var (text, isProblem) = DescribeStatus();
        if (isProblem) Print(text);
        else Print(on ? "ダメージと回復の数字を置き換えます。「/dwave off」で標準の表示に戻ります。" : "標準のダメージ表示に戻しました。");
    }

    private void SaveRecords()
    {
        try
        {
            var folder = pluginInterface.GetPluginConfigDirectory();
            var header = $"DamageWave {version}, replacing={capture?.Replacing}, {ReadOption(UiControlOption.FlyTextDisp)}, {ReadOption(UiControlOption.PopUpTextDisp)}, {renderer.Stats} {native.Stats}";
            var count = records.Save(Path.Combine(folder, "capture.tsv"), header);
            var unowned = records.SaveUnowned(Path.Combine(folder, "unowned.tsv"), header);
            var viewport = ImGui.GetMainViewport();
            uiReport.Save(Path.Combine(folder, "ui.tsv"), header, viewport.ID, new ScreenRect(viewport.Pos, viewport.Pos + viewport.Size));
            log.Information("Saved {Count} capture records, {Unowned} without an owner", count, unowned);
            Print($"記録 {count}件を保存しました。読み込んでから今までに、持ち主が分からなかった継続ダメージと継続回復は {unowned}件です。");
        }
        catch (Exception ex)
        {
            log.Error(ex, "Could not save the capture records");
            Print($"記録を保存できませんでした: {ex.Message}");
        }
    }

    private string ReadOption(UiControlOption option)
        => gameConfig.TryGet(option, out uint value) ? $"{option}={value}" : $"{option}=?";

    private void ToggleTest(TestMode mode)
    {
        if (!renderer.Ready && renderer.Failure is { } reason)
        {
            Print($"文字の画像を準備できませんでした: {reason}");
            return;
        }

        test.Toggle(mode);
        Print(test.Mode == TestMode.Off ? "テスト表示を止めました。" : "テスト表示を始めました。同じコマンドで止まります。");
    }

    private void Print(string message) => chat.Print(message, "DamageWave");
}
