using System;
using System.Collections.Generic;
using Dalamud.Game;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace DamageWave.Capture;

/// <summary>継続ダメージを与える効果の番号。ゲームのデータには目印がないので、日本語の説明文で見分ける。</summary>
internal static class DotStatuses
{
    /// <summary>敵に付ける、不利な効果の区分。</summary>
    private const byte Harmful = 2;

    /// <summary>読めなければ空。そのときは、継続ダメージに付いてくる番号だけで判定する。</summary>
    public static HashSet<uint> Load(IDataManager data, IPluginLog log)
    {
        var found = new HashSet<uint>();
        try
        {
            foreach (var status in data.GetExcelSheet<Status>(ClientLanguage.Japanese))
            {
                if (status.StatusCategory != Harmful) continue;
                var text = status.Description.ExtractText();
                if (text.Contains("徐々に失われ", StringComparison.Ordinal) || text.Contains("継続ダメージ", StringComparison.Ordinal)) found.Add(status.RowId);
            }
        }
        catch (Exception ex)
        {
            log.Error(ex, "Could not read the damage-over-time effects");
        }

        log.Information("Knows {Count} damage-over-time effects", found.Count);
        return found;
    }
}
