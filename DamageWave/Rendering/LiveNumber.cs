using System;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace DamageWave.Rendering;

/// <summary>文字の番号の並び。10桁の数字、カンマ3つ、「!!」が入る長さ。</summary>
[InlineArray(LiveNumber.MaxLength)]
internal struct GlyphRow
{
    private byte first;
}

/// <summary>
/// 画像1枚を置く場所。TopLeft は画像の左上の角が来る位置で、Scale(倍率)も Angle(ラジアン、時計回りが正)も、その角を中心にする。
/// </summary>
internal readonly record struct Placement(Vector2 TopLeft, Vector2 Scale, float Alpha, float Angle = 0f)
{
    public byte AlphaByte => (byte)((Math.Clamp(Alpha, 0f, 1f) * 255f) + 0.5f);

    /// <summary>画像の左上から offset だけ離れた点が、画面のどこに来るか。</summary>
    public Vector2 Corner(Vector2 offset) => TopLeft + Turn(offset * Scale, Angle);

    public static Vector2 Turn(Vector2 value, float angle)
    {
        var (sin, cos) = MathF.SinCos(angle);
        return new Vector2((value.X * cos) - (value.Y * sin), (value.X * sin) + (value.Y * cos));
    }
}

/// <summary>画面に出ている数字1つ。使い回す配列に置くので、出すたびにメモリを確保しない。</summary>
internal struct LiveNumber
{
    public const int MaxLength = 15;

    /// <summary>叩きつけで拡大の中心になる、ベースラインからの高さ。数字の高さの真ん中にあたる。</summary>
    public const float Middle = 0.357f;

    /// <summary>横に走る光の線の、全長(数字の幅に対する比)と太さ(文字サイズに対する比)。</summary>
    public const float StreakLength = 1.9f;
    public const float StreakThickness = 0.36f;

    /// <summary>残像のいちばん濃いときの不透明度。</summary>
    private const float EchoAlpha = 0.95f;

    /// <summary>1文字ずつ広がる残像の、広がりと濃さ(数字全体で広がる残像に対する比)。隣の文字に重なりすぎないよう、控えめにする。</summary>
    private const float DigitEchoSpread = 0.75f;
    private const float DigitEchoAlpha = 0.85f;

    /// <summary>技の名前の文字の大きさ、数字との隙間、ベースラインを数字より上げる高さ(数字の文字サイズに対する比)。</summary>
    private const float NameScale = 0.90f;
    private const float NameGap = 0.30f;
    private const float NameRaise = 0.03f;

    public bool Active;
    public NumberKind Kind;
    public double StartMs;

    /// <summary>数字の左右中央とベースラインの交点(画面上のピクセル)。必ず整数にする。</summary>
    public Vector2 Position;

    /// <summary>今のフレームで描くかどうか。</summary>
    public bool Visible;

    /// <summary>true なら対象に追従する。false なら Position に出し続ける。</summary>
    public bool InWorld;

    public Target Target;

    /// <summary>対象の足元の、最後に分かった位置。対象が消えたあとも、ここで最後まで再生する。</summary>
    public Vector3 Feet;

    /// <summary>足元から頭までの高さ。出したときの値のまま変えない。</summary>
    public float Head;

    /// <summary>対象の画面座標から、揺れを除いた位置。</summary>
    public ScreenAnchor Anchor;

    /// <summary>他の数字との重なりを避けるためのずれ。最初に描くときに一度だけ決める。</summary>
    public Vector2 Offset;
    public bool Placed;

    /// <summary>書体。文字の間隔が決まるので、必ず画像の書体とそろえる。</summary>
    public NumberFace Face;

    /// <summary>叩きつけで飛ばす火花の数と、そのばらつきを決める番号。</summary>
    public int Sparks;
    public uint Seed;

    /// <summary>敵ごとの継続ダメージの合計か。同じ敵に次の分が来たら、新しい合計に替わる。</summary>
    public bool IsTotal;

