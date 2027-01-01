using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin.Services;
using Lumina.Excel;
using Action = Lumina.Excel.Sheets.Action;

namespace DamageWave.Names;

/// <summary>技の番号から、ゲームの表示言語での名前を引く。sheet は、技の表を開く関数。</summary>
internal sealed class ActionNames(Func<ExcelSheet<Action>> sheet, IPluginLog log)
{
    /// <summary>新しいコンテンツの技には、戦闘が始まるまで本当の名前が分からず、この目印で始まる仮の名前が入っている。</summary>
    private const string Unrevealed = "_rsv_";

    private readonly Dictionary<uint, string?> known = [];
    private bool failed;

    /// <summary>名前がない技や、まだ分からない技は null。</summary>
    public string? Of(uint actionId)
    {
        if (actionId == 0 || failed) return null;
        if (known.TryGetValue(actionId, out var name)) return name;
        try
        {
            var text = sheet().GetRowOrDefault(actionId)?.Name.ExtractText() ?? string.Empty;
            if (text.StartsWith(Unrevealed, StringComparison.Ordinal)) return null;
            name = string.Concat(text.Where(c => !char.IsControl(c))).Trim();
            return known[actionId] = name.Length > 0 ? name : null;
        }
        catch (Exception ex)
        {
            // 名前が引けなくても、数字はそのまま出す。
            failed = true;
            log.Error(ex, "Could not read the names of actions");
            return null;
        }
    }
}
