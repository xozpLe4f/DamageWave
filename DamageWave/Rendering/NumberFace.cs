namespace DamageWave.Rendering;

/// <summary>数字の書体。番号で保存されるので、並びを変えない。</summary>
public enum NumberFace
{
    /// <summary>角ばった文字(Zen Dots)。</summary>
    Angular,

    /// <summary>丸文字(Maru Damage)。</summary>
    Round,
}

/// <summary>書体ごとの、1文字分の横幅。文字サイズに対する比。</summary>
internal readonly record struct FaceMetrics(float Digit, float Bang, float Comma)
{
    private static readonly FaceMetrics Angular = new(1.07f, 0.50f, 0.42f);
    private static readonly FaceMetrics Round = new(0.66f, 0.31f, 0.28f);

    public static FaceMetrics Of(NumberFace face) => face == NumberFace.Round ? Round : Angular;

    /// <summary>書体のファイルの名前。Assets フォルダに入っている。</summary>
    public static string FileOf(NumberFace face) => face == NumberFace.Round ? "MaruDamage-Regular.ttf" : "ZenDots-Regular.ttf";
}
