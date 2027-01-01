using System;
using System.IO;
using Dalamud.Configuration;
using DamageWave.Rendering;
using Newtonsoft.Json;

namespace DamageWave;

/// <summary>種類ごとの扱い。番号で保存されるので、並びを変えない。</summary>
public enum DisplayMode
{
    /// <summary>標準の表示を止め、このプラグインの数字を出す。</summary>
    Replace,

    /// <summary>標準の表示のまま触らない。</summary>
    Standard,

    /// <summary>標準の表示も、このプラグインの数字も出さない。</summary>
    Hidden,
}

/// <summary>数字の描画方式。番号で保存されるので、並びを変えない。</summary>
public enum DrawMethod
{
    /// <summary>描き終わったゲームの画面の上に重ねる。</summary>
    OverScreen,

    /// <summary>ゲームのUIの部品として描く。</summary>
    GameUi,
}

/// <summary>保存する設定。各項目に書いてある値が初期値。</summary>
public sealed class Settings : IPluginConfiguration
{
    public const int MinSize = 20;
    public const int MaxSize = 72;
    public const int MinScale = 50;
    public const int MaxScale = 200;
    public const float MinSpeed = 0.5f;
    public const float MaxSpeed = 2.0f;
    public const float MaxBounce = 1.5f;
    public const float MaxLinger = 3f;
    public const int MinEnemyHeight = -100;
    public const int MaxEnemyHeight = 50;
    public const int MinLimit = 5;
    public const int MaxLimit = NumberBoard.Capacity;

    /// <summary>色、大きさ、動き、エフェクトを別々に選べる種類。</summary>
    internal static readonly NumberKind[] AttackKinds = [NumberKind.Normal, NumberKind.Direct, NumberKind.Critical, NumberKind.CriticalDirect, NumberKind.DamageOverTime];

    public int Version { get; set; } = 1;

    /// <summary>数字を置き換えるか。false なら、すべて標準の表示になる。</summary>
    public bool Enabled { get; set; } = true;

    public DrawMethod Method { get; set; } = DrawMethod.GameUi;

    public DisplayMode Normal { get; set; }

    /// <summary>ダイレクトヒット、クリティカル、その両方。</summary>
    public DisplayMode Gold { get; set; }

    public DisplayMode DamageOverTime { get; set; }

    public DisplayMode Heal { get; set; }

    public DisplayMode MpHeal { get; set; }

    public DisplayMode Taken { get; set; }

    /// <summary>自分が受けたダメージの左に、技の名前を出すか。1.23.1 までは出なかったので、選ばれるまでは出さない。</summary>
    public bool TakenNames { get; set; }

    public DisplayMode Other { get; set; }

    public DisplayMode Ally { get; set; }

    /// <summary>他人が他人にかけた回復。専用の見た目はないので、Standard か Hidden のどちらか。</summary>
    public DisplayMode OthersHeal { get; set; } = DisplayMode.Hidden;

    /// <summary>
    /// 数字の書体。すべての種類に共通。初めて使う人には <see cref="ForNewUser"/> で別の書体を選ぶが、ここの初期値は変えない。
    /// 変えると、設定を一度も保存していない人と、書体の項目がない古いファイルの人の書体が、更新したときに変わってしまう。
    /// </summary>
    public NumberFace Face { get; set; }

    /// <summary>通常ダメージの文字の大きさ(ピクセル)。ほかの種類は、これに対する比で決まる。</summary>
    public int Size { get; set; } = 36;

    /// <summary>自分の攻撃の種類ごとの大きさ(%)。Size に掛ける。</summary>
    public int NormalScale { get; set; } = 100;

    public int DirectScale { get; set; } = 100;

    public int CriticalScale { get; set; } = 100;

    public int CriticalDirectScale { get; set; } = 100;

    public int DamageOverTimeScale { get; set; } = 100;

    public float Speed { get; set; } = 1f;

