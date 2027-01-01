using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CheckinHub.Core.Diagnostics;

/// <summary>一条脱敏的结构化诊断记录。空字段不写入 JSON；绝不放凭据、Cookie、手机号或 UID。</summary>
public sealed class DiagnosticEntry
{
    public string? At { get; set; }
    public string? Kind { get; set; }
    public string? Run { get; set; }
    public string? Game { get; set; }
    public string? Interface { get; set; }
    public int? Http { get; set; }
    public string? Code { get; set; }
    public string? Message { get; set; }
    public int? Items { get; set; }
    public bool? HasMore { get; set; }
    public string? Cursor { get; set; }
    public List<string>? Fields { get; set; }
    public Dictionary<string, string>? Query { get; set; }
    public List<string>? Flags { get; set; }
    public string? PoolType { get; set; }
    public string? PoolId { get; set; }
    public string? PoolName { get; set; }
    public string? Category { get; set; }
    public string? ResourceId { get; set; }
    public string? ItemName { get; set; }
    public string? ItemTime { get; set; }
    public string? Branch { get; set; }
    public string? Note { get; set; }
    public string? ErrorType { get; set; }
    public long? Ms { get; set; }
}

/// <summary>一次读取（或一段 API 会话）对应的诊断记录集合。</summary>
public sealed class DiagnosticRun
{
    public string Id { get; set; } = string.Empty;
    public string Game { get; set; } = string.Empty;
    public string StartedAt { get; set; } = string.Empty;
    public List<DiagnosticEntry> Entries { get; set; } = new();
}

/// <summary>
/// 本地可关闭的结构化诊断：环形保留最近若干次读取，写入应用私有目录的 gacha-diagnostics.json。
/// 仅记录脱敏元数据（接口主机/路径、HTTP/业务码、条目数、字段名、官方卡池/物品 ID、判定分支）；
/// 不记录请求头/查询串值、Cookie、令牌、手机号、UID 或响应正文。写入失败静默忽略，不影响业务。
/// </summary>
public sealed class StructuredDiagnostics
{
    public const int SchemaVersion = 1;
    public const int DefaultMaxRuns = 6;
    public const int DefaultMaxEntriesPerRun = 1200;
    private const string ArchiveFileName = "gacha-diagnostics.json";

    /// <summary>应用级实例；测试可忽略。Android 启动时配置并开启 HttpUtil.TraceSink；未配置时诊断关闭。</summary>
    public static StructuredDiagnostics? Current { get; set; }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly string _directory;
    private readonly string _file;
    private readonly int _maxRuns;
    private readonly int _maxEntriesPerRun;
    private readonly object _gate = new();
    private readonly List<DiagnosticRun> _runs = new();
    private bool _loaded;
    private string? _currentRunId;
    private string? _ambientRunId;
    private int _sequence;

    public StructuredDiagnostics(string directory, bool enabled = false, int maxRuns = DefaultMaxRuns, int maxEntriesPerRun = DefaultMaxEntriesPerRun)
    {
        _directory = string.IsNullOrWhiteSpace(directory) ? Path.Combine(Path.GetTempPath(), "checkinhub-diagnostics") : directory;
        _file = Path.Combine(_directory, ArchiveFileName);
        _maxRuns = Math.Max(1, maxRuns);
        _maxEntriesPerRun = Math.Max(16, maxEntriesPerRun);
        Enabled = enabled;
    }

    public bool Enabled { get; set; }

    public string FilePath => _file;

    public string? CurrentRunId { get { lock (_gate) return _currentRunId; } }

    private sealed class Archive
    {
        public int Version { get; set; } = SchemaVersion;
        public List<DiagnosticRun> Runs { get; set; } = new();
    }

