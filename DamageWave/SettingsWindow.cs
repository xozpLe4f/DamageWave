using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using DamageWave.Rendering;

namespace DamageWave;

/// <summary>設定画面。変えた内容はすぐ表示に効き、操作を終えたときに保存する。</summary>
internal sealed class SettingsWindow : Window
{
    private static readonly (NumberKind Kind, string Label)[] Kinds =
    [
        (NumberKind.Normal, "自分の攻撃(通常)"),
        (NumberKind.Direct, "自分の攻撃(クリティカル、ダイレクトヒット)"),
        (NumberKind.DamageOverTime, "自分の継続ダメージ"),
        (NumberKind.Heal, "自分への回復、自分がかけた回復"),
        (NumberKind.Taken, "自分が受けたダメージ"),
        (NumberKind.Other, "他人の攻撃"),
        (NumberKind.Ally, "味方が受けたダメージ"),
    ];

    private static readonly (NumberKind Kind, string Label)[] ColorKinds =
    [
        (NumberKind.Normal, "通常(継続ダメージも同じ色になります)"),
        (NumberKind.Direct, "ダイレクトヒット"),
        (NumberKind.Critical, "クリティカルヒット"),
        (NumberKind.CriticalDirect, "ダイレクトヒットかつクリティカルヒット"),
    ];

    private static readonly DisplayMode[] AllModes = [DisplayMode.Replace, DisplayMode.Standard, DisplayMode.Hidden];
    private static readonly DisplayMode[] WithoutReplace = [DisplayMode.Standard, DisplayMode.Hidden];
    private static readonly Vector4 Warning = new(1f, 0.6f, 0.35f, 1f);

    private readonly Settings settings;
    private readonly TestDisplay test;
    private readonly Func<(string Text, bool IsProblem)> methodStatus;
    private readonly Func<(string Text, bool IsProblem)> status;
    private readonly Action apply;
    private readonly Func<bool> save;

    /// <summary>スライダーを動かしている途中の大きさ。文字の画像を何度も作り直さないよう、離したときに決める。</summary>
    private int? sizeDraft;
    private bool confirmReset;

    /// <summary>変えたあと、まだ保存していない。操作している間は待ち、手を離したときに一度だけ保存する。</summary>
    private bool unsaved;
    private bool saveFailed;