    /// <summary>もう出ていた合計が増えたものか。</summary>
    public bool Continued;

    /// <summary>カウントアップを始める値。0 なら、値の15分の1から始める。</summary>
    public uint CountFrom;

    /// <summary>この時刻(再生速度を掛けない実時間)までは、動き終わっても消さずに止めておく。</summary>
    public double KeepUntilMs;

    /// <summary>動き終わったところで、時間を止めていた長さ。残像などのエフェクトは止めないので、動きの時刻だけから引く。</summary>
    public double HeldMs;

    /// <summary>数字の左に出す技の名前。なければ null。</summary>
    public string? Name;

    /// <summary>技の名前の幅。名前の文字の大きさに対する比。</summary>
    public float NameWidth;

    /// <summary>左右の中央からずらす長さ。カウントアップの途中で、まだ出していない「!」の場所を空けるのに使う。</summary>
    private float shift;
    private GlyphRow glyphs;
    private int digits;
    private int commas;
    private int bangs;
    private bool separated;

    /// <summary>あとに小さな「MP」が付くか。</summary>
    private bool marked;

    public uint Value { get; private set; }

    public int Length { get; private set; }

    /// <summary>左右の幅。文字サイズに対する比。</summary>
    public readonly float WidthRatio
    {
        get
        {
            var advance = FaceMetrics.Of(Face);
            return (digits * advance.Digit) + (bangs * advance.Bang) + (commas * advance.Comma) + (marked ? advance.Mp : 0f);
        }
    }

    /// <summary>技の名前が、数字の左へはみ出す長さ。数字の文字サイズに対する比。</summary>
    public readonly float NameReach => Name is null ? 0f : NameGap + (NameWidth * NameScale);

    /// <summary>技の名前の文字の大きさ(ピクセル)。</summary>
    public static float NamePx(NumberKind kind, in GlyphSizes sizes) => sizes.PxOf(kind) * NameScale;

    /// <summary>跳ねる高さと光まで含めた、数字と技の名前が描かれうる範囲。</summary>
    public readonly ScreenRect Bounds(GlyphSheet sheet, float bounce = 1f, SlamEffects effects = default)
    {
        var motion = MotionOn(sheet);
        var bounds = MovingBounds(sheet, motion, bounce, effects);
        if (Name is not null)
        {
            // 余白を2倍にして、位置を丸める分と、大きさを変えた直後に伸びる分も入れておく。
            var left = Position.X - (((WidthRatio / 2f) + NameReach) * sheet.Sizes.PxOf(Kind)) - (NamePainter.Margin * 2f);
            bounds = bounds with { Min = new Vector2(MathF.Min(bounds.Min.X, left), bounds.Min.Y) };
        }

        if (motion == MotionStyle.Slam || effects.Echo <= 0f) return bounds;

        // 広がりきった残像。1文字ずつ広がるときは、端の文字の分だけ外へ出る。
        var middle = Position - new Vector2(0f, Middle * sheet.Sizes.PxOf(Kind));
        var side = WidthRatio / 2f;
        var spread = EchoSpreadOf(motion, effects);
        var reach = (motion == MotionStyle.Count ? new Vector2(side + 0.3f, 0.8f) * spread : new Vector2(side + (0.7f * spread), 0.8f * spread)) * sheet.Sizes.PxOf(Kind);
        return bounds.Union(new ScreenRect(middle - reach, middle + reach));
    }