    /// <summary>开始一次明确的读取（例如一次抽卡同步）；之后的 HTTP 与判定记录归入该 run。</summary>
    public void BeginRun(string game)
    {
        if (!Enabled) return;
        lock (_gate)
        {
            try
            {
                EnsureLoaded();
                var now = DateTimeOffset.Now;
                var id = "run-" + now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + "-" + (++_sequence).ToString(CultureInfo.InvariantCulture);
                _runs.Add(new DiagnosticRun
                {
                    Id = id,
                    Game = ApiTraceRedactor.SanitizeDisplay(game, 24),
                    StartedAt = FormatNow(now),
                });
                TrimRuns();
                _currentRunId = id;
                Save();
            }
            catch
            {
                // 诊断失败不影响业务
            }
        }
    }

    public void EndRun()
    {
        lock (_gate)
        {
            _currentRunId = null;
        }
    }

    /// <summary>记录一条已构造好的脱敏条目。Kind=http 且未 BeginRun 时归入本次会话的 API 环境记录。</summary>
    public void Add(DiagnosticEntry? entry)
    {
        if (!Enabled || entry == null) return;
        lock (_gate)
        {
            if (!AddCore(entry)) return;
            Save();
        }
    }

    public void AddRange(IEnumerable<DiagnosticEntry>? entries)
    {
        if (!Enabled || entries == null) return;
        lock (_gate)
        {
            var any = false;
            foreach (var entry in entries)
            {
                if (entry == null) continue;
                if (AddCore(entry)) any = true;
            }
            if (any) Save();
        }
    }

    /// <summary>HttpUtil.TraceSink 的入口：把一次 HTTP 往返的脱敏摘要转成诊断条目。</summary>
    public void OnHttpTrace(ApiTrace? trace)
    {
        if (!Enabled || trace == null) return;
        Add(FromTrace(trace));
    }

    public static DiagnosticEntry FromTrace(ApiTrace trace)
    {
        var entry = new DiagnosticEntry
        {
            Kind = "http",
            Interface = trace.Interface,
            Http = trace.StatusCode > 0 ? trace.StatusCode : null,
            Code = NullIfEmpty(trace.Code),
            Message = NullIfEmpty(trace.Message),
            Items = trace.Items,
            Fields = trace.FieldNames.Count > 0 ? trace.FieldNames.ToList() : null,
            Query = trace.Query.Count > 0 ? new Dictionary<string, string>(trace.Query) : null,
            Flags = trace.Flags.Count > 0 ? trace.Flags.ToList() : null,
            ErrorType = NullIfEmpty(trace.ErrorType),
            Branch = trace.NetworkError ? "http_network_error" : null,
            Ms = trace.DurationMs,
        };
        if (trace.Query.TryGetValue("gacha_type", out var gt) && gt.Length > 0) entry.PoolType = gt;
        if (trace.Query.TryGetValue("pool_type", out var pt) && pt.Length > 0) entry.PoolType = pt;
        if (trace.Query.TryGetValue("category", out var cat) && cat.Length > 0) entry.Category = cat;
        return entry;
    }

    /// <summary>只读快照，供界面/导出/测试读取；返回副本，调用方不能改动内部状态。</summary>
    public List<DiagnosticRun> Snapshot()
    {
        lock (_gate)
        {
            EnsureLoaded();
            return _runs.Select(r => new DiagnosticRun
            {
                Id = r.Id,
                Game = r.Game,
                StartedAt = r.StartedAt,
                Entries = r.Entries.Select(CloneEntry).ToList(),
            }).ToList();
        }
    }

