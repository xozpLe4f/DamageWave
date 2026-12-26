using System;
using System.Numerics;
using Dalamud.Plugin.Services;
using Dalamud.Utility;
using DamageWave.Rendering;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace DamageWave;

/// <summary>ゲームの中の実際の位置を調べる。値を読むだけで、何も書き換えない。</summary>
internal sealed unsafe class GameScene(IGameGui gameGui) : IScene
{
    /// <summary>「対象なし」を表す番号。</summary>
    private const uint NoEntity = 0xE0000000;

    public bool TryLocate(Target target, out Vector3 feet)
    {
        feet = default;

        // 一覧はゲームの本体のスレッドが書き換えるので、それ以外からは読まない。
        if (target.EntityId is 0 or NoEntity || !ThreadSafety.IsMainThread) return false;

        var objects = GameObjectManager.Instance()->Objects.IndexSorted;
        if (target.Index >= objects.Length) return false;

        var found = objects[target.Index].Value;
        if (found == null || found->EntityId != target.EntityId) return false;

        feet = found->Position;
        return float.IsFinite(feet.X) && float.IsFinite(feet.Y) && float.IsFinite(feet.Z);
    }

    public int FindWindows(in ScreenRect screen, Span<ScreenRect> found) => GameUi.FindWindows(screen, found);

    public bool Project(Vector3 world, out Vector2 screen, out bool inView)
        => gameGui.WorldToScreen(world, out screen, out inView) && float.IsFinite(screen.X) && float.IsFinite(screen.Y);
}
