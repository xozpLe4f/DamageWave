using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace DamageWave.Rendering;

/// <summary>
/// 画像の中の1文字。Offset は、文字枠の中央とベースラインの交点から画像の左上までの距離(ピクセル)。
/// </summary>
internal readonly record struct Sprite(Vector2 Offset, Vector2 Size, Vector2 UvMin, Vector2 UvMax)
{
    public bool IsEmpty => Size.X <= 0f;

    /// <summary>width × height の大きさの画像の中で、どこにあるか(ピクセル)。</summary>
    public (int X, int Y, int Width, int Height) AreaIn(int width, int height)
        => ((int)MathF.Round(UvMin.X * width), (int)MathF.Round(UvMin.Y * height), (int)Size.X, (int)Size.Y);
}

/// <summary>1文字に重ねる画像の種類。番号は、画像の並びにそのまま使う。</summary>
internal enum GlyphLayer : byte
{
    /// <summary>いつも付いている光。</summary>
    Glow,
    Body,

    /// <summary>着地の瞬間に、本体の後ろで外側へ広がる光。</summary>
    LandingGlow,

    /// <summary>着地の瞬間に、本体の前で文字そのものが輝く光。</summary>
    LandingFlash,

    /// <summary>叩きつけで大きくなっている間の Glow。</summary>
    SlamGlow,

    /// <summary>叩きつけで大きくなっている間の Body。</summary>
    SlamBody,

    /// <summary>叩きつけで、本体の後ろで外側へ広がる強い光。</summary>
    SlamStrong,

    /// <summary>叩きつけで、本体の前で文字そのものが輝く光。</summary>
    SlamFlash,

    /// <summary>残像になる、輪郭だけの線。叩きつけでない種類では、残像を選んだときだけ作る。</summary>
    SlamEcho,

    /// <summary>叩きつけのあとに走る光が、外側へ広がる部分。文字の輝きは LandingFlash を使う。</summary>
    ShineGlow,

    /// <summary>カウントアップの値が揃った瞬間に、本体の後ろで外側へ広がる光。</summary>
    SettleGlow,

    /// <summary>カウントアップの値が揃った瞬間に、本体の前で文字そのものが輝く光。</summary>
    SettleFlash,

    /// <summary>桁ごとに弾む動きの、黒い縁まで入れた本体。揺れが終わってから使う。</summary>
    PopBody,

    /// <summary>桁ごとに弾む動きで、大きさが変わっている間の PopBody。</summary>
    PopLarge,
}

/// <summary>全種類の文字を1枚に並べた画像。Pixels は R, G, B, A の順で、アルファは乗算しない。</summary>
internal sealed record GlyphSheet(GlyphSizes Sizes, KindMotions Motions, NumberFace Face, int Width, int Height, byte[] Pixels, Sprite[] Sprites) : ISheet
{
    public const int LayerCount = 14;

    /// <summary>火花の画像。plain は、にじむ光を付けないもの。</summary>
    public static int SparkIndex(NumberKind kind, SparkStyle style, bool plain)
        => IndexOf(kind, GlyphRasterizer.SparkSlot + ((int)style * 2) + (plain ? 1 : 0), GlyphLayer.Body);

    public Sprite Streak(NumberKind kind) => Sprites[StreakIndex(kind)];

    public static int StreakIndex(NumberKind kind) => IndexOf(kind, GlyphRasterizer.StreakSlot, GlyphLayer.Body);

    public Sprite Get(NumberKind kind, int glyph, GlyphLayer layer) => Sprites[IndexOf(kind, glyph, layer)];

    public static int IndexOf(NumberKind kind, int glyph, GlyphLayer layer)
        => ((((int)kind * GlyphRasterizer.SlotCount) + glyph) * LayerCount) + (int)layer;

    /// <summary>index 番目の文字が、画像の中のどこにあるか(ピクセル)。</summary>
    public (int X, int Y, int Width, int Height) PixelArea(int index) => Sprites[index].AreaIn(Width, Height);
}

/// <summary>
/// 書体の輪郭から、色、太らせる線、光、縁取りまで済ませた画像を作る。
/// 重いので、起動時と、大きさか色を変えたときにだけ別スレッドで行い、描画中は並べるだけにする。
/// </summary>
internal static class GlyphRasterizer
{
    /// <summary>0〜9、「!」、カンマ、小さな「MP」。</summary>
    public const int GlyphCount = 13;
    public const int BangGlyph = 10;
    public const int CommaGlyph = 11;
    public const int MpGlyph = 12;

    /// <summary>文字ではない、横に走る光の線。</summary>
    public const int StreakSlot = GlyphCount;
    /// <summary>火花。種類ごとに2枚ずつある。横向きに作り、使うときに向きを変える。</summary>
    public const int SparkSlot = GlyphCount + 1;
    public const int SlotCount = SparkSlot + 8;