    public string ExportText(int maxRuns = 0)
    {
        var runs = Snapshot();
        if (maxRuns > 0 && runs.Count > maxRuns) runs = runs.Skip(runs.Count - maxRuns).ToList();
        var sb = new StringBuilder(4096);
        sb.AppendLine("== 结构化接口／判定诊断（脱敏） ==");
        sb.AppendLine("文件：diagnostics/" + ArchiveFileName + " · 开关：" + (Enabled ? "开启" : "关闭") + " · 保留最近 " + _maxRuns + " 次读取 · 当前 " + runs.Count + " 次 / " + runs.Sum(r => r.Entries.Count) + " 条");
        sb.AppendLine("说明：只记接口主机/路径、HTTP/业务码、返回条目数、字段名、官方卡池/物品 ID 与判定分支；不记录令牌、Cookie、手机号、UID、请求头值或响应正文。");
        foreach (var run in runs)
        {
            sb.AppendLine("[read] id=" + run.Id + " game=" + run.Game + " started=" + run.StartedAt + " entries=" + run.Entries.Count.ToString(CultureInfo.InvariantCulture));
            foreach (var e in run.Entries)
                sb.AppendLine("  " + FormatEntry(e));
        }
        return sb.ToString();
    }

    public void Clear()
    {
        lock (_gate)
        {
            _runs.Clear();
            _loaded = true;
            _currentRunId = null;
            _ambientRunId = null;
            try { if (File.Exists(_file)) File.Delete(_file); } catch { /* ignore */ }
        }
    }

    private bool AddCore(DiagnosticEntry entry)
    {
        try
        {
            EnsureLoaded();
            if (string.IsNullOrEmpty(entry.At)) entry.At = FormatNow(DateTimeOffset.Now);
            var run = ResolveRun(entry);
            entry.Run = run.Id;
            if (string.IsNullOrEmpty(entry.Game)) entry.Game = run.Game;
            run.Entries.Add(entry);
            if (run.Entries.Count > _maxEntriesPerRun)
                run.Entries.RemoveRange(0, run.Entries.Count - _maxEntriesPerRun);
            TrimRuns();
            return true;
        }
        catch
        {
            return false;
        }
    }

    private DiagnosticRun ResolveRun(DiagnosticEntry entry)
    {
        if (!string.IsNullOrEmpty(_currentRunId))
        {
            var current = _runs.FirstOrDefault(r => r.Id == _currentRunId);
            if (current != null) return current;
            _currentRunId = null;
        }
        if (!string.IsNullOrEmpty(_ambientRunId))
        {
            var ambient = _runs.FirstOrDefault(r => r.Id == _ambientRunId);
            if (ambient != null) return ambient;
            _ambientRunId = null;
        }
        var now = DateTimeOffset.Now;
        var id = "api-" + now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + (++_sequence).ToString(CultureInfo.InvariantCulture);
        var run = new DiagnosticRun { Id = id, Game = "api", StartedAt = FormatNow(now) };
        _runs.Add(run);
        _ambientRunId = id;
        TrimRuns();
        return run;
    }

    private void TrimRuns()
    {
        if (_runs.Count > _maxRuns)
            _runs.RemoveRange(0, _runs.Count - _maxRuns);
    }

