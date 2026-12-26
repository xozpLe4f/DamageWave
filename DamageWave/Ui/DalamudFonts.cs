using System;
using System.Linq;
using Dalamud;
using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;

namespace DamageWave.Ui;

/// <summary>設定画面の書体を Dalamud に用意してもらう。画面を初めて開くまでは、何も作らない。</summary>
internal sealed class DalamudFonts(IUiBuilder builder, string brandFontPath) : IUiFonts, IDisposable
{
    private IFontAtlas? atlas;
    private IFontHandle[] handles = [];
    private float scale;

    /// <summary>描き始めてよいか。用意に失敗したときも、Dalamud の書体で描けるので true。</summary>
    public bool Ready => handles.Length > 0 && handles.All(handle => handle.Available || handle.LoadException is not null);

    /// <summary>画面の拡大率に合わせる。変わったときだけ作り直し、できるまでは前の書体を使う。</summary>
    public void Use(float value)
    {
        if (scale == value) return;
        scale = value;
        if (atlas is not null)
        {
            _ = atlas.BuildFontsAsync();
            return;
        }

        atlas = builder.CreateFontAtlas(FontAtlasAutoRebuildMode.Async, false, "DamageWave settings");
        using (atlas.SuppressAutoRebuild())
            handles = [.. Enum.GetValues<UiFont>().Select(font => atlas.NewDelegateFontHandle(step => step.OnPreBuild(kit => Add(kit, font))))];
    }

    public IDisposable Push(UiFont font) => handles[(int)font].Push();

    private void Add(IFontAtlasBuildToolkitPreBuild kit, UiFont font)
    {
        var config = new SafeFontConfig { SizePx = UiFontSizes.LineHeightOf(font) * scale };
        if (font == UiFont.Brand)
        {
            config.GlyphRanges = "DamageWave".ToGlyphRange();
            kit.Font = kit.AddFontFromFile(brandFontPath, config);
            return;
        }

        config.GlyphRanges = GlyphRangesJapanese.GlyphRanges;
        kit.Font = kit.AddDalamudAssetFont(DalamudAsset.NotoSansCjkMedium, config);
    }

    public void Dispose()
    {
        foreach (var handle in handles) handle.Dispose();
        handles = [];
        atlas?.Dispose();
        atlas = null;
    }
}
