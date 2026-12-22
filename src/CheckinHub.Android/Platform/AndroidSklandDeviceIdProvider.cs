using System.Text.Json;
using CheckinHub.Core.Adapters;

namespace CheckinHub.Android.Platform;

/// <summary>
/// 森空岛设备标识（dId）提供器。
/// 参考开源实现 Yum0Rin/arknights-mcp（skland_client.py: get_did）与 ProbiusOfficial/Skland_API：
/// 服务端不校验 dId 真伪，只需本机生成一次并保持一致，因此不再加载 WebView 或官网脚本。
/// 与桌面端 SklandDeviceIdProvider 使用同一份缓存格式与 IDeviceIdSource 接口。
/// </summary>
public sealed class AndroidSklandDeviceIdProvider : IDeviceIdSource
{
    private static readonly TimeSpan Ttl = TimeSpan.FromDays(6);
    private readonly string _dataDirectory;
    private readonly string _cacheFile;
    private string? _cached;
    private DateTimeOffset _cachedAt;

    public AndroidSklandDeviceIdProvider(string dataDirectory)
    {
        _dataDirectory = dataDirectory;
        _cacheFile = Path.Combine(dataDirectory, "skland-device.json");
        LoadCache();
    }

    public void Invalidate()
    {
        _cached = null;
        _cachedAt = DateTimeOffset.MinValue;
        try
        {
            if (File.Exists(_cacheFile))
                File.Delete(_cacheFile);
        }
        catch
        {
            // 缓存删除失败不影响后续获取
        }
    }

    /// <summary>进入森空岛页面或打开登录弹窗时提前预热（本地生成，几乎无耗时）。</summary>
    public void WarmUp()
    {
        _ = GetAsync(CancellationToken.None);
    }

    public Task<string?> GetAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_cached != null && DateTimeOffset.UtcNow - _cachedAt < Ttl)
            return Task.FromResult<string?>(_cached);

        _cached = Guid.NewGuid().ToString("N");
        _cachedAt = DateTimeOffset.UtcNow;
        SaveCache();
        global::Android.Util.Log.Info("CHTiming", "skland deviceId generated locally");
        return Task.FromResult<string?>(_cached);
    }

    private void LoadCache()
    {
        try
        {
            if (!File.Exists(_cacheFile))
                return;
            using var doc = JsonDocument.Parse(File.ReadAllText(_cacheFile));
            var id = doc.RootElement.TryGetProperty("id", out var idNode) ? idNode.GetString() : null;
            var at = doc.RootElement.TryGetProperty("at", out var atNode) && atNode.TryGetInt64(out var ms)
                ? DateTimeOffset.FromUnixTimeMilliseconds(ms)
                : DateTimeOffset.MinValue;
            if (!string.IsNullOrWhiteSpace(id) && id!.Length >= 16 && DateTimeOffset.UtcNow - at < Ttl)
            {
                _cached = id;
                _cachedAt = at;
            }
        }
        catch
        {
            // 缓存损坏时忽略，重新生成
        }
    }

    private void SaveCache()
    {
        try
        {
            Directory.CreateDirectory(_dataDirectory);
            File.WriteAllText(_cacheFile, JsonSerializer.Serialize(new
            {
                id = _cached,
                at = _cachedAt.ToUnixTimeMilliseconds(),
            }));
        }
        catch
        {
            // 缓存写入失败不影响登录
        }
    }
}