    private readonly ScreenRect MovingBounds(GlyphSheet sheet, MotionStyle motion, float bounce, in SlamEffects effects)
    {
        var px = sheet.Sizes.PxOf(Kind);
        if (motion == MotionStyle.Slam)
        {
            // いちばん大きいときの数字と強い光、伸びきった光の線、広がりきった残像、揺れが入る大きさ。
            var side = WidthRatio / 2f;
            var reach = new Vector2(MathF.Max((side * Motion.SlamStartScale) + 1.9f, side * StreakLength), 2.5f);
            if (effects.Echo > 0f) reach = Vector2.Max(reach, new Vector2(side + 0.3f, 0.8f) * effects.EchoSpread);
            reach += new Vector2(0.2f);
            if (Sparks > 0)
            {
                var flight = (Spark.Farthest * effects.SparkReach) + 0.5f;
                reach = Vector2.Max(reach, new Vector2(side + flight, flight));
            }
            var middle = Position - new Vector2(0f, Middle * px);
            return new ScreenRect(middle - (reach * px), middle + (reach * px));
        }

        if (motion == MotionStyle.Pop)
        {
            // 左へずれて、いちばん大きく出た文字と、その光の画像が余白ごと入る大きさ。
            var middle = Position - new Vector2(0f, Middle * px);
            var reach = new Vector2((WidthRatio / 2f) + 2.4f, 1.7f) * px;
            return new ScreenRect(middle - reach, middle + reach);
        }

        var half = (WidthRatio / 2f) + 0.5f;
        return new ScreenRect(
            Position - (new Vector2(half, 1.3f + (motion == MotionStyle.Count ? Motion.CountRise : NumberStyle.Of(Kind).Peak * bounce)) * px),
            Position + (new Vector2(half, 0.9f) * px));
    }

    /// <summary>画面上の決まった位置に出す数字。separated なら、3桁ごとにカンマを入れる。</summary>
    public static LiveNumber Create(NumberKind kind, uint value, int bangs, bool separated, Vector2 position, double startMs)
    {
        var number = new LiveNumber { Active = true, Visible = true, Kind = kind, Value = value, StartMs = startMs, Position = ScreenAnchor.Round(position), separated = separated };

        var digits = 1;
        for (var rest = value / 10; rest > 0; rest /= 10) digits++;
        number.digits = digits;
        number.commas = separated ? (digits - 1) / 3 : 0;

        // 右端の桁から左へ、3桁置くごとにカンマをはさむ。
        var at = digits + number.commas;
        bangs = Math.Clamp(bangs, 0, 2);
        number.bangs = bangs;
        number.marked = kind == NumberKind.MpHeal;
        number.Length = at + bangs + (number.marked ? 1 : 0);
        for (var i = 0; i < bangs; i++)
            number.glyphs[at + i] = GlyphRasterizer.BangGlyph;
        if (number.marked) number.glyphs[at + bangs] = GlyphRasterizer.MpGlyph;

        for (var i = 0; i < digits; i++)
        {
            if (separated && i > 0 && i % 3 == 0) number.glyphs[--at] = GlyphRasterizer.CommaGlyph;
            number.glyphs[--at] = (byte)(value % 10);
            value /= 10;
        }

        return number;
    }

    /// <summary>ゲーム内の対象に追従する数字。</summary>
    public static LiveNumber Create(NumberKind kind, uint value, int bangs, bool separated, Target target, Vector3 feet, float head, double startMs)
        => Create(kind, value, bangs, separated, default, startMs) with { Visible = false, InWorld = true, Target = target, Feet = feet, Head = head };

    /// <summary>その画像での、この数字の動き。0 は数え上げられないので、カウントアップの代わりに波打たせる。</summary>
    public readonly MotionStyle MotionOn(GlyphSheet sheet) => MotionIn(sheet.Motions);

    /// <summary>種類ごとの動きが motions のときの、この数字の動き。</summary>
    public readonly MotionStyle MotionIn(in KindMotions motions)
    {
        var motion = motions.Of(Kind);
        return motion == MotionStyle.Count && Value == 0 ? MotionStyle.Wave : motion;
    }

    /// <summary>出してから、すべての文字が消えるまでの時間。桁ごとに弾む動きだけは、文字の数で変わる。</summary>
    public readonly float LifeMs(in KindMotions motions) => motions.Of(Kind) == MotionStyle.Pop ? Motion.PopLifeMs(digits + bangs) : Motion.WaveLifeMs;

