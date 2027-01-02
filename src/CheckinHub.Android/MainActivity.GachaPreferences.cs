using CheckinHub.Core.Models;
using CheckinHub.Core.Services;

namespace CheckinHub.Android;

// v3.15：抽卡页的展开/折叠是用户选择，不是一次性临时状态。
// 重启后恢复：各卡池完整逐抽是否展开、森空岛分类是否折叠、星铁卡池/明细是否折叠、
// 各「最近五星/最近出金」面板是否折叠。只保存布尔/键名，不含任何抽卡记录或凭据。
public partial class MainActivity
{
    private const string GachaUiPrefPrefix = "gacha_ui_v1_";
    private bool _gachaUiPreferencesLoaded;

    private void EnsureGachaUiPreferencesLoaded()
    {
        if (_gachaUiPreferencesLoaded) return;
        _gachaUiPreferencesLoaded = true;
        RestoreGachaUiSet("expanded_records", _gachaExpandedRecords);
        RestoreGachaUiSet("collapsed_categories", _gachaCollapsedCategories);
        RestoreGachaUiSet("collapsed_recent", _gachaCollapsedRecent);
        RestoreGachaUiSet("hsr_expanded_types", _hsrStatsExpandedTypes);
        RestoreGachaUiSet("hsr_collapsed_types", _hsrStatsCollapsedTypes);
    }

    private void RestoreGachaUiSet(string name, HashSet<string> target)
    {
        try
        {
            var raw = _prefs.GetString(GachaUiPrefPrefix + name, string.Empty) ?? string.Empty;
            foreach (var item in raw.Split('\u001f', StringSplitOptions.RemoveEmptyEntries))
                if (!string.IsNullOrWhiteSpace(item)) target.Add(item);
        }
        catch { }
    }

    private void PersistGachaUiSet(string name, IEnumerable<string> values)
    {
        try
        {
            var raw = string.Join("\u001f", values.OrderBy(v => v, StringComparer.Ordinal));
            _prefs.Edit()!.PutString(GachaUiPrefPrefix + name, raw)!.Apply();
        }
        catch { }
    }

    private static bool GachaDisplayRulesCanOpen(string gameKey, int rank)
        => GachaDisplayRules.CanOpenLargeArtwork(gameKey, rank);
}