    /// <summary>光の線の画像の幅。縁のにじみを防ぐ余白を1ピクセルずつ含む。</summary>
    private const int StreakWidth = 514;

    private const float Em = 1000f;
    private const int Supersample = 4;
    private const int SheetWidth = 1024;
    private const int MaxSheetHeight = 6000;

    private const float OutlinePx = 2f;

    // CSSやCanvasの「ぼかしの大きさ」は標準偏差の2倍にあたる。
    private const float GlowNarrowSigma = 0.07f / 2f;
    private const float GlowWideSigma = 0.14f / 2f;

    // 着地の光。線の幅とぼかし(標準偏差)は、文字サイズに対する比。
    private const float LandingGlowLine = 0.25f;
    private const float LandingGlowSigma = 0.11f;
    private const float LandingFlashLine = 0.055f;

    // カウントアップの、値が揃ったときの光。
    private const float SettleGlowLine = 0.23f;
    private const float SettleGlowSigma = 0.087f;
    private const float SettleFlashLine = 0.057f;

    // 叩きつけの光。強い光は、広い光を2枚と近い光を1枚重ねたものを、1枚にまとめておく。
    private const float SlamFlashLine = 0.064f;
    private const float StrongWideLine = 0.28f;
    private const float StrongWideSigma = 0.28f;
    private const float StrongNearLine = 0.16f;
    private const float StrongNearSigma = 0.088f;
    private const float EchoLine = 0.065f;
    private const float ShineLine = 0.16f;
    private const float ShineSigma = 0.088f;

    // 桁ごとに弾む動きの黒い縁。線の半分が、字形の外側に出る。太らせる線が PopEdgeBold の書体での幅。
    private const float PopEdgeLine = 0.165f;
    private const float PopEdgeBold = 0.035f;
    private const float PopDetail = 2f;

    private const float StopTop = 0.63f;
    private const float StopMiddle = 0.27f;
    private const float StopBottom = -0.03f;

    /// <summary>
    /// その画像を、画面での大きさの何倍で作ってあるか。
    /// 叩きつけは大きく描くので細かく、強い光はぼけているので大きな文字では粗く作る。
    /// </summary>
    public static float DetailOf(GlyphLayer layer, float px) => layer switch
    {
        GlyphLayer.SlamGlow or GlyphLayer.SlamBody or GlyphLayer.SlamFlash or GlyphLayer.SlamEcho => Motion.SlamStartScale,
        GlyphLayer.SlamStrong => px >= 48f ? 0.5f : 1f,
        GlyphLayer.PopLarge => PopDetail,
        _ => 1f,
    };

