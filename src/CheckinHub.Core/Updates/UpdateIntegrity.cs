using System.Text.Json.Nodes;

namespace CheckinHub.Core.Updates;

/// <summary>v1.5: 与发行版附件一起公开的完整性清单。只信任官方 HTTPS Release 附件中的值；它约束大小、哈希和版本代码。</summary>
public sealed record UpdateIntegrity(string Version, long VersionCode, string ApkName, long Size, string Sha256);

public static class UpdateIntegrityParser
{
    public const string ManifestAssetName = "CheckinHub-update.json";
    public const int Schema = 1;

    /// <summary>解析清单并逐项绑定到本次选中的发行标签与 APK 文件名；任一字段不合法都不返回可安装值。</summary>
    public static UpdateIntegrity? Parse(string json, string expectedVersion, string expectedApkName, out string error)
    {
        error = string.Empty;
        try
        {
            if (JsonNode.Parse(json) is not JsonObject root)
            {
                error = "完整性清单不是 JSON 对象";
                return null;
            }
            var schema = ReadLong(root["schema"]);
            if (schema != Schema)
            {
                error = $"不支持的完整性清单版本（schema={schema?.ToString() ?? "缺失"}）";
                return null;
            }
            var version = root["version"]?.ToString()?.Trim() ?? string.Empty;
            var wanted = expectedVersion.Trim().TrimStart('v', 'V');
            if (!string.Equals(version, wanted, StringComparison.OrdinalIgnoreCase))
            {
                error = $"清单版本（{version}）与发布版本（{wanted}）不一致";
                return null;
            }
            var code = ReadLong(root["versionCode"]);
            if (code is null or <= 0 or > int.MaxValue)
            {
                error = "清单 versionCode 缺失或不合法";
                return null;
            }
            var apkName = root["apk"]?.ToString()?.Trim() ?? string.Empty;
            if (!string.Equals(apkName, expectedApkName, StringComparison.OrdinalIgnoreCase))
            {
                error = $"清单 APK 文件名（{apkName}）与本次发布附件（{expectedApkName}）不一致";
                return null;
            }
            var size = ReadLong(root["size"]);
            if (size is null or <= 0)
            {
                error = "清单 APK 大小缺失或不合法";
                return null;
            }
            var hash = (root["sha256"]?.ToString() ?? string.Empty).Trim().ToLowerInvariant();
            if (hash.Length != 64 || hash.Any(c => !Uri.IsHexDigit(c)))
            {
                error = "清单 SHA-256 缺失或格式不正确";
                return null;
            }
            return new UpdateIntegrity(version, code.Value, apkName, size.Value, hash);
        }
        catch (Exception ex)
        {
            error = "完整性清单无法读取：" + ex.Message;
            return null;
        }
    }

    private static long? ReadLong(JsonNode? node)
    {
        if (node is not JsonValue value)
            return null;
        try
        {
            if (value.TryGetValue<long>(out var l)) return l;
            if (value.TryGetValue<int>(out var i)) return i;
        }
        catch
        {
            // 非数字字段统一按缺失处理。
        }
        return null;
    }
}
