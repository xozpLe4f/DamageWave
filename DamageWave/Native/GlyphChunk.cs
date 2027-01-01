using System;
using System.Numerics;
using Dalamud.Game.NativeUi;
using Dalamud.Game.NativeWrapper;
using Dalamud.Utility;
using DamageWave.Rendering;
using FFXIVClientStructs.FFXIV.Client.System.Memory;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace DamageWave.Native;

/// <summary>
/// 文字の画像の部品をまとめて持つ入れ物。先頭から順に使い、残りは隠しておく。
/// 作る、動かす、消すは、すべてゲームの本体のスレッドで行う。
/// ゲームの画面が閉じるときは Dalamud が先に PerformDetach を呼ぶので、ゲームに部品を消されることはない。
/// </summary>
internal sealed unsafe class GlyphChunk : IOverlayNode
{
    /// <summary>画像を枠に合わせて伸ばさず、そのままの大きさで描く。大きさを変えるときは、部品の拡大率を使う。</summary>
    private const byte WrapTile = 1;

    /// <summary>部品の見た目を変えたので、描き直してほしいという印。</summary>
    private const uint Dirty = 0x1;

    private readonly nint[] images;
    private readonly int[] sprites;
    private readonly Vector2[] scales;
    private readonly float[] angles;
    private readonly Action<GlyphChunk> onUpdate;
    private AtkResNode* container;
    private int shown;

    /// <summary>id から id + size までを、部品の番号に使う。size は、入れておく部品の数。</summary>
    public GlyphChunk(GlyphBank bank, uint id, int size, Action<GlyphChunk> onUpdate)
    {
        ThreadSafety.AssertMainThread();
        this.onUpdate = onUpdate;
        (images, sprites, scales, angles) = (new nint[size], new int[size], new Vector2[size], new float[size]);
        try
        {
            container = Create<AtkResNode>(NodeType.Res, id);
            for (var i = 0; i < size; i++)
            {
                // 先に加えたものほど奥になる。
                var image = Create<AtkImageNode>(NodeType.Image, id + 1 + (uint)i);
                images[i] = (nint)image;
                scales[i] = Vector2.One;
                image->WrapMode = WrapTile;
                image->Flags = 0;
                ((AtkResNode*)image)->ToggleVisibility(false);
                NodeTree.Append(container, (AtkResNode*)image);
            }

            Use(bank);
        }
        catch
        {
            Free();
            throw;
        }
    }

    public int Size => images.Length;

    public nint NodePointer => (nint)container;

    /// <summary>ゲームの画面につながっているか。</summary>
    public bool Linked => container != null && container->ParentNode != null;

    /// <summary>切り出しの一覧を差し替える。</summary>
    public void Use(GlyphBank bank)
    {
        for (var i = 0; i < Size; i++)
        {
            // 新しい一覧のほうが短いこともあるので、必ずある番号に戻しておく。
            ((AtkImageNode*)images[i])->PartId = 0;
            ((AtkImageNode*)images[i])->PartsList = bank.Parts;
            sprites[i] = -1;
        }
    }

    public void PerformAttach(AtkUnitBasePtr atkUnitBase)
    {
        var unit = (AtkUnitBase*)atkUnitBase.Address;
        if (container == null || unit == null || unit->RootNode == null) return;

        // 二重につなぐと、つながりが輪になってゲームが固まる。
        NodeTree.Remove(container);
        NodeTree.Append(unit->RootNode, container);
    }

    public void PerformDetach(AtkUnitBasePtr atkUnitBase)
    {
        if (container != null) NodeTree.Remove(container);
    }

    public void Update() => onUpdate(this);

    /// <summary>親の位置と拡大率を打ち消し、中の画像を画面のピクセルでそのまま置けるようにする。</summary>
    public void Align()
    {
        if (!Linked) return;
        var root = container->ParentNode;
        var scaleX = root->ScaleX > 0f ? root->ScaleX : 1f;
        var scaleY = root->ScaleY > 0f ? root->ScaleY : 1f;
        container->SetScale(1f / scaleX, 1f / scaleY);
        container->SetPositionFloat(-root->ScreenX / scaleX, -root->ScreenY / scaleY);
    }

    /// <summary>index 番目の部品を使う。必ず 0 から順に呼ぶ。</summary>
    public void Set(int index, int spriteIndex, in Sprite sprite, in Placement place)
    {
        var node = (AtkResNode*)images[index];
        if (sprites[index] != spriteIndex)
        {
            sprites[index] = spriteIndex;
            ((AtkImageNode*)node)->PartId = (ushort)spriteIndex;
            node->SetWidth((ushort)sprite.Size.X);
            node->SetHeight((ushort)sprite.Size.Y);
            node->DrawFlags |= Dirty;
        }

        // 拡大と回転の中心は、部品の左上の角。
        if (scales[index] != place.Scale)
        {
            scales[index] = place.Scale;
            node->SetScale(place.Scale.X, place.Scale.Y);
        }

        if (angles[index] != place.Angle)
        {
            angles[index] = place.Angle;
            node->SetRotation(place.Angle);
        }

        node->SetPositionFloat(place.TopLeft.X, place.TopLeft.Y);
        node->SetAlpha(place.AlphaByte);
        if (index < shown) return;
        node->ToggleVisibility(true);
        shown = index + 1;
    }

    /// <summary>count 番目から後ろを隠す。</summary>
    public void HideFrom(int count)
    {
        for (var i = Math.Max(0, count); i < shown; i++) ((AtkResNode*)images[i])->ToggleVisibility(false);
        shown = Math.Min(shown, Math.Max(0, count));
    }

    /// <summary>ゲームの画面から外したあとに呼ぶ。何度呼んでもよい。</summary>
    public void Free()
    {
        ThreadSafety.AssertMainThread();
        shown = 0;
        for (var i = 0; i < Size; i++)
        {
            var image = (AtkImageNode*)images[i];
            images[i] = 0;
            if (image == null) continue;

            // 切り出しの一覧は共用なので、画像と一緒に消されないよう先に外す。
            image->PartsList = null;
            NodeTree.Remove((AtkResNode*)image);
            ((AtkResNode*)image)->Destroy(true);
        }

        if (container == null) return;
        var last = container;
        container = null;
        NodeTree.Remove(last);
        last->Destroy(true);
    }

    private static T* Create<T>(NodeType type, uint id) where T : unmanaged, ICreatable<T>
    {
        var created = IMemorySpace.GetUISpace()->Create<T>();
        if (created == null) throw new OutOfMemoryException($"Could not create a {type} node");

        var node = (AtkResNode*)created;
        node->Type = type;
        node->NodeId = id;
        node->NodeFlags = NodeFlags.AnchorLeft | NodeFlags.AnchorTop | NodeFlags.Visible | NodeFlags.Enabled;
        return created;
    }
}