    /// <summary>残像がすべて消える時刻。止めていた分を引かない時間で測る。残像を出さないなら 0。</summary>
    public readonly float EchoEndMs(in KindMotions motions, in SlamEffects effects)
        => effects.Echo > 0f ? Motion.EchoFromMs(MotionIn(motions), digits + bangs - 1) + effects.EchoMs : 0f;

    /// <summary>残像が広がりきったときの倍率。</summary>
    private static float EchoSpreadOf(MotionStyle motion, in SlamEffects effects)
        => motion is MotionStyle.Slam or MotionStyle.Count ? effects.EchoSpread : 1f + ((effects.EchoSpread - 1f) * DigitEchoSpread);

    /// <summary>カウントアップの、その時点の値を並べた数字。「!」は値が揃ってから出すが、そのとき横へずれないよう、はじめから場所を空けておく。</summary>
    public readonly LiveNumber Counting(in CountPose pose)
        => Create(Kind, pose.Value, pose.Settled ? bangs : 0, separated, Position, StartMs) with { Face = Face, shift = pose.Settled ? 0f : -bangs * FaceMetrics.Of(Face).Bang / 2f };

    /// <summary>index 番目の文字の、<see cref="GlyphSheet.Sprites"/> での番号。</summary>
    public readonly int SpriteIndex(int index, GlyphLayer layer) => GlyphSheet.IndexOf(Kind, glyphs[index], layer);

    /// <summary>index 番目の文字を、どの画像でどこに描くか。描くものがなければ false。</summary>
    public readonly bool TryPlace(GlyphSheet sheet, int index, GlyphLayer layer, float ageMs, out Sprite sprite, out Vector2 topLeft, out float alpha, float bounce = 1f)
    {
        var (center, turn) = Slot(index);
        var pose = NumberStyle.Of(Kind).Pose(ageMs, turn, bounce, Continued);
        sprite = sheet.Get(Kind, glyphs[index], layer);
        alpha = layer is GlyphLayer.LandingGlow or GlyphLayer.LandingFlash ? pose.Alpha * Motion.LandingLight(ageMs, turn) : pose.Alpha;
        topLeft = default;
        if (sprite.IsEmpty || alpha <= 0f) return false;

        // 止まっているときににじまないよう、ピクセルの境目に合わせる。
        // Position を足す前に丸めるので、数字全体が動いても桁の間隔は変わらない。
        var px = sheet.Sizes.PxOf(Kind);
        topLeft = Position + new Vector2(MathF.Round(center * px), -pose.Height * px) + sprite.Offset;
        return true;
    }

    /// <summary><see cref="Counting"/> で並べた数字の、index 番目の文字を描く場所。描くものがなければ false。</summary>
    public readonly bool TryPlaceCount(GlyphSheet sheet, int index, GlyphLayer layer, in CountPose pose, out Sprite sprite, out Placement place)
    {
        place = default;
        sprite = sheet.Get(Kind, glyphs[index], layer);
        var alpha = layer is GlyphLayer.SettleGlow or GlyphLayer.SettleFlash ? pose.Alpha * pose.Light : pose.Alpha;
        if (sprite.IsEmpty || alpha <= 0f) return false;

        var px = sheet.Sizes.PxOf(Kind);
        var spot = new Vector2(MathF.Round((Slot(index).Center + shift) * px), -pose.Height * px);
        place = new Placement(Position + spot + sprite.Offset, Vector2.One, alpha);
        return true;
    }

