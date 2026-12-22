using System.Text.Json;
using System.Text.Json.Serialization;
using CheckinHub.Core.Models;

namespace CheckinHub.Android;

/// <summary>一次签到运行（不保存任何 Cookie / Token），写入 data/history.jsonl。</summary>
public sealed class CheckinRun
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.Now;

    public DateTimeOffset EndedAt { get; set; } = DateTimeOffset.Now;

    public string Scope { get; set; } = string.Empty;

    public Community? Community { get; set; }

    public bool Stopped { get; set; }

    public List<CheckinOutcome> Outcomes { get; set; } = new();

    public string Summary
    {
        get
        {
            if (Outcomes.Count == 0)
                return "无签到结果";
            var accounts = Outcomes.Select(o => o.AccountId).Distinct().Count();
            var failed = Outcomes.Count(o => !o.Success);
            var settledAccounts = Outcomes.GroupBy(o => o.AccountId)
                .Count(g => g.All(o => o.Success));
            if (failed == 0)
                return $"{accounts} 个账号落定 · {Outcomes.Count} 项结果";
            return $"{accounts} 个账号 · {settledAccounts} 个落定 · {failed} 个失败项";
        }
    }
}

public sealed class HistoryStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly string _path;

    public HistoryStore(string dataDirectory)
    {
        Directory.CreateDirectory(dataDirectory);
        _path = Path.Combine(dataDirectory, "history.jsonl");
        Runs = Load();
    }

    public List<CheckinRun> Runs { get; private set; }

    private List<CheckinRun> Load()
    {
        var runs = new List<CheckinRun>();
        try
        {
            if (!File.Exists(_path))
                return runs;
            foreach (var line in File.ReadLines(_path))
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;
                try
                {
                    var run = JsonSerializer.Deserialize<CheckinRun>(line, JsonOptions);
                    if (run != null && run.StartedAt > DateTimeOffset.Now.AddDays(-90))
                        runs.Add(run);
                }
                catch
                {
                    // 单行损坏不影响其余记录
                }
            }
        }
        catch
        {
            // 读取失败时以空列表启动
        }

        runs = runs.OrderByDescending(r => r.StartedAt).Take(200).ToList();
        return runs;
    }

    public void Add(CheckinRun run)
    {
        Runs.Insert(0, run);
        if (Runs.Count > 200)
            Runs.RemoveRange(200, Runs.Count - 200);
        Save();
    }

    private void Save()
    {
        try
        {
            var temp = _path + ".tmp";
            using (var writer = new StreamWriter(temp, false, System.Text.Encoding.UTF8))
            {
                foreach (var run in Runs)
                    writer.WriteLine(JsonSerializer.Serialize(run, JsonOptions));
            }

            if (File.Exists(_path))
            {
                try
                {
                    File.Replace(temp, _path, null, true);
                }
                catch
                {
                    File.Move(temp, _path, true);
                }
            }
            else
            {
                File.Move(temp, _path);
            }
        }
        catch
        {
            // 历史写入失败不影响签到主流程
        }
    }
}
