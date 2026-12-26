using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;

namespace DamageWave.Rendering;

/// <summary>
/// 設定画面に並べる、動かない小さな数字。
/// ゲームに出す画像を縮めると線がつぶれるので、設定画面での大きさに合わせた画像を、書体ごとに別に持つ。
/// </summary>
internal sealed class SampleGlyphs(ITextureProvider textures, IPluginLog log, string fontFolder) : IDisposable
{
    private readonly GlyphAtlas[] atlases = [.. Enum.GetValues<NumberFace>().Select(face => new GlyphAtlas(textures, log, fontFolder, $"sample glyphs {face}"))];
    private readonly ScreenSink sink = new();

    /// <summary>毎フレーム、その書体で描く前に呼ぶ。px は文字の大きさ(ピクセル)で、どの種類も同じ。</summary>
    public void Prepare(float px, in Palette palette, NumberFace face)
    {
        var atlas = atlases[(int)face];
        atlas.Request(new GlyphOrder(new GlyphSizes(MathF.Round(px), Even: true), palette, default, face));
        atlas.Swap();
    }

    /// <summary>center を真ん中にして描く。maxWidth(ピクセル)に収まらなければ縮める。</summary>
    public void Draw(ImDrawListPtr drawList, NumberFace face, NumberKind kind, uint value, int bangs, bool commas, bool glow, Vector2 center, float maxWidth)
    {
        if (atlases[(int)face].Current is not { } current) return;

        var sheet = current.Sheet;
        var number = LiveNumber.Create(kind, value, bangs, commas, default, 0) with { Face = face };
        var px = sheet.Sizes.PxOf(kind);
        var zoom = MathF.Min(1f, maxWidth / (number.WidthRatio * px));
        sink.Begin(drawList, current.Texture.Handle);
        if (glow) Lay(GlyphLayer.Glow);
        Lay(GlyphLayer.Body);

        void Lay(GlyphLayer layer)
        {
            for (var i = 0; i < number.Length; i++)
            {
                if (number.TryPlaceStill(sheet, i, layer, center, zoom, out var sprite, out var place)) sink.Add(number.SpriteIndex(i, layer), sprite, place);
            }
        }
    }

    public void Dispose()
    {
        foreach (var atlas in atlases) atlas.Dispose();
    }
}