    /// <summary>桁ごとに弾む数字の、index 番目の文字を描く場所。glow なら光、そうでなければ縁つきの本体。描くものがなければ false。</summary>
    public readonly bool TryPlacePop(GlyphSheet sheet, int index, bool glow, float ageMs, out GlyphLayer layer, out Sprite sprite, out Placement place)
    {
        place = default;
        var (center, turn) = Slot(index);
        var pose = Motion.Pop(ageMs, turn);
        layer = glow ? GlyphLayer.Glow : pose.Settled ? GlyphLayer.PopBody : GlyphLayer.PopLarge;
        sprite = sheet.Get(Kind, glyphs[index], layer);
        if (sprite.IsEmpty || pose.Alpha <= 0f) return false;

        // 行き先だけをピクセルの境目に合わせ、動いている途中は丸めない。
        // 揺れが終わって等倍の画像に替わるときも、位置が飛ばず、くっきり止まる。
        var px = sheet.Sizes.PxOf(Kind);
        var spot = new Vector2(MathF.Round(center * px), Middle * (pose.Scale.Y - 1f) * px);
        if (pose.Slide > 0f) spot.X -= PopOffset(index) * pose.Slide * px;
        var scale = pose.Scale / GlyphRasterizer.DetailOf(layer, px);
        place = new Placement(Position + spot + (sprite.Offset * scale), scale, pose.Alpha);
        return true;
    }

    /// <summary>
    /// 桁ごとに弾む動きで、index 番目の文字を、出た瞬間に左へずらす長さ(文字サイズに対する比)。
    /// 左どなりもまだ滑っている途中なので、その分を足して、間隔が書体ごとに決めた割合になるようにする。
    /// </summary>
    public readonly float PopOffset(int index)
    {
        var advance = FaceMetrics.Of(Face);
        var loose = 1f - advance.Tight;
        var left = Motion.PopSlide(Motion.PopStepMs);
        var offset = loose * advance.Digit / (1f - left);
        var before = Slot(0);
        for (var i = 1; i <= index; i++)
        {
            var slot = Slot(i);
            if (slot.Turn != before.Turn) offset = (loose * (slot.Center - before.Center)) + (offset * left);
            before = slot;
        }

        return offset;
    }

    /// <summary>動かない数字の、index 番目の文字。center は数字の真ん中、zoom は画像に掛ける倍率。描くものがなければ false。</summary>
    public readonly bool TryPlaceStill(GlyphSheet sheet, int index, GlyphLayer layer, Vector2 center, float zoom, out Sprite sprite, out Placement place)
    {
        place = default;
        sprite = sheet.Get(Kind, glyphs[index], layer);
        if (sprite.IsEmpty) return false;

        var spot = ScreenAnchor.Round(center + (new Vector2(Slot(index).Center, Middle) * sheet.Sizes.PxOf(Kind) * zoom));
        place = new Placement(spot + (sprite.Offset * zoom), new Vector2(zoom), 1f);
        return true;
    }

    /// <summary>
    /// 数字の左に出す技の名前。数字と違って跳ねず、数字と一緒に消える。まだ画像がないときなど、描くものがなければ false。
    /// ageMs は、止めていた分を引いた時間。
    /// </summary>
    public readonly bool TryPlaceName(NameSheet names, in GlyphSizes sizes, float ageMs, out int index, out Sprite sprite, out Placement place)
    {
        (index, sprite, place) = (-1, default, default);
        if (Name is null || !names.Places.TryGetValue(Name, out index)) return false;
        var alpha = Motion.NameAlpha(ageMs);
        if (alpha <= 0f) return false;

        // 大きさを変えた直後だけは、前の大きさの画像を伸び縮みさせる。
        var px = sizes.PxOf(Kind);
        var zoom = NamePx(Kind, sizes) / names.Px;
        sprite = names.Sprites[index];
        var left = MathF.Round(Position.X - (WidthRatio * px / 2f) - MathF.Round(NameGap * px) - (NameWidth * NameScale * px));
        place = new Placement(new Vector2(left, Position.Y - MathF.Round(NameRaise * px)) + (sprite.Offset * zoom), new Vector2(zoom), alpha);
        return true;
    }

