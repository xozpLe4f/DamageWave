using System;
using Dalamud.Configuration;
using DamageWave.Rendering;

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

/// <summary>数字の描き方。番号で保存されるので、並びを変えない。</summary>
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
    public const float MinSpeed = 0.5f;
    public const float MaxSpeed = 2.0f;
    public const float MaxBounce = 1.5f;
    public const int MinEnemyHeight = -100;
    public const int MaxEnemyHeight = 50;
    public const int MinLimit = 5;
    public const int MaxLimit = NumberBoard.Capacity;

    public int Version { get; set; } = 1;

    /// <summary>数字を置き換えるか。false なら、すべて標準の表示になる。</summary>
    public bool Enabled { get; set; } = true;

    public DrawMethod Method { get; set; }

    public DisplayMode Normal { get; set; }

    /// <summary>ダイレクトヒット、クリティカル、その両方。</summary>
    public DisplayMode Gold { get; set; }

    public DisplayMode DamageOverTime { get; set; }

    public DisplayMode Heal { get; set; }

    public DisplayMode Taken { get; set; }

    public DisplayMode Other { get; set; }

    public DisplayMode Ally { get; set; }

    /// <summary>他人が他人にかけた回復。専用の見た目はないので、Standard か Hidden のどちらか。</summary>
    public DisplayMode OthersHeal { get; set; } = DisplayMode.Hidden;

    /// <summary>通常ダメージの文字の大きさ(ピクセル)。ほかの種類は、これに対する比で決まる。</summary>
    public int Size { get; set; } = 36;

    public float Speed { get; set; } = 1f;

    /// <summary>跳ねる高さの倍率。</summary>
    public float Bounce { get; set; } = 1f;

    /// <summary>敵の上に出る数字の高さの調整(%)。0 が頭の上、-100 が足元。</summary>
    public int EnemyHeight { get; set; }

    public bool Glow { get; set; } = true;

    /// <summary>クリティカルの「!」と、ダイレクトヒットも重なったときの「!!」を付けるか。</summary>
    public bool Marks { get; set; } = true;

    /// <summary>同時に表示する数の上限。</summary>
    public int Limit { get; set; } = NumberBoard.DefaultLimit;

    /// <summary>ゲームの窓の下に数字が見えるようにするか。窓でないUIよりは、いつも数字が手前になる。</summary>
    public bool UnderUi { get; set; } = true;

    /// <summary>自分の攻撃の色(0xRRGGBB)。null なら既定の色。</summary>
    public uint? NormalColor { get; set; }

    public uint? DirectColor { get; set; }

    public uint? CriticalColor { get; set; }

    public uint? CriticalDirectColor { get; set; }

    internal DisplayMode ModeOf(NumberKind kind) => kind switch
    {
        NumberKind.Normal => Normal,
        NumberKind.Direct or NumberKind.Critical or NumberKind.CriticalDirect => Gold,
        NumberKind.Heal => Heal,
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
            case NumberKind.Taken: Taken = mode; break;
            case NumberKind.DamageOverTime: DamageOverTime = mode; break;
            case NumberKind.Other: Other = mode; break;
            case NumberKind.Ally: Ally = mode; break;
        }
    }

    internal Palette Palette => new(NormalColor, DirectColor, CriticalColor, CriticalDirectColor);

    /// <summary>既定ではない色が選ばれているか。</summary>
    internal bool HasColor(NumberKind kind) => Palette.ChosenFor(kind) is not null;

    internal void SetColor(NumberKind kind, uint? color)
    {
        switch (kind)
        {
            case NumberKind.Normal: NormalColor = color; break;
            case NumberKind.Direct: DirectColor = color; break;
            case NumberKind.Critical: CriticalColor = color; break;
            case NumberKind.CriticalDirect: CriticalDirectColor = color; break;
        }
    }

    internal Look ToLook() => new(Size, Speed, Bounce, EnemyHeight / 100f, Glow, Marks, Limit, UnderUi, Palette);

    /// <summary>見た目と種類ごとの扱いを初期値に戻す。置き換えのオンとオフは変えない。</summary>
    internal void Reset() => CopyFrom(new Settings { Enabled = Enabled });

    /// <summary>ファイルを手で書き換えたときなどの、ありえない値を直す。</summary>
    internal void Repair()
    {
        var initial = new Settings();
        foreach (var kind in Enum.GetValues<NumberKind>())
        {
            if (!Enum.IsDefined(ModeOf(kind))) SetMode(kind, initial.ModeOf(kind));
        }

        if (!Enum.IsDefined(Method)) Method = initial.Method;
        if (OthersHeal is not (DisplayMode.Standard or DisplayMode.Hidden)) OthersHeal = initial.OthersHeal;
        Size = Math.Clamp(Size, MinSize, MaxSize);
        Speed = float.IsFinite(Speed) ? Math.Clamp(Speed, MinSpeed, MaxSpeed) : initial.Speed;
        Bounce = float.IsFinite(Bounce) ? Math.Clamp(Bounce, 0f, MaxBounce) : initial.Bounce;
        EnemyHeight = Math.Clamp(EnemyHeight, MinEnemyHeight, MaxEnemyHeight);
        Limit = Math.Clamp(Limit, MinLimit, MaxLimit);
        NormalColor &= 0xFFFFFF;
        DirectColor &= 0xFFFFFF;
        CriticalColor &= 0xFFFFFF;
        CriticalDirectColor &= 0xFFFFFF;
    }

    private void CopyFrom(Settings other)
    {
        Enabled = other.Enabled;
        Method = other.Method;
        foreach (var kind in Enum.GetValues<NumberKind>()) SetMode(kind, other.ModeOf(kind));
        OthersHeal = other.OthersHeal;
        Size = other.Size;
        Speed = other.Speed;
        Bounce = other.Bounce;
        EnemyHeight = other.EnemyHeight;
        Glow = other.Glow;
        Marks = other.Marks;
        Limit = other.Limit;
        UnderUi = other.UnderUi;
        NormalColor = other.NormalColor;
        DirectColor = other.DirectColor;
        CriticalColor = other.CriticalColor;
        CriticalDirectColor = other.CriticalDirectColor;
    }
}
