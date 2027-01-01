using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace DamageWave.Rendering;

/// <summary>Dalamud の画面に描く描き先。描き終わったゲームの画面の上や、設定画面の中に使う。</summary>
internal sealed class ScreenSink : IGlyphSink
{
    private ImDrawListPtr drawList;
    private ImTextureID texture;
    private ImTextureID nameTexture;

    /// <summary>handle は数字の画像、names は技の名前の画像。名前を描かないなら names はいらない。</summary>
    public void Begin(ImDrawListPtr list, ImTextureID handle, ImTextureID names = default)
    {
        drawList = list;
        texture = handle;
        nameTexture = names;
    }

    public void AddName(int index, in Sprite sprite, in Placement place)
        => drawList.AddImage(nameTexture, place.TopLeft, place.TopLeft + (sprite.Size * place.Scale), sprite.UvMin, sprite.UvMax, ((uint)place.AlphaByte << 24) | 0x00FFFFFFu);

    public void Add(int spriteIndex, in Sprite sprite, in Placement place)
    {
        var color = ((uint)place.AlphaByte << 24) | 0x00FFFFFFu;
        if (place.Angle == 0f)
        {
            drawList.AddImage(texture, place.TopLeft, place.TopLeft + (sprite.Size * place.Scale), sprite.UvMin, sprite.UvMax, color);
            return;
        }

        var (size, min, max) = (sprite.Size, sprite.UvMin, sprite.UvMax);
        drawList.AddImageQuad(
            texture,
            place.TopLeft, place.Corner(new Vector2(size.X, 0f)), place.Corner(size), place.Corner(new Vector2(0f, size.Y)),
            min, new Vector2(max.X, min.Y), max, new Vector2(min.X, max.Y),
            color);
    }
}