    /// <summary>fontPath は face の書体のファイル。motions は種類ごとの動きで、その動きに使う画像だけを作る。echoes は、叩きつけのほかに、残像の画像もいる種類。</summary>
    public static GlyphSheet Build(string fontPath, GlyphSizes sizes, Palette palette = default, KindMotions motions = default, NumberFace face = default, KindSwitches echoes = default)
    {
        // 並べる側も同じ大きさを使うよう、書体を覚えさせておく。
        sizes = sizes with { Face = face };
        using var fonts = new PrivateFontCollection();
        fonts.AddFontFile(fontPath);
        var family = fonts.Families[0];

        // 輪郭は書体から順に取り出し、塗りとぼかしだけを文字ごとに手分けする。
        // ゲームの動きに響かないよう、使うコアは半分までにする。
        var letters = new Letter[GlyphCount];
        var painted = new List<(int Index, Layer Layer)>[GlyphCount];
        try
        {
            for (var glyph = 0; glyph < GlyphCount; glyph++) letters[glyph] = LoadLetter(family, glyph, face);
            var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 6) };
            Parallel.For(0, GlyphCount, options, glyph => painted[glyph] = PaintGlyph(letters[glyph], glyph, sizes, palette, motions, echoes));
        }
        finally
        {
            foreach (var letter in letters) letter?.Path.Dispose();
        }

        var all = painted.SelectMany(images => images).ToList();
        foreach (var kind in Enum.GetValues<NumberKind>())
        {
            if (motions.Of(kind) != MotionStyle.Slam) continue;
            var (style, px) = (palette.StyleOf(kind), sizes.PxOf(kind));
            all.Add((GlyphSheet.StreakIndex(kind), PaintStreak(style.Streak, px)));
            foreach (var type in Enum.GetValues<SparkStyle>())
            {
                // Burst は、ほかの種類の画像を組み合わせて使う。
                if (type == SparkStyle.Burst) continue;
                all.Add((GlyphSheet.SparkIndex(kind, type, false), PaintSpark(type, false, style, px)));
                all.Add((GlyphSheet.SparkIndex(kind, type, true), PaintSpark(type, true, style, px)));
            }
        }

        return Pack(sizes, motions, face, all);
    }

    /// <summary>1文字分の、全種類の画像。</summary>
    private static List<(int Index, Layer Layer)> PaintGlyph(Letter plain, int glyph, GlyphSizes sizes, Palette palette, KindMotions motions, KindSwitches echoes)
    {
        var images = new List<(int Index, Layer Layer)>();
        for (var kind = 0; kind < NumberStyle.Count; kind++)
        {
            if (glyph == MpGlyph && kind != (int)NumberKind.MpHeal) continue;
            var style = palette.StyleOf((NumberKind)kind);
            var px = sizes.PxOf((NumberKind)kind);
            using var moved = AlignToGrid(plain, px);
            var letter = moved is null ? plain : plain with { Path = moved };
            if (style.Glow is { } glowColor)
            {
                var mask = Rasterize(letter, px, letter.Bold * px, px * GlowWideSigma * 3f);
                Add(GlyphLayer.Body, PaintGradient(mask, style, px));
                Add(GlyphLayer.Glow, PaintGlow(mask, glowColor, px));
            }
            else
            {
                Add(GlyphLayer.Body, PaintOutlined(Rasterize(letter, px, OutlinePx, 0f), style));
            }

            if (style.Strong is not { } strong) continue;
            var wide = Rasterize(letter, px, LandingGlowLine * px, px * LandingGlowSigma * 3f);
            Add(GlyphLayer.LandingGlow, PaintSolid(wide, strong, px * LandingGlowSigma));
            Add(GlyphLayer.LandingFlash, PaintSolid(Rasterize(letter, px, LandingFlashLine * px, 0f), style.Bright, 0f));

            var motion = motions.Of((NumberKind)kind);
            if (motion == MotionStyle.Count)
            {
                var spread = Rasterize(letter, px, SettleGlowLine * px, px * SettleGlowSigma * 3f);
                Add(GlyphLayer.SettleGlow, PaintSolid(spread, strong, px * SettleGlowSigma));
                Add(GlyphLayer.SettleFlash, PaintSolid(Rasterize(letter, px, SettleFlashLine * px, 0f), style.Bright, 0f));
            }

            if (motion == MotionStyle.Pop)
            {
                Add(GlyphLayer.PopBody, PaintEdged(letter, style, px));
                Add(GlyphLayer.PopLarge, PaintEdged(letter, style, px * DetailOf(GlyphLayer.PopLarge, px)));
            }

            var large = px * DetailOf(GlyphLayer.SlamBody, px);
            if (motion != MotionStyle.Slam)
            {
                if (echoes.Of((NumberKind)kind)) AddEcho();
                continue;
            }

            if (style.Glow is not { } around) continue;
            var largeMask = Rasterize(letter, large, letter.Bold * large, large * GlowWideSigma * 3f);
            Add(GlyphLayer.SlamBody, PaintGradient(largeMask, style, large));
            Add(GlyphLayer.SlamGlow, PaintGlow(largeMask, around, large));
            Add(GlyphLayer.SlamFlash, PaintSolid(Rasterize(letter, large, SlamFlashLine * large, 0f), style.Bright, 0f));
            Add(GlyphLayer.SlamStrong, PaintStrong(letter, style, px * DetailOf(GlyphLayer.SlamStrong, px)));
            AddEcho();
            Add(GlyphLayer.ShineGlow, PaintSolid(Rasterize(letter, px, ShineLine * px, px * ShineSigma * 3f), strong, px * ShineSigma));

            void AddEcho() => Add(GlyphLayer.SlamEcho, PaintLine(Rasterize(letter, large, EchoLine * large, 0f), style.Middle));

            void Add(GlyphLayer layer, Layer image) => images.Add((GlyphSheet.IndexOf((NumberKind)kind, glyph, layer), image));
        }

        return images;
    }

    // ------------------------------------------------------------------
    // 輪郭
    // ------------------------------------------------------------------

    /// <summary>1文字の輪郭と、その書体での線の引き方。Bold は太らせる線の幅で、文字サイズに対する比。</summary>
    private sealed record Letter(GraphicsPath Path, float Bold, LineJoin Join, FaceMetrics Metrics);

    private static Letter LoadLetter(FontFamily family, int glyph, NumberFace face)
    {
        var metrics = FaceMetrics.Of(face);
        return new Letter(LoadOutline(family, glyph, face, metrics), metrics.Bold, metrics.SquareCorners ? LineJoin.Miter : LineJoin.Round, metrics);
    }

    /// <summary>
    /// マス目のある書体で、字形の左端が整数ピクセルになるようにずらした輪郭。ずらさなくてよければ null。
    /// 1マスが奇数ピクセルのとき、中央でそろえた字形は、左端が半ピクセルずれている。
    /// </summary>
    private static GraphicsPath? AlignToGrid(Letter letter, float px)
    {
        if (!letter.Metrics.OnGrid(px)) return null;
        var left = letter.Path.GetBounds().Left * px / Em;
        using var shift = new Matrix();
        shift.Translate((MathF.Floor(left + 0.5f + 0.001f) - left) * Em / px, 0f);
        var path = (GraphicsPath)letter.Path.Clone();
        path.Transform(shift);
        return path;
    }

    /// <summary>ベースラインが y=0、文字枠の中央が x=0 になる輪郭(文字サイズ = 1000)。</summary>
    private static GraphicsPath LoadOutline(FontFamily family, int glyph, NumberFace face, FaceMetrics metrics)
    {
        // Zen Dots の「0」は「O」から作る。ほかの書体の「0」は、そのまま使える。
        var angular = face is NumberFace.Angular or NumberFace.AngularThin;
        if (glyph == CommaGlyph && face == NumberFace.Round) return RoundComma();
        if (glyph == MpGlyph && face == NumberFace.Round) return RoundMp();

        var text = glyph switch
        {
            BangGlyph => "!",
            CommaGlyph => ",",
            MpGlyph => "MP",
            0 when angular => "O",
            _ => ((char)('0' + glyph)).ToString(),
        };

        var path = new GraphicsPath(FillMode.Winding);
        var shrink = glyph == MpGlyph ? FaceMetrics.MpZoom : 1f;
        var em = Em * metrics.Zoom * shrink;
        path.AddString(text, family, (int)FontStyle.Regular, em, PointF.Empty, StringFormat.GenericTypographic);
        using (var toBaseline = new Matrix())
        {
            toBaseline.Translate(0f, (metrics.Drop * shrink * Em) - (em * family.GetCellAscent(FontStyle.Regular) / family.GetEmHeight(FontStyle.Regular)));
            path.Transform(toBaseline);
        }

        path.Flatten(null, 0.5f);
        if (glyph == 0 && angular)
        {
            var opened = RemoveBar(path);
            path.Dispose();
            path = opened;
        }

        var bounds = path.GetBounds();
        var middle = metrics.DigitMiddles is { } middles && glyph < middles.Length ? middles[glyph] * metrics.Zoom : (bounds.Left + bounds.Right) / 2f;
        using var toCenter = new Matrix();
        toCenter.Translate(-middle, 0f);
        path.Transform(toCenter);
        return path;
    }

    /// <summary>丸文字の書体にはカンマがないので、「!」の点と同じくらいの太さで描く。</summary>
    private static GraphicsPath RoundComma()
    {
        var path = new GraphicsPath(FillMode.Winding);
        path.AddBeziers(new PointF[]
        {
            new(-83f, -83f),
            new(-83f, -129f), new(-46f, -166f), new(0f, -166f),
            new(52f, -166f), new(89f, -126f), new(89f, -66f),
            new(89f, 24f), new(40f, 100f), new(-22f, 135f),
            new(-46f, 148f), new(-74f, 122f), new(-60f, 98f),
            new(-44f, 70f), new(-30f, 40f), new(-24f, -3f),
            new(-58f, -12f), new(-83f, -43f), new(-83f, -83f),
        });
        path.CloseFigure();
        path.Flatten(null, 0.5f);
        return path;
    }

    /// <summary>丸文字の書体には英字がないので、小さな「MP」は、端の丸い太い線で描く。</summary>
    private static GraphicsPath RoundMp()
    {
        var path = new GraphicsPath(FillMode.Winding);
        path.AddLines(new PointF[] { new(0f, -59f), new(0f, -381f), new(145f, -190f), new(290f, -381f), new(290f, -59f) });
        path.StartFigure();
        path.AddLine(463f, -59f, 463f, -381f);
        path.AddLine(463f, -381f, 563f, -381f);
        path.AddArc(475f, -381f, 176f, 176f, -90f, 180f);
        path.AddLine(563f, -205f, 463f, -205f);
        using (var pen = new Pen(Color.White, 118f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
            path.Widen(pen, null, 0.5f);

        var bounds = path.GetBounds();
        using var toCenter = new Matrix();
        toCenter.Translate(-(bounds.Left + bounds.Right) / 2f, 0f);
        path.Transform(toCenter);
        return path;
    }

    /// <summary>
    /// Zen Dots の「O」は中央に横線があり、穴が上下2つに分かれている。
    /// 横線に接する辺を外して2つの穴をつなぎ、普通の「0」にする。
    /// </summary>
    private static GraphicsPath RemoveBar(GraphicsPath path)
    {
        var contours = Contours(path).OrderByDescending(c => c.Max(p => p.X) - c.Min(p => p.X)).ToList();
        if (contours.Count != 3)
            throw new InvalidOperationException($"Unexpected outline for 'O': {contours.Count} contours instead of 3. Is this Zen Dots?");

        var holes = contours.Skip(1).OrderBy(c => c.Average(p => p.Y)).ToList();
        var upper = OpenAt(holes[0], holes[0].Max(p => p.Y));
        var lower = OpenAt(holes[1], holes[1].Min(p => p.Y));

        var result = new GraphicsPath(FillMode.Winding);
        result.AddPolygon(contours[0]);
        result.AddPolygon(upper.Concat(lower).ToArray());
        return result;
    }

    /// <summary>y の高さにある水平な辺を外し、その辺の終点から始点までの折れ線にする。</summary>
    private static PointF[] OpenAt(PointF[] contour, float y)
    {
        for (var i = 0; i < contour.Length; i++)
        {
            var next = (i + 1) % contour.Length;
            var flat = Math.Abs(contour[i].Y - y) < 1f && Math.Abs(contour[next].Y - y) < 1f;
            if (flat && Math.Abs(contour[i].X - contour[next].X) > 100f)
                return Enumerable.Range(0, contour.Length).Select(k => contour[(next + k) % contour.Length]).ToArray();
        }

        throw new InvalidOperationException("The bar of 'O' was not found.");
    }

    private static IEnumerable<PointF[]> Contours(GraphicsPath path)
    {
        using var iterator = new GraphicsPathIterator(path);
        using var part = new GraphicsPath();
        for (var i = 0; i < iterator.SubpathCount; i++)
        {
            iterator.NextSubpath(part, out _);
            var points = part.PathPoints;

            // 閉じた輪郭の最後に始点と同じ点があれば省く。
            var count = points.Length;
            while (count > 1 && Math.Abs(points[count - 1].X - points[0].X) < 0.01f && Math.Abs(points[count - 1].Y - points[0].Y) < 0.01f)
                count--;
            yield return points[..count];
        }
    }

    // ------------------------------------------------------------------
    // 塗りつぶし具合(0〜1)
    // ------------------------------------------------------------------

    /// <summary>Left と Top は、文字枠の中央とベースラインの交点から見た左上の位置。</summary>
    private sealed record Mask(int Left, int Top, int Width, int Height, float[] Fill, float[] Line);

    private static Mask Rasterize(Letter letter, float px, float lineWidth, float margin)
        => RasterizePadded(letter, px, lineWidth, margin + (lineWidth / 2f) + 1f);

    private static Mask RasterizePadded(Letter letter, float px, float lineWidth, float pad)
    {
        var outline = letter.Path;
        var scale = px / Em;
        var bounds = outline.GetBounds();
        var left = (int)MathF.Floor((bounds.Left * scale) - pad);
        var top = (int)MathF.Floor((bounds.Top * scale) - pad);
        var width = (int)MathF.Ceiling((bounds.Right * scale) + pad) - left;
        var height = (int)MathF.Ceiling((bounds.Bottom * scale) + pad) - top;

        var fill = Cover(g => g.FillPath(Brushes.White, outline));

        // 幅が0のペンでも約1ピクセルの線が引かれるので、線のない書体では引く処理ごと省く。
        var line = lineWidth <= 0f ? new float[fill.Length] : Cover(g =>
        {
            using var pen = new Pen(Color.White, lineWidth / scale) { LineJoin = letter.Join };
            g.DrawPath(pen, outline);
        });
        return new Mask(left, top, width, height, fill, line);

        float[] Cover(Action<Graphics> draw)
        {
            using var bitmap = new Bitmap(width * Supersample, height * Supersample, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bitmap))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.TranslateTransform(-left * Supersample, -top * Supersample);
                g.ScaleTransform(scale * Supersample, scale * Supersample);
                draw(g);
            }

            return Shrink(bitmap, width, height);
        }
    }

    private static float[] Shrink(Bitmap bitmap, int width, int height)
    {
        var area = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
        var data = bitmap.LockBits(area, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var bytes = new byte[data.Stride * data.Height];
        Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
        bitmap.UnlockBits(data);

        var result = new float[width * height];
        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
                result[((y / Supersample) * width) + (x / Supersample)] += bytes[(y * data.Stride) + (x * 4) + 3];
        }

        for (var i = 0; i < result.Length; i++)
            result[i] /= 255f * Supersample * Supersample;
        return result;
    }

    // ------------------------------------------------------------------
    // 色付け
    // ------------------------------------------------------------------

    private sealed record Layer(int Left, int Top, int Width, int Height, byte[] Pixels);

    private static Layer PaintGradient(Mask mask, NumberStyle style, float px)
    {
        var pixels = new byte[mask.Width * mask.Height * 4];
        for (var y = 0; y < mask.Height; y++)
        {
            var color = ColorAt(style, -(mask.Top + y + 0.5f) / px);
            for (var x = 0; x < mask.Width; x++)
            {
                var i = (y * mask.Width) + x;
                Put(pixels, i, color, Over(mask.Fill[i], mask.Line[i]));
            }
        }

        return new Layer(mask.Left, mask.Top, mask.Width, mask.Height, pixels);
    }

    /// <summary>本体の濃淡の、ベースラインからの高さごとの色。</summary>
    private static Rgb ColorAt(NumberStyle style, float height) => height >= StopMiddle
        ? Rgb.Lerp(style.Middle, style.Top, Math.Clamp((height - StopMiddle) / (StopTop - StopMiddle), 0f, 1f))
        : Rgb.Lerp(style.Bottom, style.Middle, Math.Clamp((height - StopBottom) / (StopMiddle - StopBottom), 0f, 1f));

    /// <summary>
    /// 奥に黒い縁を敷いた本体。1枚にまとめておくと、重なった桁の間に、手前の桁の縁が残る。
    /// </summary>
    private static Layer PaintEdged(Letter letter, NumberStyle style, float px)
    {

        // 太らせない書体では、その分だけ線も細くして、見える縁の太さをそろえる。
        var width = (PopEdgeLine - (PopEdgeBold - letter.Bold)) * px;
        var pad = (width / 2f) + 1f;
        var mask = RasterizePadded(letter, px, letter.Bold * px, pad);
        var edge = RasterizePadded(letter, px, width, pad).Line;
        var pixels = new byte[mask.Fill.Length * 4];
        for (var y = 0; y < mask.Height; y++)
        {
            var color = ColorAt(style, -(mask.Top + y + 0.5f) / px);
            for (var x = 0; x < mask.Width; x++)
            {
                var i = (y * mask.Width) + x;
                var body = Over(mask.Fill[i], mask.Line[i]);
                var alpha = Over(body, edge[i]);
                Put(pixels, i, alpha > 0f ? Rgb.Lerp(NumberStyle.Outline, color, body / alpha) : NumberStyle.Outline, alpha);
            }
        }

        return new Layer(mask.Left, mask.Top, mask.Width, mask.Height, pixels);
    }

    private static Layer PaintGlow(Mask mask, Rgb color, float px)
    {
        var shape = new float[mask.Fill.Length];
        for (var i = 0; i < shape.Length; i++)
            shape[i] = Over(mask.Fill[i], mask.Line[i]);

        var narrow = Blur(shape, mask.Width, mask.Height, GlowNarrowSigma * px);
        var wide = Blur(shape, mask.Width, mask.Height, GlowWideSigma * px);
        var pixels = new byte[shape.Length * 4];
        for (var i = 0; i < shape.Length; i++)
            Put(pixels, i, color, Over(narrow[i], wide[i]));
        return new Layer(mask.Left, mask.Top, mask.Width, mask.Height, pixels);
    }

    /// <summary>太らせた字形の塗り具合。sigma が0より大きければ、その標準偏差でぼかす。</summary>
    private static float[] Shape(Mask mask, float sigma)
    {
        var shape = new float[mask.Fill.Length];
        for (var i = 0; i < shape.Length; i++)
            shape[i] = Over(mask.Fill[i], mask.Line[i]);
        return sigma > 0f ? Blur(shape, mask.Width, mask.Height, sigma) : shape;
    }

    /// <summary>1色で塗る。</summary>
    private static Layer PaintSolid(Mask mask, Rgb color, float sigma)
    {
        var shape = Shape(mask, sigma);

        var pixels = new byte[shape.Length * 4];
        for (var i = 0; i < shape.Length; i++)
            Put(pixels, i, color, shape[i]);
        return new Layer(mask.Left, mask.Top, mask.Width, mask.Height, pixels);
    }

    /// <summary>中を塗らず、輪郭の線だけを描く。</summary>
    private static Layer PaintLine(Mask mask, Rgb color)
    {
        var pixels = new byte[mask.Line.Length * 4];
        for (var i = 0; i < mask.Line.Length; i++) Put(pixels, i, color, mask.Line[i]);
        return new Layer(mask.Left, mask.Top, mask.Width, mask.Height, pixels);
    }

    /// <summary>火花の画像。まわりに1ピクセルずつ余白がある。plain なら、にじむ光を付けない。</summary>
    private static Layer PaintSpark(SparkStyle type, bool plain, NumberStyle style, float px)
    {
        const int fine = 4;
        var shape = SparkShape.Of(type);
        var width = (int)MathF.Ceiling(shape.Width * px) + 2;
        var height = (int)MathF.Ceiling(shape.Half * 2f * px) + 2;
        var step = new Vector2(shape.Width / (width - 2f), shape.Half * 2f / (height - 2f));
        var halo = style.Strong!.Value;
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < width * height; i++)
        {
            float core = 0f, glow = 0f, heat = 0f;
            for (var s = 0; s < fine * fine; s++)
            {
                var x = (((i % width) + (((s % fine) + 0.5f) / fine) - 1f) * step.X) - shape.Tail;
                var y = MathF.Abs((((i / width) + (((s / fine) + 0.5f) / fine) - 1f) * step.Y) - shape.Half);
                var (c, g, h) = SparkLight(type, shape, x, y);
                core += c;
                glow += g;
                heat += c * h;
            }

            if (core > 0f) heat /= core;
            core /= fine * fine;
            glow = plain ? 0f : glow / (fine * fine);
            var alpha = Over(core, glow);
            var hot = Rgb.Lerp(style.Middle, style.Bright, heat);
            Put(pixels, i, alpha > 0f ? Rgb.Lerp(halo, hot, core / alpha) : hot, alpha);
        }

        return new Layer(0, 0, width, height, pixels);
    }

    /// <summary>
    /// 火花の中の1点の、芯の濃さ、まわりににじむ光の濃さ、芯の白さ。x は後ろの端から、y は中心線からの距離。
    /// </summary>
    private static (float Core, float Glow, float Heat) SparkLight(SparkStyle type, SparkShape shape, float x, float y)
    {
        static float Soft(float distance, float size) => MathF.Exp(-(distance * distance) / (size * size));

        if (type == SparkStyle.Ember)
        {
            var from = MathF.Sqrt((x * x) + (y * y));
            return (Math.Clamp((0.068f - from) / 0.036f, 0f, 1f), 0.62f * Soft(from, 0.105f), Math.Clamp(1.25f - (from / 0.06f), 0.2f, 1f));
        }

        var along = Math.Clamp(x / shape.Length, 0f, 1f);
        if (type == SparkStyle.Needle)
        {
            var swell = MathF.Sin(along * MathF.PI);
            return (y <= 0.038f * swell ? swell : 0f, 0.55f * swell * Soft(y, 0.06f), 0.45f + (0.55f * swell));
        }

        // 尾: 先端がいちばん太く明るく、後ろへ細く薄くなる。
        // 縮めて使っても釘の頭のように平たくならないよう、先端は長めに丸める。
        const float thick = 0.040f;
        const float widest = 0.80f;
        var past = MathF.Max(0f, (along - widest) / (1f - widest));
        var wide = thick * (past > 0f ? MathF.Sqrt(1f - (past * past)) : MathF.Pow(along / widest, 0.85f));
        var strength = MathF.Pow(along, 1.35f);
        var outside = MathF.Max(0f, x - shape.Length);
        return (x >= 0f && y <= wide ? strength : 0f, 0.6f * MathF.Pow(along, 1.7f) * Soft(MathF.Sqrt((outside * outside) + (y * y)), 0.082f), 0.1f + (0.9f * along * along));
    }
    /// <summary>叩きつけの強い光。奥から広い光、広い光、近い光の順に重ねた結果を1枚にする。</summary>
    private static Layer PaintStrong(Letter letter, NumberStyle style, float px)
    {
        // 重ねる画像の大きさをそろえるため、余白は広いほうに合わせる。
        var pad = (((StrongWideSigma * 3f) + (StrongWideLine / 2f)) * px) + 1f;
        var mask = RasterizePadded(letter, px, StrongWideLine * px, pad);
        var wide = Shape(mask, StrongWideSigma * px);
        var near = Shape(RasterizePadded(letter, px, StrongNearLine * px, pad), StrongNearSigma * px);

        var pixels = new byte[wide.Length * 4];
        for (var i = 0; i < wide.Length; i++)
        {
            var alpha = Over(near[i], Over(wide[i], wide[i]));
            Put(pixels, i, alpha > 0f ? Rgb.Lerp(style.Strong!.Value, style.Middle, near[i] / alpha) : style.Middle, alpha);
        }

        return new Layer(mask.Left, mask.Top, mask.Width, mask.Height, pixels);
    }

    /// <summary>横に走る光の線。長さは使うときに数字の幅へ合わせ、太さは画面で見える大きさで作る。</summary>
    private static Layer PaintStreak(Rgb color, float px)
    {
        const int fine = 8;
        var thick = (int)MathF.Ceiling(LiveNumber.StreakThickness * px) + 2;
        var pixels = new byte[StreakWidth * thick * 4];
        for (var i = 0; i < StreakWidth * thick; i++)
        {
            var inside = 0;
            for (var s = 0; s < fine * fine; s++)
            {
                var x = ((i % StreakWidth) + (((s % fine) + 0.5f) / fine) - (StreakWidth / 2f)) / ((StreakWidth / 2f) - 1f);
                var y = ((i / StreakWidth) + (((s / fine) + 0.5f) / fine) - (thick / 2f)) / ((thick / 2f) - 1f);
                if ((x * x) + (y * y) <= 1f) inside++;
            }

            Put(pixels, i, color, inside / (float)(fine * fine));
        }

        return new Layer(0, 0, StreakWidth, thick, pixels);
    }

    private static Layer PaintOutlined(Mask mask, NumberStyle style)
    {
        var pixels = new byte[mask.Fill.Length * 4];
        for (var i = 0; i < mask.Fill.Length; i++)
        {
            var alpha = Over(mask.Fill[i], mask.Line[i]);
            var color = alpha > 0f ? Rgb.Lerp(NumberStyle.Outline, style.Middle, mask.Fill[i] / alpha) : NumberStyle.Outline;
            Put(pixels, i, color, alpha);
        }

        return new Layer(mask.Left, mask.Top, mask.Width, mask.Height, pixels);
    }

    private static float Over(float front, float back) => front + (back * (1f - front));

    private static void Put(byte[] pixels, int index, Rgb color, float alpha)
    {
        pixels[index * 4] = color.R;
        pixels[(index * 4) + 1] = color.G;
        pixels[(index * 4) + 2] = color.B;
        pixels[(index * 4) + 3] = (byte)((Math.Clamp(alpha, 0f, 1f) * 255f) + 0.5f);
    }

    private static float[] Blur(float[] source, int width, int height, float sigma)
    {
        var radius = Math.Max(1, (int)MathF.Ceiling(sigma * 3f));
        var kernel = new float[(radius * 2) + 1];
        for (var i = -radius; i <= radius; i++)
            kernel[i + radius] = MathF.Exp(-(i * i) / (2f * sigma * sigma));
        var sum = kernel.Sum();

        // 1点ずつではなく、ずらした行をまとめて足す。足す順番は同じなので、結果も変わらない。
        var horizontal = new float[source.Length];
        for (var y = 0; y < height; y++)
        {
            var from = source.AsSpan(y * width, width);
            var to = horizontal.AsSpan(y * width, width);
            for (var k = Math.Max(-radius, 1 - width); k <= Math.Min(radius, width - 1); k++)
            {
                var length = width - Math.Abs(k);
                AddScaled(from.Slice(Math.Max(0, k), length), kernel[k + radius], to.Slice(Math.Max(0, -k), length));
            }

            Divide(to, sum);
        }

        var result = new float[source.Length];
        for (var y = 0; y < height; y++)
        {
            var to = result.AsSpan(y * width, width);
            for (var k = Math.Max(-radius, -y); k <= Math.Min(radius, height - 1 - y); k++)
                AddScaled(horizontal.AsSpan((y + k) * width, width), kernel[k + radius], to);
            Divide(to, sum);
        }

        return result;
    }

    private static void AddScaled(ReadOnlySpan<float> source, float scale, Span<float> target)
    {
        var from = MemoryMarshal.Cast<float, Vector<float>>(source);
        var to = MemoryMarshal.Cast<float, Vector<float>>(target);
        for (var i = 0; i < to.Length; i++) to[i] += from[i] * scale;
        for (var i = to.Length * Vector<float>.Count; i < target.Length; i++) target[i] += source[i] * scale;
    }

    private static void Divide(Span<float> values, float divisor)
    {
        foreach (ref var value in values) value /= divisor;
    }
    // ------------------------------------------------------------------
    // 1枚に並べる
    // ------------------------------------------------------------------

    private static GlyphSheet Pack(GlyphSizes sizes, KindMotions motions, NumberFace face, List<(int Index, Layer Layer)> images)
    {
        // 隣の文字がにじまないよう、周囲を1ピクセル空ける。
        const int gap = 1;
        var width = Math.Max(SheetWidth, images.Max(i => i.Layer.Width) + (gap * 2));

        // 縦に長くなりすぎると画像として使えないので、量が多いときは幅も広げる。
        var area = images.Sum(i => (long)(i.Layer.Width + gap) * (i.Layer.Height + gap));
        while (area / width > MaxSheetHeight) width *= 2;
        var places = new Point[images.Count];
        int x = gap, y = gap, rowHeight = 0;
        foreach (var i in Enumerable.Range(0, images.Count).OrderByDescending(i => images[i].Layer.Height))
        {
            var layer = images[i].Layer;
            if (x + layer.Width + gap > width)
            {
                x = gap;
                y += rowHeight + gap;
                rowHeight = 0;
            }

            places[i] = new Point(x, y);
            x += layer.Width + gap;
            rowHeight = Math.Max(rowHeight, layer.Height);
        }

        var height = y + rowHeight + gap;
        var pixels = new byte[width * height * 4];
        var sprites = new Sprite[NumberStyle.Count * SlotCount * GlyphSheet.LayerCount];
        var sheet = new Vector2(width, height);
        for (var i = 0; i < images.Count; i++)
        {
            var (index, layer) = images[i];
            var place = places[i];
            for (var row = 0; row < layer.Height; row++)
                Array.Copy(layer.Pixels, row * layer.Width * 4, pixels, (((place.Y + row) * width) + place.X) * 4, layer.Width * 4);

            var origin = new Vector2(place.X, place.Y);
            var size = new Vector2(layer.Width, layer.Height);
            sprites[index] = new Sprite(new Vector2(layer.Left, layer.Top), size, origin / sheet, (origin + size) / sheet);
        }

        return new GlyphSheet(sizes, motions, face, width, height, pixels, sprites);
    }
}
