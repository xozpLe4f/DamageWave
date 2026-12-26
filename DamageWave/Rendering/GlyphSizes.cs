namespace DamageWave.Rendering;

/// <summary>
/// 文字の大きさ。Base は基準の大きさ(ピクセル)で、ほかの4つは、自分の攻撃の種類ごとにそれへ掛ける倍率。
/// 文字の画像はこの大きさで作るので、並べるときも必ず同じものを使う。
/// Even なら、どの種類も Base の大きさにそろえる。設定画面の見本に使う。
/// </summary>
internal readonly record struct GlyphSizes(float Base, float Normal = 1f, float Direct = 1f, float Critical = 1f, float CriticalDirect = 1f, bool Even = false)
{
    /// <summary>種類ごとに選ばれた倍率。選べない種類は、いつも 1。</summary>
    public float ScaleOf(NumberKind kind) => kind switch
    {
        NumberKind.Normal => Normal,
        NumberKind.Direct => Direct,
        NumberKind.Critical => Critical,
        NumberKind.CriticalDirect => CriticalDirect,
        _ => 1f,
    };

    /// <summary>その種類の文字の大きさ(ピクセル)。</summary>
    public float PxOf(NumberKind kind) => Even ? Base : Base * NumberStyle.Of(kind).SizeRatio * ScaleOf(kind);
}
