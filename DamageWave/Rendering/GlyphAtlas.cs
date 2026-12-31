using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin.Services;

namespace DamageWave.Rendering;

/// <summary>文字の画像を何で作るか。Echoes は、叩きつけのほかに、残像の画像もいる種類。</summary>
internal readonly record struct GlyphOrder(GlyphSizes Sizes, Palette Palette, KindMotions Motions, NumberFace Face, KindSwitches Echoes = default);

/// <summary>
/// 文字の画像を別スレッドで作り、できたら差し替える。できるまでは、前の画像を使い続けられる。
/// <see cref="Swap"/> と <see cref="Current"/> は、描画の側だけが使う。
/// </summary>
internal sealed class GlyphAtlas(ITextureProvider textures, IPluginLog log, string fontFolder, string name) : IDisposable
{
    private readonly CancellationTokenSource cancel = new();
    private readonly object gate = new();
    private GlyphOrder? wanted;

    /// <summary>できあがって、差し替えを待っている画像。</summary>
    private Image? next;
    private bool building;
    private bool disposed;

    internal sealed record Image(GlyphSheet Sheet, IDalamudTextureWrap Texture);

    /// <summary>今使う画像。まだなければ null。</summary>
    public Image? Current { get; private set; }

    /// <summary>画像の準備に失敗した理由。成功または準備中なら null。</summary>
    public string? Failure { get; private set; }

    /// <summary>画像を頼む。前と同じ頼みなら何もしない。作っている途中なら、終わったときに続けて作り直す。</summary>
    public void Request(in GlyphOrder order)
    {
        lock (gate)
        {
            if (wanted == order) return;
            wanted = order;
            if (building || disposed) return;
            building = true;
        }

        _ = BuildAsync(cancel.Token);
    }

    /// <summary>新しい画像ができていれば差し替える。差し替えたら true。</summary>
    public bool Swap()
    {
        Image? ready;
        lock (gate)
        {
            ready = next;
            next = null;
        }

        if (ready is null) return false;
        Current?.Texture.Dispose();
        Current = ready;
        return true;
    }

    private async Task BuildAsync(CancellationToken token)
    {
        try
        {
            while (true)
            {
                GlyphOrder order;
                lock (gate) order = wanted!.Value;

                var fontPath = Path.Combine(fontFolder, FaceMetrics.Of(order.Face).File);
                var sheet = await Task.Run(() => GlyphRasterizer.Build(fontPath, order.Sizes, order.Palette, order.Motions, order.Face, order.Echoes), token).ConfigureAwait(false);
                var texture = await textures.CreateFromRawAsync(
                    RawImageSpecification.Rgba32(sheet.Width, sheet.Height), sheet.Pixels, $"DamageWave {name}", token).ConfigureAwait(false);

                lock (gate)
                {
                    if (disposed)
                    {
                        texture.Dispose();
                        return;
                    }

                    next?.Texture.Dispose();
                    next = new Image(sheet, texture);
                    Failure = null;

                    // 作っている間に頼みがまた変わっていたら、最新のもので作り直す。
                    if (wanted == order)
                    {
                        building = false;
                        break;
                    }
                }
            }

            log.Information("{Name} ready", name);
        }
        catch (OperationCanceledException)
        {
            // 準備中にプラグインが無効にされた。
        }
        catch (Exception ex)
        {
            lock (gate) building = false;
            Failure = ex.Message;
            log.Error(ex, "Could not prepare the {Name}", name);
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
            Current?.Texture.Dispose();
            Current = null;
        }

        cancel.Dispose();
    }
}
