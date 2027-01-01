namespace DamageWave.Rendering;

/// <summary>文字の画像を1枚ずつ受け取って描く先。奥のものから順に渡される。</summary>
internal interface IGlyphSink
{
    /// <summary>spriteIndex は <see cref="GlyphSheet.Sprites"/> の番号。</summary>
    void Add(int spriteIndex, in Sprite sprite, in Placement place);

    /// <summary>技の名前を1つ描く。index は <see cref="NameSheet.Sprites"/> の番号。</summary>
    void AddName(int index, in Sprite sprite, in Placement place);
}
