using System.IO;
using Dalamud.Plugin.Services;

namespace DamageWave.Rendering;

/// <summary>文字の画像を何で作るか。Echoes は、叩きつけのほかに、残像の画像もいる種類。</summary>
internal readonly record struct GlyphOrder(GlyphSizes Sizes, Palette Palette, KindMotions Motions, NumberFace Face, KindSwitches Echoes = default);

/// <summary>数字の画像。</summary>
internal sealed class GlyphAtlas(ITextureProvider textures, IPluginLog log, string fontFolder, string name) : SheetAtlas<GlyphOrder, GlyphSheet>(textures, log, name)
{
    protected override GlyphSheet Build(GlyphOrder order)
        => GlyphRasterizer.Build(Path.Combine(fontFolder, FaceMetrics.Of(order.Face).File), order.Sizes, order.Palette, order.Motions, order.Face, order.Echoes);
}