    /// <summary>叩きつけている数字の、index 番目の文字を描く場所。描くものがなければ false。</summary>
    public readonly bool TryPlaceSlam(GlyphSheet sheet, int index, GlyphLayer layer, in SlamPose pose, out Sprite sprite, out Placement place)
    {
        place = default;
        sprite = sheet.Get(Kind, glyphs[index], layer);
        var alpha = pose.Alpha * layer switch
        {
            GlyphLayer.SlamStrong => pose.Strong,
            GlyphLayer.SlamFlash => pose.Flash,
            _ => 1f,
        };
        if (sprite.IsEmpty || alpha <= 0f) return false;

        var px = sheet.Sizes.PxOf(Kind);
        var (center, _) = Slot(index);
        if (layer is GlyphLayer.Glow or GlyphLayer.Body)
        {
            // 落ち着いたあとは、波打つ数字と同じく、ピクセルの境目に合わせてくっきり描く。
            place = new Placement(Position + new Vector2(MathF.Round(center * px), 0f) + sprite.Offset, Vector2.One, alpha);
            return true;
        }

        place = Enlarged(sprite, center * pose.Scale, pose.Scale, pose.Shake, GlyphRasterizer.DetailOf(layer, px), px, alpha);
        return true;
    }

    /// <summary>数字の高さの真ん中を中心に、zoom 倍にした文字の場所。x は、その文字の中央の、数字の中央からの距離。</summary>
    private readonly Placement Enlarged(in Sprite sprite, float x, float zoom, Vector2 shake, float detail, float px, float alpha)
    {
        var spot = new Vector2(x, Middle * (zoom - 1f)) + shake;
        var scale = zoom / detail;
        return new Placement(Position + (spot * px) + (sprite.Offset * scale), new Vector2(scale), alpha);
    }

    /// <summary>
    /// 残像の、index 番目の文字。ageMs は、止めていた分を引かない時間。pose は叩きつけの揺れで、ほかの動きでは空でよい。
    /// 1文字ずつ広がる動きでは、文字ごとに違う時刻に出て消える。描くものがなければ false。
    /// </summary>
    public readonly bool TryPlaceEcho(GlyphSheet sheet, int index, float ageMs, in SlamPose pose, in SlamEffects effects, out Sprite sprite, out Placement place)
    {
        place = default;
        sprite = sheet.Get(Kind, glyphs[index], GlyphLayer.SlamEcho);
        if (sprite.IsEmpty || effects.Echo <= 0f) return false;

        var motion = MotionOn(sheet);
        var whole = motion is MotionStyle.Slam or MotionStyle.Count;
        var (center, turn) = Slot(index);
        var (strength, step) = Motion.Echo(ageMs, effects.EchoMs, Motion.EchoFromMs(motion, turn));
        var alpha = EchoAlpha * effects.Echo * strength * (whole ? 1f : DigitEchoAlpha);
        if (alpha <= 0f) return false;

        // 数字全体で広がるときは数字の中央から、1文字ずつのときはその文字の中央から広がる。
        var px = sheet.Sizes.PxOf(Kind);
        var zoom = float.Lerp(1f, EchoSpreadOf(motion, effects), step);
        place = Enlarged(sprite, whole ? center * zoom : center, zoom, pose.Shake, GlyphRasterizer.DetailOf(GlyphLayer.SlamEcho, px), px, alpha);
        return true;
    }

    /// <summary>左から右へ走る光の、index 番目の文字。描くものがなければ false。</summary>
    public readonly bool TryPlaceShine(GlyphSheet sheet, int index, GlyphLayer layer, float ageMs, in SlamPose pose, in SlamEffects effects, out Sprite sprite, out Placement place)
    {
        place = default;
        sprite = sheet.Get(Kind, glyphs[index], layer);
        var (center, turn) = Slot(index);
        var alpha = Motion.ShineLight(ageMs, turn) * effects.Shine * pose.Alpha;
        if (sprite.IsEmpty || alpha <= 0f) return false;

        // 走り出すのは大きさが落ち着いたあとなので、本体と同じ場所に重ねる。
        place = new Placement(Position + new Vector2(MathF.Round(center * sheet.Sizes.PxOf(Kind)), 0f) + sprite.Offset, Vector2.One, alpha);
        return true;
    }

