using System.Globalization;
using System.Text;
using CheckinHub.Core.Models;

namespace CheckinHub.Core.Services;

/// <summary>鸣潮记录 CSV 导出：只写本机已确认的抽卡字段，永不读取任何网页/会话/临时授权。</summary>
public static class WuwaGachaCsv
{
    public const string Header = "uid,pool_type,pool_name,item_name,item_type,rarity,time,resource_id";

    public static string Build(IEnumerable<GachaStoredData> stored)
    {
        var rows = new List<string> { Header };
        var poolOrder = GachaGameCatalog.Get("wuwa")!.Pools.Select((p, i) => (p.PoolType, i)).ToDictionary(x => x.PoolType, x => x.i);
        foreach (var set in (stored ?? Enumerable.Empty<GachaStoredData>()).Where(s => s.GameKey == "wuwa").OrderBy(s => s.Uid, StringComparer.Ordinal))
        {
            foreach (var r in set.Records.OrderBy(r => poolOrder.GetValueOrDefault(r.PoolType, 99)).ThenBy(r => r.Time, StringComparer.Ordinal))
            {
                rows.Add(string.Join(",", new[]
                {
                    Cell(set.Uid), Cell(r.PoolType), Cell(GachaGameCatalog.PoolLabel("wuwa", r.PoolType)), Cell(r.Name),
                    Cell(r.ItemType), Cell(r.Rank.ToString(CultureInfo.InvariantCulture)), Cell(r.Time), Cell(r.ResourceId),
                }));
            }
        }
        return string.Join("\n", rows) + "\n";
    }

    /// <summary>UTF-8 BOM 帮助表格软件识别中文；文件经用户选择的系统目的地写出，不额外申请存储权限。</summary>
    public static byte[] ToUtf8Bytes(string csv)
    {
        var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
        var body = encoding.GetBytes(csv);
        var preamble = encoding.GetPreamble();
        // GetBytes 不带 BOM，GetPreamble 要显式拼在文件最前面（表格软件才识别中文）。
        return preamble.Length == 0 ? body : preamble.Concat(body).ToArray();
    }

    private static string Cell(string? raw)
    {
        var text = raw ?? string.Empty;
        // 防电子表格公式注入：来自接口的文本若以公式触发符开头，当纯文本导出。数字 uid 等不受影响。
        if (text.Length > 0 && (text[0] is '=' or '+' or '-' or '@' or '\t' or '\r'))
            text = "'" + text;
        if (text.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0)
            return "\"" + text.Replace("\"", "\"\"") + "\"";
        return text;
    }
}
