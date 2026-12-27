using System.Text.Json;
using System.Text.Json.Serialization;
using CheckinHub.Core.Models;

namespace CheckinHub.Core.Services;

/// <summary>
/// 上次成功读取的资源 / 活动 / 卡池与战绩快照，仅用于离线或刷新失败时原样显示并标注读取时间。
/// 只包含已经展示给用户的普通游戏数据，不包含 Cookie、Token、请求头或临时授权。
/// </summary>
public sealed class ContentCacheDocument
{
    public int Version { get; set; } = 1;
    public List<GameInfoSnapshot> Info { get; set; } = new();
    public List<BattleRecordSnapshot> Battle { get; set; } = new();
}

/// <summary>content-cache.json 的原子读写；损坏或缺失时回退为空缓存，不影响其他文件。</summary>
public sealed class ContentCacheStore
{
    public const string FileName = "content-cache.json";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly string _path;

    public ContentCacheStore(string dataDirectory)
    {
        Directory.CreateDirectory(dataDirectory);
        _path = Path.Combine(dataDirectory, FileName);
    }

    public ContentCacheDocument Load()
    {
        try
        {
            if (!File.Exists(_path)) return new ContentCacheDocument();
            var loaded = JsonSerializer.Deserialize<ContentCacheDocument>(File.ReadAllText(_path), JsonOptions);
            if (loaded == null || loaded.Version != 1) return new ContentCacheDocument();
            loaded.Info ??= new();
            loaded.Battle ??= new();
            return loaded;
        }
        catch
        {
            return new ContentCacheDocument();
        }
    }

    public void Save(ContentCacheDocument document)
    {
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(document, JsonOptions));
        File.Move(tmp, _path, overwrite: true);
    }
}
