namespace DamageWave.Rendering;

/// <summary>
/// 設定で変えられる見た目。Speed と Bounce は、仕様書の動きを1とした倍率。
/// EnemyRaise は、敵の上に出る数字の高さの調整(0 が頭の上、-1 が足元)。
/// </summary>
internal readonly record struct Look(float BasePx, float Speed, float Bounce, float EnemyRaise, bool Glow, bool Marks, int Limit, bool UnderUi, Palette Palette);
