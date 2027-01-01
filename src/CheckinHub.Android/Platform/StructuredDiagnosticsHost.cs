using CheckinHub.Core.Diagnostics;
using CheckinHub.Core.Net;
using Path = System.IO.Path;

namespace CheckinHub.Android.Platform;

/// <summary>
/// 应用级结构化读取诊断宿主：在应用私有 data/diagnostics 下保留最近若干次读取的脱敏诊断，
/// 并把 HttpUtil.TraceSink 接到同一个实例。开关由设置页写入 SharedPreferences（默认关闭）。
/// </summary>
public static class StructuredDiagnosticsHost
{
    public const string PrefKey = "gacha_diag_enabled";
    private static readonly object Sync = new();
    private static StructuredDiagnostics? _instance;

    public static bool Enabled => _instance?.Enabled ?? false;

    public static void Init(string dataDirectory, bool enabled)
    {
        try
        {
            lock (Sync)
            {
                if (_instance != null)
                {
                    _instance.Enabled = enabled;
                    return;
                }
                var directory = Path.Combine(dataDirectory, "diagnostics");
                var diagnostics = new StructuredDiagnostics(directory, enabled);
                _instance = diagnostics;
                StructuredDiagnostics.Current = diagnostics;
                HttpUtil.TraceSink = trace => diagnostics.OnHttpTrace(trace);
            }
        }
        catch
        {
            // 诊断初始化失败不能影响应用启动
        }
    }

    public static void SetEnabled(bool enabled)
    {
        lock (Sync)
        {
            if (_instance != null)
                _instance.Enabled = enabled;
            else if (StructuredDiagnostics.Current != null)
                StructuredDiagnostics.Current.Enabled = enabled;
        }
    }

    public static string BuildExportSection()
    {
        try
        {
            var instance = _instance ?? StructuredDiagnostics.Current;
            return instance == null ? string.Empty : instance.ExportText();
        }
        catch
        {
            return string.Empty;
        }
    }

    public static string ArchivePath => _instance?.FilePath ?? string.Empty;
}
