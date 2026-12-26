using System;
using System.Runtime.InteropServices;
using Dalamud.Utility;
using DamageWave.Rendering;
using FFXIVClientStructs.FFXIV.Client.Graphics.Kernel;
using FFXIVClientStructs.FFXIV.Client.System.Memory;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace DamageWave.Native;

/// <summary>
/// 全種類の文字を並べた画像と、そのどこを切り出すかの一覧を、ゲームのUIが読める形で持つ。
/// 一覧の番号は <see cref="GlyphSheet.Sprites"/> の番号と同じ。
/// </summary>
internal sealed unsafe class GlyphBank
{
    private AtkUldAsset* asset;

    /// <summary>texture の持ち主はここに移る。</summary>
    public GlyphBank(GlyphSheet sheet, Texture* texture)
    {
        ThreadSafety.AssertMainThread();
        try
        {
            asset = AllocateZeroed<AtkUldAsset>(1);
            asset->AtkTexture.Ctor();
            asset->AtkTexture.KernelTexture = texture;
            asset->AtkTexture.TextureType = TextureType.KernelTexture;

            Parts = AllocateZeroed<AtkUldPartsList>(1);
            Parts->Parts = AllocateZeroed<AtkUldPart>(sheet.Sprites.Length);
            Parts->PartCount = (uint)sheet.Sprites.Length;
            for (var i = 0; i < sheet.Sprites.Length; i++)
            {
                var (x, y, width, height) = sheet.PixelArea(i);
                Parts->Parts[i] = new AtkUldPart
                {
                    UldAsset = asset,
                    U = (ushort)x,
                    V = (ushort)y,
                    Width = (ushort)width,
                    Height = (ushort)height,
                };
            }
        }
        catch
        {
            Free();
            throw;
        }
    }

    public AtkUldPartsList* Parts { get; private set; }

    /// <summary>この一覧を使う部品がなくなってから呼ぶ。何度呼んでもよい。</summary>
    public void Free()
    {
        ThreadSafety.AssertMainThread();
        if (asset != null)
        {
            if (asset->AtkTexture.IsTextureReady()) asset->AtkTexture.ReleaseTexture();
            asset->AtkTexture.KernelTexture = null;
            asset->AtkTexture.TextureType = 0;
            IMemorySpace.Free(asset);
            asset = null;
        }

        if (Parts != null)
        {
            if (Parts->Parts != null) IMemorySpace.Free(Parts->Parts);
            IMemorySpace.Free(Parts);
            Parts = null;
        }
    }

    private static T* AllocateZeroed<T>(int count) where T : unmanaged
    {
        var size = (nuint)(sizeof(T) * count);
        var memory = (T*)IMemorySpace.GetUISpace()->Malloc(size, 8);
        if (memory == null) throw new OutOfMemoryException($"Could not allocate {typeof(T).Name}");
        NativeMemory.Clear(memory, size);
        return memory;
    }
}
