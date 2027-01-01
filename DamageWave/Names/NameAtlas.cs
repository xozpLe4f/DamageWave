using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Dalamud.Plugin.Services;
using DamageWave.Rendering;

namespace DamageWave.Names;

/// <summary>
/// 技の名前の画像。新しい名前が来るたびに、最近の名前と一緒に作り直す。
/// できるまでのわずかな間は、数字だけが出る。
/// </summary>
internal sealed class NameAtlas(ITextureProvider textures, IPluginLog log, Func<ILetters> load) : SheetAtlas<NameOrder, NameSheet>(textures, log, "action names")
{
    /// <summary>画像を残しておく名前の数。</summary>
    private const int Capacity = 32;

    private readonly IPluginLog log = log;

    /// <summary>最近の名前。新しいものほど後ろ。</summary>
    private readonly List<string> recent = [];

    /// <summary>最後に頼んだ画像に入っている名前と、その大きさ。</summary>
    private readonly HashSet<string> asked = [];
    private float askedPx;
    private volatile NamePainter? painter;
    private bool started;

    /// <summary>ゲームの文字を読み始める。使うと決まったときに呼ぶ。何度呼んでもよい。</summary>
    public void Start()
    {
        if (started) return;
        started = true;
        _ = Task.Run(() =>
        {
            try
            {
                painter = new NamePainter(load());
            }
            catch (Exception ex)
            {
                // 名前が出せなくても、数字はそのまま出す。
                log.Error(ex, "Could not read the letters of the game; action names will not be shown");
            }
        });
    }

    /// <summary>この名前を px の大きさで出したい。戻り値は、名前の幅(文字の大きさに対する比)。まだ出せなければ 0。</summary>
    public float Want(string name, float px)
    {
        if (painter is not { } ready) return 0f;
        var width = ready.Measure(name);
        if (width <= 0f) return 0f;

        recent.Remove(name);
        recent.Add(name);
        if (recent.Count > Capacity) recent.RemoveAt(0);
        if (px == askedPx && asked.Contains(name)) return width;

        askedPx = px;
        asked.Clear();
        asked.UnionWith(recent);
        Request(new NameOrder(px, string.Join('\n', recent)));
        return width;
    }

    protected override NameSheet Build(NameOrder order) => painter!.Build(order);
}