    /// <summary>動き終わった数字を、消え始めるまで余分に残す秒数。</summary>
    public float Linger { get; set; }

    /// <summary>跳ねる高さの倍率。</summary>
    public float Bounce { get; set; } = 1f;

    /// <summary>敵の上に出る数字の高さの調整(%)。0 が頭の上、-100 が足元。</summary>
    public int EnemyHeight { get; set; }

    public bool Glow { get; set; } = true;

    /// <summary>自分の攻撃の、種類ごとの動き。</summary>
    public MotionStyle NormalMotion { get; set; }

    public MotionStyle DirectMotion { get; set; }

    public MotionStyle CriticalMotion { get; set; }

    public MotionStyle CriticalDirectMotion { get; set; } = MotionStyle.Slam;

    public MotionStyle DamageOverTimeMotion { get; set; }

    /// <summary>継続ダメージを敵ごとに足していき、合計を次の分が届くまで残すか。</summary>
    public bool DamageOverTimeTotals { get; set; }

    /// <summary>数字に足すエフェクト。自分の攻撃の種類ごとに選ぶ。</summary>
    public EffectSettings NormalEffects { get; set; } = new();

    public EffectSettings DirectEffects { get; set; } = new();

    public EffectSettings CriticalEffects { get; set; } = new();

    public EffectSettings CriticalDirectEffects { get; set; } = new();

    public EffectSettings DamageOverTimeEffects { get; set; } = new();

    /// <summary>着地した桁を光らせるか。自分の攻撃の種類ごとに選ぶ。波打つ種類だけに効く。</summary>
    public bool NormalLanding { get; set; } = true;

    public bool DirectLanding { get; set; } = true;

    public bool CriticalLanding { get; set; } = true;

    public bool CriticalDirectLanding { get; set; } = true;

    /// <summary>1.18.0 までは光らなかったので、選ばれるまでは光らせない。</summary>
    public bool DamageOverTimeLanding { get; set; }

    /// <summary>カウントアップの値が揃った瞬間に光らせるか。カウントアップの種類だけに効く。</summary>
    public bool NormalSettle { get; set; } = true;

    public bool DirectSettle { get; set; } = true;

    public bool CriticalSettle { get; set; } = true;

    public bool CriticalDirectSettle { get; set; } = true;

    public bool DamageOverTimeSettle { get; set; } = true;

    /// <summary>クリティカルの「!」と、ダイレクトヒットも重なったときの「!!」を付けるか。</summary>
    public bool Marks { get; set; } = true;

    /// <summary>3桁ごとにカンマを入れるか。</summary>
    public bool Commas { get; set; }

    /// <summary>同時に表示する数の上限。</summary>
    public int Limit { get; set; } = NumberBoard.DefaultLimit;

    /// <summary>ゲームの窓の下に数字が見えるようにするか。窓でないUIよりは、いつも数字が手前になる。</summary>
    public bool UnderUi { get; set; } = true;

    /// <summary>自分の攻撃の色(0xRRGGBB)。null なら既定の色。</summary>
    public uint? NormalColor { get; set; }

    public uint? DirectColor { get; set; }

    public uint? CriticalColor { get; set; }

    public uint? CriticalDirectColor { get; set; }

    /// <summary>null なら、通常ダメージの色に合わせる。</summary>
    public uint? DamageOverTimeColor { get; set; }

    /// <summary>
    /// 選ばれた色から、くすまない濃淡を作るか。色を選んだときにオンになる。
    /// 1.24.0 までのファイルにはないので、そのころに選ばれた色は、今までと同じ見た目のままになる。
    /// </summary>
    public bool NormalVivid { get; set; }

    public bool DirectVivid { get; set; }

    public bool CriticalVivid { get; set; }

    public bool CriticalDirectVivid { get; set; }

    public bool DamageOverTimeVivid { get; set; }

