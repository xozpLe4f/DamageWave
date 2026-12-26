using System;
using System.Numerics;

namespace DamageWave.Rendering;

/// <summary>数字を追従させる対象。Index はゲームの一覧の中の場所で、EntityId はそこにまだ同じ相手がいるかの確認に使う。</summary>
internal readonly record struct Target(uint EntityId, ushort Index);

/// <summary>ゲーム内の位置を調べる窓口。ゲームなしでも配置を検証できるように分けてある。</summary>
internal interface IScene
{
    /// <summary>対象の足元の今の位置。もういなければ false。</summary>
    bool TryLocate(Target target, out Vector3 feet);

    /// <summary>画面座標に変換する。カメラの後ろなら false。</summary>
    bool Project(Vector3 world, out Vector2 screen, out bool inView);

    /// <summary>数字より手前に見せる窓の場所を集め、見つけた数を返す。</summary>
    int FindWindows(in ScreenRect screen, Span<ScreenRect> found);
}