    private void EnsureLoaded()
    {
        if (_loaded) return;
        _loaded = true;
        try
        {
            if (!File.Exists(_file)) return;
            var text = File.ReadAllText(_file, Encoding.UTF8);
            var archive = JsonSerializer.Deserialize<Archive>(text, JsonOptions);
            if (archive?.Runs == null) return;
            _runs.Clear();
            foreach (var run in archive.Runs)
            {
                if (run == null) continue;
                run.Entries ??= new List<DiagnosticEntry>();
                if (run.Entries.Count > _maxEntriesPerRun)
                    run.Entries.RemoveRange(0, run.Entries.Count - _maxEntriesPerRun);
                _runs.Add(run);
            }
            TrimRuns();
        }
        catch
        {
            // 损坏的诊断文件不影响业务；下次保存时覆盖。
            _runs.Clear();
        }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(_directory);
            var archive = new Archive { Version = SchemaVersion, Runs = _runs };
            var json = JsonSerializer.Serialize(archive, JsonOptions);
            var tmp = _file + ".tmp";
            File.WriteAllText(tmp, json, new UTF8Encoding(false));
            File.Move(tmp, _file, true);
        }
        catch
        {
            // 写入失败静默忽略
        }
    }

    private static DiagnosticEntry CloneEntry(DiagnosticEntry e) => new()
    {
        At = e.At, Kind = e.Kind, Run = e.Run, Game = e.Game, Interface = e.Interface, Http = e.Http, Code = e.Code,
        Message = e.Message, Items = e.Items, HasMore = e.HasMore, Cursor = e.Cursor,
        Fields = e.Fields?.ToList(), Query = e.Query == null ? null : new Dictionary<string, string>(e.Query),
        Flags = e.Flags?.ToList(), PoolType = e.PoolType, PoolId = e.PoolId, PoolName = e.PoolName, Category = e.Category,
        ResourceId = e.ResourceId, ItemName = e.ItemName, ItemTime = e.ItemTime, Branch = e.Branch, Note = e.Note,
        ErrorType = e.ErrorType, Ms = e.Ms,
    };

    private static string FormatEntry(DiagnosticEntry e)
    {
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(e.At)) parts.Add("time=" + e.At);
        if (!string.IsNullOrEmpty(e.Kind)) parts.Add("kind=" + e.Kind);
        if (!string.IsNullOrEmpty(e.Interface)) parts.Add("if=" + e.Interface);
        if (e.Http.HasValue) parts.Add("http=" + e.Http.Value.ToString(CultureInfo.InvariantCulture));
        if (!string.IsNullOrEmpty(e.Code)) parts.Add("code=" + e.Code);
        if (e.Ms.HasValue) parts.Add("ms=" + e.Ms.Value.ToString(CultureInfo.InvariantCulture));
        if (e.Items.HasValue) parts.Add("items=" + e.Items.Value.ToString(CultureInfo.InvariantCulture));
        if (e.HasMore.HasValue) parts.Add("hasMore=" + (e.HasMore.Value ? "true" : "false"));
        if (!string.IsNullOrEmpty(e.Cursor)) parts.Add("cursor=" + e.Cursor);
        if (!string.IsNullOrEmpty(e.PoolType)) parts.Add("poolType=" + e.PoolType);
        if (!string.IsNullOrEmpty(e.PoolId)) parts.Add("poolId=" + e.PoolId);
        if (!string.IsNullOrEmpty(e.PoolName)) parts.Add("poolName=" + Quote(e.PoolName));
        if (!string.IsNullOrEmpty(e.Category)) parts.Add("category=" + e.Category);
        if (!string.IsNullOrEmpty(e.ResourceId)) parts.Add("resourceId=" + e.ResourceId);
        if (!string.IsNullOrEmpty(e.ItemName)) parts.Add("item=" + Quote(e.ItemName));
        if (!string.IsNullOrEmpty(e.ItemTime)) parts.Add("itemTime=" + Quote(e.ItemTime));
        if (!string.IsNullOrEmpty(e.Branch)) parts.Add("branch=" + e.Branch);
        if (!string.IsNullOrEmpty(e.ErrorType)) parts.Add("errorType=" + e.ErrorType);
        if (!string.IsNullOrEmpty(e.Message)) parts.Add("msg=" + Quote(e.Message));
        if (e.Flags != null && e.Flags.Count > 0) parts.Add("flags=[" + string.Join(",", e.Flags) + "]");
        if (e.Fields != null && e.Fields.Count > 0) parts.Add("fields=[" + string.Join(",", e.Fields) + "]");
        if (e.Query != null && e.Query.Count > 0) parts.Add("query={" + string.Join(",", e.Query.Select(kv => kv.Key + "=" + kv.Value)) + "}");
        if (!string.IsNullOrEmpty(e.Note)) parts.Add("note=" + Quote(e.Note));
        return string.Join(" ", parts);
    }

    private static string Quote(string value) => "\"" + value.Replace("\"", "'") + "\"";

    private static string FormatNow(DateTimeOffset now) => now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);

    private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;
}