    internal DisplayMode ModeOf(NumberKind kind) => kind switch
    {
        NumberKind.Normal => Normal,
        NumberKind.Direct or NumberKind.Critical or NumberKind.CriticalDirect => Gold,
        NumberKind.Heal => Heal,
        NumberKind.MpHeal => MpHeal,
        NumberKind.Taken => Taken,
        NumberKind.DamageOverTime => DamageOverTime,
        NumberKind.Other => Other,
        NumberKind.Ally => Ally,
        _ => DisplayMode.Standard,
    };

    internal void SetMode(NumberKind kind, DisplayMode mode)
    {
        switch (kind)
        {
            case NumberKind.Normal: Normal = mode; break;
            case NumberKind.Direct or NumberKind.Critical or NumberKind.CriticalDirect: Gold = mode; break;
            case NumberKind.Heal: Heal = mode; break;
            case NumberKind.MpHeal: MpHeal = mode; break;
            case NumberKind.Taken: Taken = mode; break;
            case NumberKind.DamageOverTime: DamageOverTime = mode; break;
            case NumberKind.Other: Other = mode; break;
            case NumberKind.Ally: Ally = mode; break;
        }
    }

    internal Palette Palette => new(NormalColor, DirectColor, CriticalColor, CriticalDirectColor, DamageOverTimeColor, new KindSwitches(NormalVivid, DirectVivid, CriticalVivid, CriticalDirectVivid, DamageOverTimeVivid));

    /// <summary>既定ではない色が選ばれているか。</summary>
    internal bool HasColor(NumberKind kind) => (kind == NumberKind.DamageOverTime ? DamageOverTimeColor : Palette.ChosenFor(kind)) is not null;

    /// <summary>色を選ぶ。null なら既定の色に戻す。</summary>
    internal void SetColor(NumberKind kind, uint? color)
    {
        var vivid = color is not null;
        switch (kind)
        {
            case NumberKind.Normal: (NormalColor, NormalVivid) = (color, vivid); break;
            case NumberKind.Direct: (DirectColor, DirectVivid) = (color, vivid); break;
            case NumberKind.Critical: (CriticalColor, CriticalVivid) = (color, vivid); break;
            case NumberKind.CriticalDirect: (CriticalDirectColor, CriticalDirectVivid) = (color, vivid); break;
            case NumberKind.DamageOverTime: (DamageOverTimeColor, DamageOverTimeVivid) = (color, vivid); break;
        }
    }

    /// <summary>種類ごとの大きさ(%)。変えられない種類は、いつも 100。</summary>
    internal int ScaleOf(NumberKind kind) => kind switch
    {
        NumberKind.Normal => NormalScale,
        NumberKind.Direct => DirectScale,
        NumberKind.Critical => CriticalScale,
        NumberKind.CriticalDirect => CriticalDirectScale,
        NumberKind.DamageOverTime => DamageOverTimeScale,
        _ => 100,
    };

    internal void SetScale(NumberKind kind, int scale)
    {
        switch (kind)
        {
            case NumberKind.Normal: NormalScale = scale; break;
            case NumberKind.Direct: DirectScale = scale; break;
            case NumberKind.Critical: CriticalScale = scale; break;
            case NumberKind.CriticalDirect: CriticalDirectScale = scale; break;
            case NumberKind.DamageOverTime: DamageOverTimeScale = scale; break;
        }
    }

    internal KindEffects Effects => new(NormalEffects.ToEffects(NormalMotion), DirectEffects.ToEffects(DirectMotion), CriticalEffects.ToEffects(CriticalMotion), CriticalDirectEffects.ToEffects(CriticalDirectMotion), DamageOverTimeEffects.ToEffects(DamageOverTimeMotion));

