using System.Text.Json;
using CheckinHub.Core.Models;

namespace CheckinHub.Core.Services;

/// <summary>抽卡记录本地存储：{dir}/{gameKey}-{uid}.json，不保存 authkey。</summary>
public sealed class GachaRecordStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        PropertyNameCaseInsensitive = true,
    };

    private readonly string _directory;

    public GachaRecordStore(string directory)
    {
        _directory = directory;
    }

    public string DirectoryPath => _directory;

    public GachaStoredData? Load(string gameKey, string uid)
    {
        var path = FilePath(gameKey, uid);
        if (!File.Exists(path))
            return null;
        try
        {
            var text = File.ReadAllText(path);
            var data = JsonSerializer.Deserialize<GachaStoredData>(text, JsonOptions);
            if (data == null)
                return null;
            data.GameKey = gameKey;
            data.Uid = uid;
            data.Records ??= new List<GachaRecord>();
            return data;
        }
        catch
        {
            return null;
        }
    }

    public void Save(GachaStoredData data)
    {
        if (string.IsNullOrWhiteSpace(data.Uid))
            return;
        System.IO.Directory.CreateDirectory(_directory);
        var path = FilePath(data.GameKey, data.Uid);
        var tmp = path + ".tmp";
        var json = JsonSerializer.Serialize(data, JsonOptions);
        File.WriteAllText(tmp, json);
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>读回本机全部 UID 的档案，供完整备份导出；只有记录副本，不含授权链接或 Cookie。</summary>
    public List<GachaStoredData> LoadAll()
    {
        var result = new List<GachaStoredData>();
        if (!System.IO.Directory.Exists(_directory))
            return result;
        foreach (var file in System.IO.Directory.EnumerateFiles(_directory, "*.json").OrderBy(f => f, StringComparer.Ordinal))
        {
            if (file.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                continue;
            try
            {
                var text = File.ReadAllText(file);
                var data = JsonSerializer.Deserialize<GachaStoredData>(text, JsonOptions);
                if (data == null)
                    continue;
                data.Records ??= new List<GachaRecord>();
                if (string.IsNullOrWhiteSpace(data.GameKey) || GachaGameCatalog.Get(data.GameKey) == null)
                    continue;
                if (string.IsNullOrWhiteSpace(data.Uid))
                    continue;
                result.Add(data);
            }
            catch
            {
                // 一个损坏文件不阻止其余本机记录被备份；原文件保持不动。
            }
        }
        return result;
    }

    public GachaStoredData? LoadLatest(string gameKey)
    {
        if (!System.IO.Directory.Exists(_directory))
            return null;
        GachaStoredData? latest = null;
        foreach (var file in System.IO.Directory.EnumerateFiles(_directory, gameKey + "-*.json"))
        {
            try
            {
                var text = File.ReadAllText(file);
                var data = JsonSerializer.Deserialize<GachaStoredData>(text, JsonOptions);
                if (data == null)
                    continue;
                data.GameKey = gameKey;
                data.Records ??= new List<GachaRecord>();
                if (latest == null || data.UpdatedAt > latest.UpdatedAt)
                    latest = data;
            }
            catch
            {
                // 忽略损坏文件
            }
        }
        return latest;
    }

    private string FilePath(string gameKey, string uid)
    {
        var safeUid = new string(uid.Where(char.IsLetterOrDigit).ToArray());
        if (safeUid.Length == 0)
            safeUid = "unknown";
        return Path.Combine(_directory, $"{gameKey}-{safeUid}.json");
    }
}