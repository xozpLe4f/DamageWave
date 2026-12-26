using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using DamageWave.Ui;

namespace DamageWave;

/// <summary>設定画面の窓。枠も背景も使わず、中身は <see cref="SettingsView"/> がすべて描く。</summary>
internal sealed class SettingsWindow : Window
{
    /// <summary>ゲームの画面が小さいときに、窓のまわりに残すすき間。</summary>
    private const float Margin = 24f;

    private readonly SettingsView view;
    private readonly DalamudFonts fonts;
    private float scale = 1f;

    public SettingsWindow(SettingsView view, DalamudFonts fonts)
        : base("DamageWave 設定###DamageWavePanel")
    {
        this.view = view;
        this.fonts = fonts;
        Flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove
            | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoDocking;

        // 数字が動く場所は後ろのゲーム画面を見せるので、ぼかさない。
        AllowBackgroundBlur = false;
        DisableFadeInFadeOut = true;

        // テスト表示は画面の中央に出るので、最初は左上に開く。
        Position = new Vector2(60f, 60f);
        PositionCondition = ImGuiCond.FirstUseEver;
        SizeCondition = ImGuiCond.Always;
    }

    public override void PreDraw()
    {
        // Dalamud の拡大率に合わせる。画面に収まらないときは、収まるところまで縮める。
        var room = ImGui.GetMainViewport().Size - new Vector2(Margin * 2f);
        var fit = MathF.Min(room.X / SettingsView.Width, room.Y / SettingsView.Height);
        scale = MathF.Round(Math.Clamp(MathF.Min(ImGuiHelpers.GlobalScale, fit), 0.5f, 4f), 2);
        fonts.Use(scale);
        Size = new Vector2(SettingsView.Width, SettingsView.Height) * scale / ImGuiHelpers.GlobalScale;

        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
    }

    public override void PostDraw() => ImGui.PopStyleVar(2);

    public override void Draw()
    {
        if (!fonts.Ready) return;
        view.Draw(ImGui.GetWindowPos(), scale);
        if (view.CloseRequested) IsOpen = false;
    }

    public override void OnClose() => view.OnClose();
}
