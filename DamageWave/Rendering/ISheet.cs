namespace DamageWave.Rendering;

/// <summary>たくさんの画像を1枚に並べたもの。Pixels は R, G, B, A の順で、アルファは乗算しない。</summary>
internal interface ISheet
{
    int Width { get; }

    int Height { get; }

    byte[] Pixels { get; }

    Sprite[] Sprites { get; }

    /// <summary>index 番目の画像が、どこにあるか(ピクセル)。</summary>
    (int X, int Y, int Width, int Height) PixelArea(int index);
}
