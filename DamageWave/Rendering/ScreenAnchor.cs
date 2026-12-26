using System;
using System.Globalization;
using System.Numerics;

namespace DamageWave.Rendering;

/// <summary>
/// ゲーム内の位置から求めた画面座標を、数字の基準の位置にする。
/// 画面座標はカメラが止まっていてもわずかに揺れるので、そのまま使うと数字が震えて見える。
/// 細かい揺れでは動かさず、カメラや対象が本当に動いたときだけ、ピクセル単位で追いかける。
/// </summary>
internal struct ScreenAnchor
{
    /// <summary>この距離(ピクセル)以上離れたら、遅れずに追いかける。</summary>
    private const float FollowDistance = 4f;

    /// <summary>この距離(ピクセル)までのずれは、揺れとみなして動かさない。</summary>
    private const float Tolerance = 1.1f;

    private bool started;
    private Vector2 smooth;
    private Vector2 last;

    /// <summary>ピクセルの境目に合わせた位置。</summary>
    public Vector2 Pixel { get; private set; }

    /// <summary>直前のフレームから、元の画面座標が動いた距離(ピクセル)。</summary>
    public float RawStep { get; private set; }

    /// <summary>新しい画面座標を渡す。基準の位置が動いたら true。</summary>
    public bool Follow(Vector2 raw)
    {
        if (!started)
        {
            started = true;
            smooth = last = raw;
            Pixel = Round(raw);
            return false;
        }

        RawStep = Vector2.Distance(raw, last);
        last = raw;

        var distance = Vector2.Distance(raw, smooth);
        smooth = Vector2.Lerp(smooth, raw, Math.Min(1f, distance / FollowDistance));

        var next = new Vector2(Step(Pixel.X, smooth.X), Step(Pixel.Y, smooth.Y));
        if (next == Pixel) return false;
        Pixel = next;
        return true;
    }

    public static Vector2 Round(Vector2 position) => new(MathF.Round(position.X), MathF.Round(position.Y));

    private static float Step(float pixel, float target) => MathF.Abs(target - pixel) > Tolerance ? MathF.Round(target) : pixel;
}

/// <summary>画面座標の揺れの大きさ。震えて見えるときの調査に使う。</summary>
internal struct WobbleStats
{
    private int frames;
    private int moves;
    private double sum;
    private float max;

    public void Add(in ScreenAnchor anchor, bool moved)
    {
        frames++;
        sum += anchor.RawStep;
        max = Math.Max(max, anchor.RawStep);
        if (moved) moves++;
    }

    public override readonly string ToString()
        => string.Create(CultureInfo.InvariantCulture, $"frames={frames} rawStepMean={(frames > 0 ? sum / frames : 0):0.000}px rawStepMax={max:0.00}px moves={moves}");
}
