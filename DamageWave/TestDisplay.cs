using System;
using System.Numerics;
using DamageWave.Rendering;

namespace DamageWave;

internal enum TestMode
{
    Off,

    /// <summary><see cref="TestDisplay.Kind"/> の1種類だけ。</summary>
    Single,
    All,
}

/// <summary>戦闘をせずに見た目を確認するための、決まった数字の繰り返し。</summary>
internal sealed class TestDisplay(NumberRenderer renderer)
{
    private const double LoopMs = 2100;

    /// <summary>全種類を出すときの並び。回復は、2つ目をクリティカルにする。</summary>
    private static readonly NumberKind[] AllKinds =
    [
        NumberKind.Normal, NumberKind.Direct, NumberKind.Critical, NumberKind.CriticalDirect, NumberKind.Heal,
        NumberKind.Heal, NumberKind.Taken, NumberKind.DamageOverTime, NumberKind.Other, NumberKind.Ally, NumberKind.MpHeal,
    ];

    private double nextMs;

    public TestMode Mode { get; private set; }

    /// <summary>1種類だけ出すときの種類。出している途中に変えると、次の回から変わる。</summary>
    public NumberKind Kind { get; set; } = NumberKind.Normal;

    /// <summary>同じ出し方をもう一度選ぶと止まる。</summary>
    public void Toggle(TestMode mode)
    {
        Mode = Mode == mode ? TestMode.Off : mode;
        nextMs = 0;
        renderer.Clear();
    }

    public void Stop()
    {
        if (Mode != TestMode.Off) Toggle(Mode);
    }

    public void Update(Vector2 screenPosition, Vector2 screenSize)
    {
        // 繰り返しの間隔にも再生速度が効くので、遅くしても前の数字と重ならない。
        var nowMs = renderer.AnimationMs;
        if (Mode == TestMode.Off || !renderer.Ready || nowMs < nextMs) return;
        nextMs = nowMs + LoopMs + renderer.LingerMs;

        var center = screenPosition + (screenSize * new Vector2(0.5f, 0.4f));
        if (Mode == TestMode.Single)
        {
            var (value, bangs) = SampleNumbers.Of(Kind, renderer.Motions);
            renderer.Spawn(Kind, value, bangs, center, SampleNumbers.ActionName);
            return;
        }

        // 種類ごとに大きくした分だけ間隔を広げる。ただし、画面からはみ出すほどには広げない。
        var sizes = renderer.Sizes;
        var spread = MathF.Max(MathF.Max(1f, sizes.Normal), MathF.Max(sizes.Direct, MathF.Max(sizes.Critical, sizes.CriticalDirect)));
        var step = new Vector2(9f, 2.4f) * sizes.Base;
        step = Vector2.Max(step, Vector2.Min(step * spread, screenSize * new Vector2(0.5f, 0.18f)));

        for (var i = 0; i < AllKinds.Length; i++)
        {
            var kind = AllKinds[i];
            var (value, bangs) = i > 0 && AllKinds[i - 1] == kind ? (37020u, 1) : SampleNumbers.Of(kind, renderer.Motions);
            var column = (i % 2) - 0.5f;
            var row = (i / 2) - 2f;
            renderer.Spawn(kind, value, bangs, center + (new Vector2(column, row) * step), SampleNumbers.ActionName);
        }
    }
}
