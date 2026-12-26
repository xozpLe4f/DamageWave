using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Dalamud.Interface.Textures;
using Dalamud.Plugin.Services;
using DamageWave.Rendering;

namespace DamageWave;

/// <summary>
/// UIの重ね直しが正しく働く状態かを確かめるための記録。
/// 残すのは部品の名前と場所と、そこにUIが描かれている濃さの平均だけで、画面の画像は残さない。
/// </summary>
internal sealed class UiReport(ITextureProvider textures, ITextureReadbackProvider readback, IPluginLog log)
{
    private const int Rgba = 28;
    private const int Rgb10A2 = 24;
    private const int Bgra = 87;

    public void Save(string path, string header, uint viewportId, ScreenRect screen)
    {
        // UIの一覧はゲームの本体のスレッドでしか読めないので、先に集めておく。
        var parts = GameUi.Describe(screen);
        _ = SaveAsync(path, header, viewportId, screen, parts);
    }

    private async Task SaveAsync(string path, string header, uint viewportId, ScreenRect screen, List<UiPart> parts)
    {
        try
        {
            var args = new ImGuiViewportTextureArgs { ViewportId = viewportId, TakeBeforeImGuiRender = true, KeepTransparency = true };
            var copy = await textures.CreateFromImGuiViewportAsync(args, "DamageWave UI report").ConfigureAwait(false);
            var (spec, data) = await readback.GetRawImageAsync(copy).ConfigureAwait(false);

            var text = new StringBuilder();
            text.Append("# ").AppendLine(header);
            text.Append(CultureInfo.InvariantCulture, $"# image {spec.Width}x{spec.Height} format={spec.DxgiFormat}, viewport {screen.Max.X - screen.Min.X:0}x{screen.Max.Y - screen.Min.Y:0}, ")
                .AppendLine(Describe(spec, data, new ScreenRect(default, new(spec.Width, spec.Height))));
            text.AppendLine("name\tlayer\torder\twindow\tused\tleft\ttop\twidth\theight\tstrength");
            foreach (var part in parts)
            {
                var rect = new ScreenRect(part.Rect.Min - screen.Min, part.Rect.Max - screen.Min);
                text.Append(CultureInfo.InvariantCulture, $"{part.Name}\t{part.Layer}\t{part.Order}\t{(part.IsWindow ? 1 : 0)}\t{(part.Used ? 1 : 0)}\t")
                    .Append(CultureInfo.InvariantCulture, $"{rect.Min.X:0}\t{rect.Min.Y:0}\t{rect.Max.X - rect.Min.X:0}\t{rect.Max.Y - rect.Min.Y:0}\t")
                    .AppendLine(Describe(spec, data, rect));
            }

            await File.WriteAllTextAsync(path, text.ToString(), new UTF8Encoding(false)).ConfigureAwait(false);
            log.Information("Saved the UI report: {Count} parts", parts.Count);
        }
        catch (Exception ex)
        {
            log.Error(ex, "Could not save the UI report");
        }
    }

    /// <summary>範囲の中で、UIのない点、半透明の点、不透明な点の割合。</summary>
    private static string Describe(RawImageSpecification spec, byte[] data, ScreenRect rect)
    {
        if (spec.DxgiFormat is not (Rgba or Rgb10A2 or Bgra)) return "unknown format";

        int none = 0, partial = 0, full = 0;
        var left = Math.Max(0, (int)rect.Min.X);
        var right = Math.Min(spec.Width, (int)rect.Max.X);
        var bottom = Math.Min(spec.Height, (int)rect.Max.Y);
        for (var y = Math.Max(0, (int)rect.Min.Y); y < bottom; y += 2)
        {
            for (var x = left; x < right; x += 2)
            {
                var at = (y * spec.Pitch) + (x * 4) + 3;
                if (at >= data.Length) continue;
                var alpha = spec.DxgiFormat == Rgb10A2 ? (data[at] >> 6) * 85 : data[at];
                if (alpha <= 2) none++;
                else if (alpha >= 253) full++;
                else partial++;
            }
        }

        var total = Math.Max(1, none + partial + full);
        return string.Create(CultureInfo.InvariantCulture, $"none={100.0 * none / total:0}% partial={100.0 * partial / total:0}% full={100.0 * full / total:0}%");
    }
}