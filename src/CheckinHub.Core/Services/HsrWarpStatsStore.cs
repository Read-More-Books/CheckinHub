using System.Text.Json;
using CheckinHub.Core.Models;

namespace CheckinHub.Core.Services;

/// <summary>星铁官方统计快照本地存储：{dir}/hsr-official-{uid}.json；只保存统计，不含 Cookie/令牌/完整 authkey。</summary>
public sealed class HsrWarpStatsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        PropertyNameCaseInsensitive = true,
    };

    private readonly string _directory;

    public HsrWarpStatsStore(string directory) { _directory = directory; }
    public string DirectoryPath => _directory;

    public HsrWarpStatsSnapshot? Load(string uid)
    {
        var path = FilePath(uid);
        if (!File.Exists(path)) return null;
        try
        {
            var snapshot = JsonSerializer.Deserialize<HsrWarpStatsSnapshot>(File.ReadAllText(path), JsonOptions);
            return IsValid(snapshot) ? snapshot : null;
        }
        catch
        {
            return null;
        }
    }

    public void Save(HsrWarpStatsSnapshot snapshot)
    {
        if (!IsValid(snapshot)) return;
        Directory.CreateDirectory(_directory);
        var path = FilePath(snapshot.Uid);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(snapshot, JsonOptions));
        File.Move(tmp, path, overwrite: true);
    }

    public HsrWarpStatsSnapshot? LoadLatest()
    {
        if (!Directory.Exists(_directory)) return null;
        HsrWarpStatsSnapshot? latest = null;
        foreach (var file in Directory.EnumerateFiles(_directory, "hsr-official-*.json"))
        {
            try
            {
                var snapshot = JsonSerializer.Deserialize<HsrWarpStatsSnapshot>(File.ReadAllText(file), JsonOptions);
                if (!IsValid(snapshot)) continue;
                if (latest == null || snapshot!.FetchedAt > latest.FetchedAt) latest = snapshot;
            }
            catch
            {
                // 一个损坏文件不阻止读取其他账号的旧快照；原文件保持不动。
            }
        }
        return latest;
    }

    private static bool IsValid(HsrWarpStatsSnapshot? snapshot)
        => snapshot != null
           && snapshot.GameKey == "hsr"
           && snapshot.Source == "official_warp_stats"
           && snapshot.SchemaVersion == 1
           && !string.IsNullOrWhiteSpace(snapshot.Uid);

    private string FilePath(string uid)
    {
        var safeUid = new string((uid ?? string.Empty).Where(char.IsLetterOrDigit).ToArray());
        if (safeUid.Length == 0) safeUid = "unknown";
        return Path.Combine(_directory, $"hsr-official-{safeUid}.json");
    }
}
