using System.Numerics;
using DamageWave.Rendering;

namespace DamageWave;

internal enum TestMode
{
    Off,
    Single,
    All,
}

/// <summary>戦闘をせずに見た目を確認するための、決まった数字の繰り返し。</summary>
internal sealed class TestDisplay(NumberRenderer renderer)
{
    private const double LoopMs = 2100;

    private static readonly (NumberKind Kind, uint Value, int Bangs)[] Samples =
    [
        (NumberKind.Normal, 48207, 0),
        (NumberKind.Direct, 60482, 0),
        (NumberKind.Critical, 76315, 1),
        (NumberKind.CriticalDirect, 152092, 2),
        (NumberKind.Heal, 24680, 0),
        (NumberKind.Heal, 37020, 1),
        (NumberKind.Taken, 38417, 0),
        (NumberKind.DamageOverTime, 8203, 0),
        (NumberKind.Other, 64105, 0),
        (NumberKind.Ally, 29350, 0),
    ];

    private double nextMs;

    public TestMode Mode { get; private set; }

    /// <summary>同じ種類をもう一度選ぶと止まる。</summary>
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
        nextMs = nowMs + LoopMs;

        var center = screenPosition + (screenSize * new Vector2(0.5f, 0.4f));
        if (Mode == TestMode.Single)
        {
            var (kind, value, bangs) = Samples[0];
            renderer.Spawn(kind, value, bangs, center);
            return;
        }

        for (var i = 0; i < Samples.Length; i++)
        {
            var (kind, value, bangs) = Samples[i];
            var column = (i % 2) - 0.5f;
            var row = (i / 2) - 2f;
            renderer.Spawn(kind, value, bangs, center + (new Vector2(column * 9f, row * 2.4f) * renderer.BasePx));
        }
    }
}