    /// <summary>叩きつけの火花の、index 番目の1本。揺れには合わせない。glow は、にじむ光を付けるか。behind は、数字の後ろに描く分か。描くものがなければ false。</summary>
    public readonly bool TryPlaceSpark(GlyphSheet sheet, int index, float ageMs, bool glow, bool behind, in SlamEffects effects, out int spriteIndex, out Sprite sprite, out Placement place)
    {
        place = default;
        sprite = default;
        spriteIndex = 0;
        if (!Spark.TryPose(index, effects, Sparks, WidthRatio, Seed, ageMs, out var spark) || spark.Behind != behind) return false;

        spriteIndex = GlyphSheet.SparkIndex(Kind, spark.Look, plain: !glow);
        sprite = sheet.Sprites[spriteIndex];
        if (sprite.IsEmpty) return false;

        var px = sheet.Sizes.PxOf(Kind);
        var shape = SparkShape.Of(spark.Look);
        var inner = sprite.Size - new Vector2(2f);
        var scale = new Vector2(shape.Width, shape.Half * 2f) * px / inner * spark.Size;

        // 画像の中の先端(余白の1ピクセル内側から測った位置)を、飛んでいる先端に合わせる。
        var tip = new Vector2(1f + ((shape.Tail + shape.Length) / shape.Width * inner.X), sprite.Size.Y / 2f);
        var angle = MathF.Atan2(spark.Direction.Y, spark.Direction.X);
        var at = Position + ((new Vector2(0f, -Middle) + spark.Tip) * px);
        place = new Placement(at - Placement.Turn(tip * scale, angle), scale, spark.Alpha, angle);
        return true;
    }

    /// <summary>叩きつけたときに横へ走る光の線。描くものがなければ false。</summary>
    public readonly bool TryPlaceStreak(GlyphSheet sheet, in SlamPose pose, out Sprite sprite, out Placement place)
    {
        place = default;
        sprite = sheet.Streak(Kind);
        if (sprite.IsEmpty || pose.Streak <= 0f) return false;

        var px = sheet.Sizes.PxOf(Kind);
        var size = new Vector2(WidthRatio * StreakLength, StreakThickness) * pose.StreakScale * px;
        var scale = size / (sprite.Size - new Vector2(2f));
        var middle = Position + ((new Vector2(0f, -Middle) + pose.Shake) * px);
        place = new Placement(middle - (sprite.Size * scale / 2f), scale, pose.Streak);
        return true;
    }

    /// <summary>
    /// index 番目の文字枠の中央(数字全体の中央からの距離。文字サイズに対する比)と、跳ねる順番。
    /// カンマは左の桁と一緒に跳ねるので、カンマを入れても、桁が跳ねる速さは変わらない。
    /// </summary>
    private readonly (float Center, int Turn) Slot(int index)
    {
        var advance = FaceMetrics.Of(Face);
        var left = -WidthRatio / 2f;
        var body = digits + commas;
        if (index >= body)
        {
            var bang = index - body;
            if (bang == bangs)
            {
                var from = left + (digits * advance.Digit) + (commas * advance.Comma) + (bangs * advance.Bang);
                return (from + ((advance.Mp + FaceMetrics.MpGap) / 2f), digits + bangs);
            }

            return (left + (digits * advance.Digit) + (commas * advance.Comma) + ((bang + 0.5f) * advance.Bang), digits + bang);
        }

        // カンマより前にある、1〜3桁のかたまり。カンマがなければ全部の桁。
        var lead = digits - (commas * 3);
        if (index < lead) return (left + ((index + 0.5f) * advance.Digit), index);

        // そのあとは「カンマと3桁」の4文字ずつの繰り返し。
        var (group, place) = Math.DivRem(index - lead, 4);
        var before = lead + (group * 3);
        if (place == 0) return (left + (before * advance.Digit) + ((group + 0.5f) * advance.Comma), before - 1);

        var digit = before + place - 1;
        return (left + ((digit + 0.5f) * advance.Digit) + ((group + 1) * advance.Comma), digit);
    }
}