    public SettingsWindow(Settings settings, TestDisplay test, Func<(string Text, bool IsProblem)> status, Func<(string Text, bool IsProblem)> methodStatus, Action apply, Func<bool> save)
        : base("DamageWave 設定###DamageWaveSettings")
    {
        this.settings = settings;
        this.test = test;
        this.status = status;
        this.methodStatus = methodStatus;
        this.apply = apply;
        this.save = save;

        // テスト表示は画面の中央に出るので、最初は左上に開く。
        Position = new Vector2(60f, 60f);
        PositionCondition = ImGuiCond.FirstUseEver;
        Size = new Vector2(560f, 960f);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(440f, 320f), MaximumSize = new Vector2(1200f, 1600f) };
    }

    public override void OnClose()
    {
        test.Stop();
        if (unsaved) Save();
        sizeDraft = null;
        confirmReset = false;
    }

    public override void Draw()
    {
        DrawSwitch();
        ImGui.Separator();
        DrawKinds();
        ImGui.Separator();
        DrawColors();
        ImGui.Separator();
        DrawLook();
        ImGui.Separator();
        DrawMethodChoice();
        ImGui.Separator();
        DrawTest();
        ImGui.Separator();
        DrawReset();
        if (unsaved && !ImGui.IsAnyItemActive()) Save();
    }

    private void DrawSwitch()
    {
        var enabled = settings.Enabled;
        if (ImGui.Checkbox("ダメージと回復の数字を置き換える", ref enabled))
        {
            settings.Enabled = enabled;
            Commit();
        }

        var (text, isProblem) = status();
        ImGui.PushTextWrapPos(0f);
        if (isProblem) ImGui.TextColored(Warning, text);
        else ImGui.TextDisabled(text);
        if (saveFailed) ImGui.TextColored(Warning, "設定を保存できませんでした。今の設定は、ゲームを終えると失われます。");
        ImGui.PopTextWrapPos();
    }

    private void DrawKinds()
    {
        ImGui.TextUnformatted("種類ごとの表示");
        if (!ImGui.BeginTable("kinds", 2, ImGuiTableFlags.SizingStretchProp)) return;
        ImGui.TableSetupColumn("name", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("mode", ImGuiTableColumnFlags.WidthFixed, ImGui.CalcTextSize("標準のまま").X + 60f);

        foreach (var (kind, label) in Kinds)
        {
            if (DrawMode(label, new Vector4(ToVector(NumberStyle.Of(kind).Middle), 1f), settings.ModeOf(kind), AllModes) is { } mode)
            {
                settings.SetMode(kind, mode);
                Commit();
            }
        }

        if (DrawMode("他人が他人にかけた回復", null, settings.OthersHeal, WithoutReplace) is { } healMode)
        {
            settings.OthersHeal = healMode;
            Commit();
        }

        ImGui.EndTable();
        ImGui.TextDisabled("ミス、無効、MP回復、バフとデバフは、いつも標準の表示です。");
    }

    private void DrawColors()
    {
        ImGui.TextUnformatted("自分の攻撃の色");
        ImGui.SameLine();
        ImGui.TextDisabled("色の四角を押すと選べます");
        if (!ImGui.BeginTable("colors", 3, ImGuiTableFlags.SizingStretchProp)) return;
        ImGui.TableSetupColumn("name", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("color", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn("reset", ImGuiTableColumnFlags.WidthFixed);

        foreach (var (kind, label) in ColorKinds)
        {
            var current = settings.Palette.StyleOf(kind).Middle;
            var color = ToVector(current);
            ImGui.PushID(label);
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(new Vector4(color, 1f), label);

            ImGui.TableNextColumn();
            if (ImGui.ColorEdit3("##color", ref color, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoLabel))
            {
                var chosen = ToRgb(color);
                if (chosen != current)
                {
                    settings.SetColor(kind, chosen.Hex);
                    Commit();
                }
            }

            ImGui.TableNextColumn();
            ImGui.BeginDisabled(!settings.HasColor(kind));
            if (ImGui.Button("既定の色に戻す"))
            {
                settings.SetColor(kind, null);
                Commit();
            }

            ImGui.EndDisabled();
            ImGui.PopID();
        }

        ImGui.EndTable();
    }

    private static Vector3 ToVector(Rgb color) => new(color.R / 255f, color.G / 255f, color.B / 255f);

    private static Rgb ToRgb(Vector3 color) => new(ToByte(color.X), ToByte(color.Y), ToByte(color.Z));

    private static byte ToByte(float value) => (byte)((Math.Clamp(value, 0f, 1f) * 255f) + 0.5f);

    /// <summary>1行分。選び直されたら、その扱いを返す。</summary>
    private static DisplayMode? DrawMode(string label, Vector4? color, DisplayMode current, DisplayMode[] choices)
    {
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        if (color is { } value) ImGui.TextColored(value, label);
        else ImGui.TextUnformatted(label);

        ImGui.TableNextColumn();
        ImGui.SetNextItemWidth(-1f);
        ImGui.PushID(label);
        DisplayMode? chosen = null;
        if (ImGui.BeginCombo("##mode", NameOf(current)))
        {
            foreach (var choice in choices)
            {
                if (ImGui.Selectable(NameOf(choice), choice == current) && choice != current) chosen = choice;
            }

            ImGui.EndCombo();
        }

        ImGui.PopID();
        return chosen;
    }

    private static string NameOf(DisplayMode mode) => mode switch
    {
        DisplayMode.Replace => "置き換える",
        DisplayMode.Standard => "標準のまま",
        _ => "表示しない",
    };

    private void DrawLook()
    {
        ImGui.TextUnformatted("見た目");
        ImGui.PushItemWidth(ImGui.GetContentRegionAvail().X * 0.55f);

        var size = sizeDraft ?? settings.Size;
        if (ImGui.SliderInt("文字の大きさ", ref size, Settings.MinSize, Settings.MaxSize, "%d px", ImGuiSliderFlags.AlwaysClamp)) sizeDraft = size;
        if (ImGui.IsItemDeactivatedAfterEdit() && sizeDraft is { } chosen)
        {
            settings.Size = chosen;
            sizeDraft = null;
            Commit();
        }

        var speed = settings.Speed;
        if (ImGui.SliderFloat("再生速度", ref speed, Settings.MinSpeed, Settings.MaxSpeed, "%.2f 倍", ImGuiSliderFlags.AlwaysClamp))
        {
            settings.Speed = speed;
            Commit();
        }

        var bounce = (int)MathF.Round(settings.Bounce * 100f);
        if (ImGui.SliderInt("跳ねる高さ", ref bounce, 0, (int)(Settings.MaxBounce * 100f), "%d %%", ImGuiSliderFlags.AlwaysClamp))
        {
            settings.Bounce = bounce / 100f;
            Commit();
        }

        var enemyHeight = settings.EnemyHeight;
        if (ImGui.SliderInt("敵の上に出る数字の高さ", ref enemyHeight, Settings.MinEnemyHeight, Settings.MaxEnemyHeight, "%+d %%", ImGuiSliderFlags.AlwaysClamp))
        {
            settings.EnemyHeight = enemyHeight;
            Commit();
        }

        ImGui.TextDisabled("0 % が敵の頭の上、-100 % が足元です。大きな敵ほど大きく動きます。");

        var limit = settings.Limit;
        if (ImGui.SliderInt("同時に表示する数の上限", ref limit, Settings.MinLimit, Settings.MaxLimit, "%d 個", ImGuiSliderFlags.AlwaysClamp))
        {
            settings.Limit = limit;
            Commit();
        }

        ImGui.PopItemWidth();

        var glow = settings.Glow;
        if (ImGui.Checkbox("数字のまわりを光らせる", ref glow))
        {
            settings.Glow = glow;
            Commit();
        }

        var marks = settings.Marks;
        if (ImGui.Checkbox("クリティカルヒットに「!」、ダイレクトヒットも重なったら「!!」を付ける", ref marks))
        {
            settings.Marks = marks;
            Commit();
        }
    }

    private void DrawMethodChoice()
    {
        ImGui.TextUnformatted("描き方");
        if (ImGui.RadioButton("画面に重ねて描く(今までの方式)", settings.Method == DrawMethod.OverScreen)) Choose(DrawMethod.OverScreen);
        ImGui.Indent();
        ImGui.BeginDisabled(settings.Method != DrawMethod.OverScreen);
        var underUi = settings.UnderUi;
        if (ImGui.Checkbox("ゲームの窓(所持品など)の下に表示する", ref underUi))
        {
            settings.UnderUi = underUi;
            Commit();
        }

        ImGui.EndDisabled();
        ImGui.Unindent();

        if (ImGui.RadioButton("ゲームのUIとして描く(試験中)", settings.Method == DrawMethod.GameUi)) Choose(DrawMethod.GameUi);
        ImGui.Indent();
        ImGui.PushTextWrapPos(0f);
        ImGui.TextDisabled("エフェクトより手前、ホットバーや窓より下に出ます。ゲームが落ちる可能性があります。");
        var (text, isProblem) = methodStatus();
        if (isProblem) ImGui.TextColored(Warning, text);
        else if (text.Length > 0) ImGui.TextDisabled(text);
        ImGui.PopTextWrapPos();
        ImGui.Unindent();
    }

    private void Choose(DrawMethod method)
    {
        if (settings.Method == method) return;
        settings.Method = method;
        Commit();
    }

    private void DrawTest()
    {
        ImGui.TextUnformatted("テスト表示(画面の中央に繰り返し出ます)");
        if (ImGui.Button(test.Mode == TestMode.All ? "止める###all" : "全種類を出す###all")) test.Toggle(TestMode.All);
        ImGui.SameLine();
        if (ImGui.Button(test.Mode == TestMode.Single ? "止める###one" : "1つだけ出す###one")) test.Toggle(TestMode.Single);
    }

    private void DrawReset()
    {
        if (!confirmReset)
        {
            if (ImGui.Button("初期値に戻す")) confirmReset = true;
            return;
        }

        ImGui.TextUnformatted("種類ごとの表示と見た目を、すべて初期値に戻しますか?");
        if (ImGui.Button("戻す"))
        {
            settings.Reset();
            sizeDraft = null;
            confirmReset = false;
            Commit();
        }

        ImGui.SameLine();
        if (ImGui.Button("やめる")) confirmReset = false;
    }

    /// <summary>変えた内容を表示に反映する。保存は、操作が終わってから行う。</summary>
    private void Commit()
    {
        apply();
        unsaved = true;
    }

    private void Save()
    {
        unsaved = false;
        saveFailed = !save();
    }
}
