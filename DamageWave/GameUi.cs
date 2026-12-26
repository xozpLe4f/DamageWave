using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Utility;
using DamageWave.Rendering;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace DamageWave;

/// <summary>ゲームのUIの部品1つ。Used が true のものだけ、数字より手前に見せる。</summary>
internal readonly record struct UiPart(string Name, uint Layer, int Order, bool IsWindow, bool Used, ScreenRect Rect);

/// <summary>
/// ゲームの画面に開いている窓の場所を調べる。値を読むだけで、何も書き換えない。
/// 数字より手前に見せるのは、キャラクター画面や所持品のような窓だけにする。
/// ゲームは画面の透明度の欄に、UIだけでなく武器の攻撃のエフェクトも書き込む。
/// 窓でない部品には、画面の中央まで広がる透明な枠を持つものがあり、
/// それを手前に見せると、エフェクトまで数字の上に重なって数字が読めなくなる。
/// </summary>
internal static unsafe class GameUi
{
    public static int FindWindows(in ScreenRect screen, Span<ScreenRect> found)
    {
        if (!ThreadSafety.IsMainThread) return 0;
        var manager = RaptureAtkUnitManager.Instance();
        if (manager == null) return 0;

        var count = 0;
        ref var units = ref manager->AllLoadedUnitsList;
        var total = Math.Min(units.Count, units.Entries.Length);
        for (var i = 0; i < total && count < found.Length; i++)
        {
            if (TryMeasureWindow(units.Entries[i].Value, screen, out var rect)) found[count++] = rect;
        }

        return count;
    }

    /// <summary>UIの部品が、重なりの何番目の層にあるか。小さいほど下。開いていなければ null。</summary>
    public static int? LayerOf(string name)
    {
        if (!ThreadSafety.IsMainThread) return null;
        var manager = RaptureAtkUnitManager.Instance();
        if (manager == null) return null;

        var layers = manager->DepthLayers;
        for (var layer = 0; layer < layers.Length; layer++)
        {
            ref var units = ref layers[layer];
            var total = Math.Min(units.Count, units.Entries.Length);
            for (var i = 0; i < total; i++)
            {
                var unit = units.Entries[i].Value;
                if (unit != null && unit->NameString == name) return layer;
            }
        }

        return null;
    }

    /// <summary>窓でないものも含めた、確認用の一覧。</summary>
    public static List<UiPart> Describe(in ScreenRect screen)
    {
        var parts = new List<UiPart>();
        if (!ThreadSafety.IsMainThread) return parts;
        var manager = RaptureAtkUnitManager.Instance();
        if (manager == null) return parts;

        ref var units = ref manager->AllLoadedUnitsList;
        var total = Math.Min(units.Count, units.Entries.Length);
        for (var i = 0; i < total; i++)
        {
            var unit = units.Entries[i].Value;
            if (unit == null || !unit->IsVisible || unit->RootNode == null) continue;

            var used = TryMeasureWindow(unit, screen, out var rect);
            if (!used) rect = Measure(unit->RootNode, unit->RootNode->ScaleX, unit->RootNode->ScaleY, screen);
            parts.Add(new UiPart(unit->NameString, unit->DepthLayer, unit->DrawOrderIndex, unit->WindowNode != null, used, rect));
        }

        return parts;
    }

    /// <summary>開いていて、枠が見えている窓なら、その枠の場所を返す。</summary>
    private static bool TryMeasureWindow(AtkUnitBase* unit, in ScreenRect screen, out ScreenRect rect)
    {
        rect = default;
        if (unit == null || !unit->IsVisible || unit->RootNode == null || unit->WindowNode == null) return false;

        var root = unit->RootNode;
        var frame = (AtkResNode*)unit->WindowNode;
        if (!root->IsVisible() || root->Color.A == 0 || !frame->IsVisible() || frame->Color.A == 0) return false;

        rect = Measure(frame, root->ScaleX * frame->ScaleX, root->ScaleY * frame->ScaleY, screen);
        return !rect.IsEmpty;
    }

    private static ScreenRect Measure(AtkResNode* node, float scaleX, float scaleY, in ScreenRect screen)
    {
        var min = screen.Min + new Vector2(node->ScreenX, node->ScreenY);
        var max = min + new Vector2(node->Width * scaleX, node->Height * scaleY);
        return float.IsFinite(min.X) && float.IsFinite(min.Y) && float.IsFinite(max.X) && float.IsFinite(max.Y)
            ? new ScreenRect(min, max).Intersect(screen)
            : default;
    }
}