    /// <summary>自分の攻撃の種類の、数字に足すエフェクト。</summary>
    internal EffectSettings EffectsOf(NumberKind kind) => kind switch
    {
        NumberKind.Normal => NormalEffects,
        NumberKind.Direct => DirectEffects,
        NumberKind.Critical => CriticalEffects,
        NumberKind.CriticalDirect => CriticalDirectEffects,
        NumberKind.DamageOverTime => DamageOverTimeEffects,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private void SetEffects(NumberKind kind, EffectSettings effects)
    {
        switch (kind)
        {
            case NumberKind.Normal: NormalEffects = effects; break;
            case NumberKind.Direct: DirectEffects = effects; break;
            case NumberKind.Critical: CriticalEffects = effects; break;
            case NumberKind.CriticalDirect: CriticalDirectEffects = effects; break;
            case NumberKind.DamageOverTime: DamageOverTimeEffects = effects; break;
        }
    }

    // 1.13.1 までは、叩きつけるかどうかだけを保存していた。読むときだけ使い、書き出しはしない。
    [JsonProperty("NormalSlam")]
    private bool OldNormalSlam { set => NormalMotion = FromSlam(value); }

    [JsonProperty("DirectSlam")]
    private bool OldDirectSlam { set => DirectMotion = FromSlam(value); }

    [JsonProperty("CriticalSlam")]
    private bool OldCriticalSlam { set => CriticalMotion = FromSlam(value); }

    [JsonProperty("CriticalDirectSlam")]
    private bool OldCriticalDirectSlam { set => CriticalDirectMotion = FromSlam(value); }

    private static MotionStyle FromSlam(bool on) => on ? MotionStyle.Slam : MotionStyle.Wave;

    // 1.12.0 までは、エフェクトは種類に共通だった。その保存ファイルを読んだときだけ、すべての種類に同じ値を入れる。書き出しはしない。
    [JsonProperty("Echo")]
    private bool SharedEcho { set => ShareEffects(e => e.Echo = value); }

    [JsonProperty("EchoStrength")]
    private int SharedEchoStrength { set => ShareEffects(e => e.EchoStrength = value); }

    [JsonProperty("EchoSpread")]
    private int SharedEchoSpread { set => ShareEffects(e => e.EchoSpread = value); }

    [JsonProperty("Sparks")]
    private bool SharedSparks { set => ShareEffects(e => e.Sparks = value); }

    [JsonProperty("SparkStyle")]
    private SparkStyle SharedSparkStyle { set => ShareEffects(e => e.SparkStyle = value); }

    [JsonProperty("SparkCount")]
    private int SharedSparkCount { set => ShareEffects(e => e.SparkCount = value); }

    [JsonProperty("SparkDistance")]
    private int SharedSparkDistance { set => ShareEffects(e => e.SparkDistance = value); }

    [JsonProperty("Shine")]
    private bool SharedShine { set => ShareEffects(e => e.Shine = value); }

    [JsonProperty("ShineStrength")]
    private int SharedShineStrength { set => ShareEffects(e => e.ShineStrength = value); }

    private void ShareEffects(Action<EffectSettings> change)
    {
        foreach (var kind in AttackKinds) change(EffectsOf(kind));
    }

    /// <summary>1つの種類の動きとエフェクトを、別の種類にも使う。色と大きさは変えない。</summary>
    internal void CopyMotion(NumberKind from, NumberKind to)
    {
        SetMotion(to, Motions.Of(from));
        SetLanding(to, Landing.Of(from));
        SetSettle(to, Settle.Of(from));
        SetEffects(to, EffectsOf(from).Copy());
    }

    /// <summary>1つの種類の色、大きさ、動き、エフェクトを初期値に戻す。</summary>
    internal void ResetKind(NumberKind kind)
    {
        var initial = new Settings();
        SetColor(kind, null);
        SetScale(kind, initial.ScaleOf(kind));
        SetMotion(kind, initial.Motions.Of(kind));
        SetLanding(kind, initial.Landing.Of(kind));
        SetSettle(kind, initial.Settle.Of(kind));
        SetEffects(kind, initial.EffectsOf(kind));
        if (kind == NumberKind.DamageOverTime) DamageOverTimeTotals = initial.DamageOverTimeTotals;
    }

    internal KindMotions Motions => new(NormalMotion, DirectMotion, CriticalMotion, CriticalDirectMotion, DamageOverTimeMotion);

    internal void SetMotion(NumberKind kind, MotionStyle motion)
    {
        switch (kind)
        {
            case NumberKind.Normal: NormalMotion = motion; break;
            case NumberKind.Direct: DirectMotion = motion; break;
            case NumberKind.Critical: CriticalMotion = motion; break;
            case NumberKind.CriticalDirect: CriticalDirectMotion = motion; break;
            case NumberKind.DamageOverTime: DamageOverTimeMotion = motion; break;
        }
    }

    internal KindSwitches Settle => new(NormalSettle, DirectSettle, CriticalSettle, CriticalDirectSettle, DamageOverTimeSettle);

    internal void SetSettle(NumberKind kind, bool on)
    {
        switch (kind)
        {
            case NumberKind.Normal: NormalSettle = on; break;
            case NumberKind.Direct: DirectSettle = on; break;
            case NumberKind.Critical: CriticalSettle = on; break;
            case NumberKind.CriticalDirect: CriticalDirectSettle = on; break;
            case NumberKind.DamageOverTime: DamageOverTimeSettle = on; break;
        }
    }

    internal KindSwitches Landing => new(NormalLanding, DirectLanding, CriticalLanding, CriticalDirectLanding, DamageOverTimeLanding);

    internal void SetLanding(NumberKind kind, bool on)
    {
        switch (kind)
        {
            case NumberKind.Normal: NormalLanding = on; break;
            case NumberKind.Direct: DirectLanding = on; break;
            case NumberKind.Critical: CriticalLanding = on; break;
            case NumberKind.CriticalDirect: CriticalDirectLanding = on; break;
            case NumberKind.DamageOverTime: DamageOverTimeLanding = on; break;
        }
    }

    internal GlyphSizes Sizes => new(Size, NormalScale / 100f, DirectScale / 100f, CriticalScale / 100f, CriticalDirectScale / 100f, DamageOverTime: DamageOverTimeScale / 100f);

    internal Look ToLook() => new(Face, Sizes, Speed, Bounce, EnemyHeight / 100f, Glow, Landing, Settle, Motions, Effects, Marks, Commas, Limit, UnderUi, Palette, DamageOverTimeTotals, Linger, TakenNames);

    /// <summary>見た目と種類ごとの扱いを、初めて使う人と同じ値に戻す。置き換えのオンとオフは変えない。</summary>
    internal void Reset()
    {
        var initial = ForNewUser();
        initial.Enabled = Enabled;
        CopyFrom(initial);
    }

    /// <summary>初めて使う人の設定。</summary>
    internal static Settings ForNewUser() => new() { Face = NumberFace.Simple };

    /// <summary>
    /// このプラグインを初めて使うか。file は設定ファイルの場所。設定ファイルは何かを変えるまでできないので、プラグインのフォルダも見る。
    /// フォルダは、どの版も起動したときに作ってきたので、使ったことがあれば残っている。
    /// Dalamud が伝える読み込みの理由は、オフからオンに戻したときも「インストール」になるため使えない。
    /// </summary>
    internal static bool IsFirstUse(FileInfo file) => !file.Exists && !Directory.Exists(Path.ChangeExtension(file.FullName, null));

    /// <summary>ファイルを手で書き換えたときなどの、ありえない値を直す。</summary>
    internal void Repair()
    {
        var initial = new Settings();
        foreach (var kind in Enum.GetValues<NumberKind>())
        {
            if (!Enum.IsDefined(ModeOf(kind))) SetMode(kind, initial.ModeOf(kind));
        }

        if (!Enum.IsDefined(Method)) Method = initial.Method;
        if (!Enum.IsDefined(Face)) Face = initial.Face;
        if (OthersHeal is not (DisplayMode.Standard or DisplayMode.Hidden)) OthersHeal = initial.OthersHeal;
        Size = Math.Clamp(Size, MinSize, MaxSize);
        NormalScale = Math.Clamp(NormalScale, MinScale, MaxScale);
        DirectScale = Math.Clamp(DirectScale, MinScale, MaxScale);
        CriticalScale = Math.Clamp(CriticalScale, MinScale, MaxScale);
        CriticalDirectScale = Math.Clamp(CriticalDirectScale, MinScale, MaxScale);
        DamageOverTimeScale = Math.Clamp(DamageOverTimeScale, MinScale, MaxScale);
        foreach (var kind in AttackKinds)
        {
            if (!Enum.IsDefined(Motions.Of(kind))) SetMotion(kind, initial.Motions.Of(kind));

            // 手で書き換えたファイルでは、中身がないこともある。
            if (EffectsOf(kind) is null) SetEffects(kind, new EffectSettings());
            EffectsOf(kind).Repair();
        }

        Speed = float.IsFinite(Speed) ? Math.Clamp(Speed, MinSpeed, MaxSpeed) : initial.Speed;
        Bounce = float.IsFinite(Bounce) ? Math.Clamp(Bounce, 0f, MaxBounce) : initial.Bounce;
        Linger = float.IsFinite(Linger) ? Math.Clamp(Linger, 0f, MaxLinger) : initial.Linger;
        EnemyHeight = Math.Clamp(EnemyHeight, MinEnemyHeight, MaxEnemyHeight);
        Limit = Math.Clamp(Limit, MinLimit, MaxLimit);
        NormalColor &= 0xFFFFFF;
        DirectColor &= 0xFFFFFF;
        CriticalColor &= 0xFFFFFF;
        CriticalDirectColor &= 0xFFFFFF;
        DamageOverTimeColor &= 0xFFFFFF;
    }

    private void CopyFrom(Settings other)
    {
        Enabled = other.Enabled;
        Method = other.Method;
        foreach (var kind in Enum.GetValues<NumberKind>()) SetMode(kind, other.ModeOf(kind));
        OthersHeal = other.OthersHeal;
        TakenNames = other.TakenNames;
        Face = other.Face;
        Size = other.Size;
        NormalScale = other.NormalScale;
        DirectScale = other.DirectScale;
        CriticalScale = other.CriticalScale;
        CriticalDirectScale = other.CriticalDirectScale;
        DamageOverTimeScale = other.DamageOverTimeScale;
        DamageOverTimeTotals = other.DamageOverTimeTotals;
        Speed = other.Speed;
        Bounce = other.Bounce;
        Linger = other.Linger;
        EnemyHeight = other.EnemyHeight;
        Glow = other.Glow;
        foreach (var kind in AttackKinds)
        {
            SetMotion(kind, other.Motions.Of(kind));
            SetLanding(kind, other.Landing.Of(kind));
            SetSettle(kind, other.Settle.Of(kind));
            SetEffects(kind, other.EffectsOf(kind).Copy());
        }

        Marks = other.Marks;
        Commas = other.Commas;
        Limit = other.Limit;
        UnderUi = other.UnderUi;
        NormalColor = other.NormalColor;
        DirectColor = other.DirectColor;
        CriticalColor = other.CriticalColor;
        CriticalDirectColor = other.CriticalDirectColor;
        DamageOverTimeColor = other.DamageOverTimeColor;
        NormalVivid = other.NormalVivid;
        DirectVivid = other.DirectVivid;
        CriticalVivid = other.CriticalVivid;
        CriticalDirectVivid = other.CriticalDirectVivid;
        DamageOverTimeVivid = other.DamageOverTimeVivid;
    }
}
