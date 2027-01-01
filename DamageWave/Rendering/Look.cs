namespace DamageWave.Rendering;

/// <summary>
/// 設定で変えられる見た目。Face は数字の書体。Speed と Bounce は、仕様書の動きを1とした倍率。
/// Landing は着地した桁を光らせる種類、Settle はカウントアップの値が揃ったときに光らせる種類、Motions は種類ごとの動き、Effects は叩きつけに足す、種類ごとのエフェクト。Commas は3桁ごとのカンマ。EnemyRaise は、敵の上に出る数字の高さの調整(0 が頭の上、-1 が足元)。
/// Linger は、動き終わった数字を余分に残す秒数。Totals なら、継続ダメージを敵ごとに足していき、合計を出し続ける。
/// Names なら、自分が受けたダメージの左に、技の名前を出す。
/// </summary>
internal readonly record struct Look(NumberFace Face, GlyphSizes Sizes, float Speed, float Bounce, float EnemyRaise, bool Glow, KindSwitches Landing, KindSwitches Settle, KindMotions Motions, KindEffects Effects, bool Marks, bool Commas, int Limit, bool UnderUi, Palette Palette, bool Totals = false, float Linger = 0f, bool Names = false);
