using System;
using System.Collections.Generic;
using System.IO;
using Dalamud.Interface.GameFonts;
using DamageWave.Rendering;
using Lumina;
using Lumina.Data.Files;

namespace DamageWave.Names;

/// <summary>ゲームがUIに使っている文字(AXIS)。いちばん大きいものを読み、使う大きさに縮めて描く。</summary>
internal sealed class GameLetters : ILetters
{
    private const string FontPath = "common/font/AXIS_36.fdt";

    /// <summary>敵の技の名前にはカタカナが多いので、ひらがなとカタカナは初めに読んでおく。</summary>
    private const char FirstKana = '\u3041';
    private const char LastKana = '\u30FE';

    private readonly GameData game;
    private readonly FdtReader font;
    private readonly Dictionary<char, Letter> loaded = [];

    /// <summary>文字の画像の元。大きいので、メモリが足りなければ手放し、いるときに読み直す。</summary>
    private readonly Dictionary<int, WeakReference<TexFile>> pages = [];

    /// <summary>ファイルを読むので、描画とは別のスレッドで作る。</summary>
    public GameLetters(GameData game)
    {
        this.game = game;
        font = new FdtReader(game.GetFile(FontPath)?.Data ?? throw new FileNotFoundException("The game font was not found", FontPath));
        for (var c = FirstKana; c <= LastKana; c++) Load(c);
    }

    /// <summary>ポイントをピクセルに直したもの。</summary>
    public float Size => font.FontHeader.Size * 4f / 3f;

    public float Ascent => font.FontHeader.Ascent;

    public float LineHeight => font.FontHeader.LineHeight;

    public int? AdvanceOf(char c) => font.FindGlyph(c)?.AdvanceWidth;

    public Letter? Load(char c)
    {
        if (loaded.TryGetValue(c, out var known)) return known;
        if (font.FindGlyph(c) is not { } glyph) return null;

        // 1枚の画像の赤、緑、青、透明度に、それぞれ別の文字が入っている。
        var page = Page(glyph.TextureFileIndex);
        var (data, stride, channel) = (page.ImageData, page.Header.Width, glyph.TextureChannelByteIndex);
        var cover = new byte[glyph.BoundingWidth * glyph.BoundingHeight];
        for (var y = 0; y < glyph.BoundingHeight; y++)
        {
            for (var x = 0; x < glyph.BoundingWidth; x++)
                cover[(y * glyph.BoundingWidth) + x] = data[((((glyph.TextureOffsetY + y) * stride) + glyph.TextureOffsetX + x) * 4) + channel];
        }

        return loaded[c] = new Letter(glyph.BoundingWidth, glyph.BoundingHeight, glyph.CurrentOffsetY, glyph.AdvanceWidth, cover);
    }

    private TexFile Page(int index)
    {
        if (pages.TryGetValue(index, out var kept) && kept.TryGetTarget(out var page)) return page;
        var path = $"common/font/font{index + 1}.tex";
        page = game.GetFile<TexFile>(path) ?? throw new FileNotFoundException("The image of the game font was not found", path);
        pages[index] = new WeakReference<TexFile>(page);
        return page;
    }
}
