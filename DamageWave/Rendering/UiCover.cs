using System;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin.Services;

namespace DamageWave.Rendering;

/// <summary>
/// 数字がゲームの窓の下にあるように見せる。
/// プラグインの絵は、ゲームがUIまで描き終えた画面の上に重なる。一方ゲームは、画面の透明度の欄に
/// 「そこにUIがどれだけ濃く描かれているか」を残している。そこで、数字を描く前の画面を写しておき、
/// 数字を描いたあとに、窓の内側だけその濃さで重ね直す。ゲームのUIには触れない。
/// 透明度の欄には攻撃のエフェクトも書き込まれるので、窓の外では決して重ね直さない。
/// </summary>
internal sealed class UiCover(ITextureProvider textures, IScene scene, IPluginLog log) : IDisposable
{
    /// <summary>数字がこの時間出ていなければ、画面を写すのをやめる。</summary>
    private const double IdleMs = 30000;

    private const int MaxRects = 160;

    private readonly CancellationTokenSource cancel = new();
    private readonly object gate = new();
    private IDalamudTextureWrap? screenCopy;
    private bool requested;
    private bool failed;
    private bool disposed;
    private double lastUsedMs;
    private long covered;

    /// <summary>動作の状態。</summary>
    public string Stats => $"cover={(failed ? "failed" : screenCopy is null ? "idle" : "on")} covered={covered}";

    /// <summary>数字をすべて描いたあとに呼ぶ。</summary>
    public void Draw(ImDrawListPtr drawList, ReadOnlySpan<LiveNumber> numbers, in ScreenRect screen, in Look look, GlyphSheet sheet, double nowMs)
    {
        if (failed || screen.IsEmpty) return;
        if (!look.UnderUi || !AnyVisible(numbers))
        {
            if (requested && nowMs - lastUsedMs > IdleMs) Release();
            return;
        }

        lastUsedMs = nowMs;
        if (!requested)
        {
            requested = true;
            _ = StartAsync(ImGui.GetMainViewport().ID);
        }

        if (screenCopy is not { } copy) return;

        Span<ScreenRect> rects = stackalloc ScreenRect[MaxRects];
        var count = scene.FindWindows(screen, rects);
        var size = screen.Max - screen.Min;
        for (var i = 0; i < count; i++)
        {
            var part = ScreenRect.CoveredPart(rects[i], numbers, screen, sheet, look.Bounce, look.Effects);
            if (part.IsEmpty) continue;
            drawList.AddImage(copy.Handle, part.Min, part.Max, (part.Min - screen.Min) / size, (part.Max - screen.Min) / size, 0xFFFFFFFFu);
            covered++;
        }
    }

    /// <summary>重ね直しの要らない方式で描いている間は、画面を写すのをやめる。</summary>
    public void Rest() => Release();

    private static bool AnyVisible(ReadOnlySpan<LiveNumber> numbers)
    {
        foreach (ref readonly var number in numbers)
        {
            if (number.Active && number.Visible) return true;
        }

        return false;
    }

    private async Task StartAsync(uint viewportId)
    {
        try
        {
            // KeepTransparency を付けないと、UIの濃さの情報が消される。
            var args = new ImGuiViewportTextureArgs
            {
                ViewportId = viewportId,
                AutoUpdate = true,
                TakeBeforeImGuiRender = true,
                KeepTransparency = true,
            };
            var copy = await textures.CreateFromImGuiViewportAsync(args, "DamageWave screen", cancel.Token).ConfigureAwait(false);
            lock (gate)
            {
                if (disposed) copy.Dispose();
                else screenCopy = copy;
            }
        }
        catch (OperationCanceledException)
        {
            // 準備中にプラグインが無効にされた。
        }
        catch (Exception ex)
        {
            // 写せなくても、数字がUIの手前に出るだけなので続ける。
            failed = true;
            log.Error(ex, "Could not copy the screen; numbers will be drawn over the game UI");
        }
    }

    private void Release()
    {
        lock (gate)
        {
            // まだ準備中なら、終わってから次の機会に片付ける。
            if (screenCopy is null) return;
            screenCopy.Dispose();
            screenCopy = null;
            requested = false;
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            cancel.Cancel();
            screenCopy?.Dispose();
            screenCopy = null;
        }

        cancel.Dispose();
    }
}
