namespace DamageWave.Rendering;

/// <summary>
/// 再生速度を掛けた時計。経過時間に速度を掛けて足していくので、
/// 途中で速度を変えても、出ている数字の動きが飛ばない。
/// </summary>
internal struct AnimationClock
{
    private double lastRealMs;
    private bool started;

    public double Ms { get; private set; }

    public void Advance(double realMs, float speed)
    {
        if (started && realMs > lastRealMs) Ms += (realMs - lastRealMs) * speed;
        lastRealMs = realMs;
        started = true;
    }
}
