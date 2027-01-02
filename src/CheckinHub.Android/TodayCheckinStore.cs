using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CheckinHub.Core.Models;

namespace CheckinHub.Android;

/// <summary>单条「今日已完成」记录，只保存服务端明确确认成功的项。</summary>
public sealed class TodayCompletionItem
{
    public string AccountId { get; set; } = string.Empty;

    public Community Community { get; set; }

    public string Step { get; set; } = string.Empty;

    public string Game { get; set; } = string.Empty;

    public string Role { get; set; } = string.Empty;

    public string LocalDate { get; set; } = string.Empty;

    public DateTimeOffset ConfirmedAt { get; set; }

    public bool AlreadySigned { get; set; }

    /// <summary>服务端返回的完成状态：completed 或 already_completed。</summary>
    public string ServerStatus { get; set; } = string.Empty;

    /// <summary>服务端返回的完成依据（接口结果文案）。</summary>
    public string Evidence { get; set; } = string.Empty;

    public string Rewards { get; set; } = string.Empty;

    public string Progress { get; set; } = string.Empty;

    public string RunId { get; set; } = string.Empty;
}

public sealed class TodayAccountRecord
{
    public string LocalDate { get; set; } = string.Empty;

    public Dictionary<string, TodayCompletionItem> Completed { get; set; } = new();

    /// <summary>最近一次运行覆盖的目标项（含失败项），用于无勾选角色的社区判断是否全部完成。</summary>
    public Dictionary<string, string> Expected { get; set; } = new();

    /// <summary>最近一次运行中明确失败/超时/状态不明的项，一律不算完成。</summary>
    public Dictionary<string, string> Unconfirmed { get; set; } = new();

    public ActiveCheckinLease? ActiveRun { get; set; }

    /// <summary>用户确认今天已在官方 App 手动完成签到的时间；不是服务端确认，仅用于当天避免重复自动签到。</summary>
    public DateTimeOffset? ManuallyCompletedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class ActiveCheckinLease
{
    public string RunId { get; set; } = string.Empty;

    public int ProcessId { get; set; }

    public DateTimeOffset StartedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }
}

/// <summary>当天完成台账中单个账号的事实摘要；只读展示，不凭摘要推断未完成项已成功。</summary>
public readonly record struct TodayAccountStatus(bool HasEvidence, bool IsComplete, bool AllAlreadySigned, bool HasFailure, bool HasProgress)
{
    public static readonly TodayAccountStatus NoEvidence = new(false, false, false, false, false);
}

public sealed class AccountRunLease : IDisposable
{
    private readonly SemaphoreSlim _gate;
    private int _disposed;

    internal AccountRunLease(SemaphoreSlim gate) => _gate = gate;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
            _gate.Release();
    }
}

/// <summary>
/// 签到确认与去重存储：按本地日期保存账号 + 角色 + 游戏的「今日已完成」项。
/// 写入使用进程内锁 + 文件锁 + 临时文件原子替换，按幂等 key 合并，避免并发覆盖与异常退出写入半截文件。
/// </summary>
public sealed class TodayCheckinStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly ConcurrentDictionary<string, SemaphoreSlim> FileGates = new();
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> AccountGates = new();

    private static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(5);

    private readonly string _path;
    private readonly string _lockPath;
    private readonly string _backupPath;

    public TodayCheckinStore(string dataDirectory)
    {
        Directory.CreateDirectory(dataDirectory);
        _path = Path.Combine(dataDirectory, "today-checkin.json");
        _lockPath = _path + ".lock";
        _backupPath = _path + ".bak";
        CleanupStaleTempFiles(dataDirectory);
    }

    public static string LocalDateKey(DateTimeOffset? now = null)
        => (now ?? DateTimeOffset.Now).LocalDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public Dictionary<string, TodayAccountRecord> LoadToday()
    {
        try
        {
            var document = ReadDocument();
            var today = LocalDateKey();
            var result = new Dictionary<string, TodayAccountRecord>();
            foreach (var pair in document.Accounts)
            {
                var record = pair.Value;
                if (record == null || record.LocalDate != today)
                    continue;
                NormalizeRecord(record);
                result[pair.Key] = record;
            }

            return result;
        }
        catch
        {
            return new Dictionary<string, TodayAccountRecord>();
        }
    }

    public AccountRunLease? TryAcquireAccountRun(string accountId, string runId)
    {
        var gateKey = _path + "\u001f" + accountId;
        var gate = AccountGates.GetOrAdd(gateKey, _ => new SemaphoreSlim(1, 1));
        if (!gate.Wait(0))
            return null;

        try
        {
            var acquired = Mutate((document, now) =>
            {
                var today = LocalDateKey(now);
                var record = GetOrCreateRecord(document, accountId, today, now);
                if (record.ActiveRun != null
                    && !string.IsNullOrEmpty(record.ActiveRun.RunId)
                    && record.ActiveRun.RunId != runId
                    && IsLeaseActive(record.ActiveRun, now))
                {
                    return (false, false);
                }

                record.ActiveRun = new ActiveCheckinLease
                {
                    RunId = runId,
                    ProcessId = Environment.ProcessId,
                    StartedAt = now,
                    ExpiresAt = now.Add(LeaseDuration),
                };
                record.UpdatedAt = now;
                return (true, true);
            });

            if (!acquired)
            {
                gate.Release();
                return null;
            }

            return new AccountRunLease(gate);
        }
        catch
        {
            gate.Release();
            throw;
        }
    }

    public bool CommitAccountRun(AccountRecord account, string runId, IReadOnlyList<CheckinOutcome> outcomes)
    {
        return Mutate((document, now) =>
        {
            var today = LocalDateKey(now);
            var record = GetOrCreateRecord(document, account.Id, today, now);
            if (record.ActiveRun != null
                && !string.IsNullOrEmpty(record.ActiveRun.RunId)
                && record.ActiveRun.RunId != runId)
            {
                return (false, false);
            }

            foreach (var outcome in outcomes)
            {
                var step = Normalize(outcome.Step);
                var game = Normalize(outcome.Game);
                var role = CanonicalRole(account, outcome);
                var key = ItemKey(account.Id, step, game, role);
                record.Expected[key] = DescribeTarget(step, game, role);

                if (outcome.Success)
                {
                    record.Unconfirmed.Remove(key);
                    record.Completed[key] = new TodayCompletionItem
                    {
                        AccountId = account.Id,
                        Community = outcome.Community,
                        Step = step,
                        Game = game,
                        Role = role,
                        LocalDate = today,
                        ConfirmedAt = now,
                        AlreadySigned = outcome.AlreadySigned,
                        ServerStatus = outcome.AlreadySigned ? "already_completed" : "completed",
                        Evidence = string.IsNullOrWhiteSpace(outcome.Message)
                            ? (outcome.AlreadySigned ? "服务端返回今日已完成" : "服务端返回签到成功")
                            : outcome.Message,
                        Rewards = outcome.Rewards ?? string.Empty,
                        Progress = outcome.Progress ?? string.Empty,
                        RunId = runId,
                    };
                }
                else
                {
                    // 失败、超时、状态不明都不算完成；同 key 的旧完成记录也一并撤销，避免掩盖最新未确认状态。
                    record.Completed.Remove(key);
                    record.Unconfirmed[key] = string.IsNullOrWhiteSpace(outcome.Message)
                        ? "未确认"
                        : outcome.Message;
                }
            }

            record.ActiveRun = null;
            record.UpdatedAt = now;
            return (true, true);
        });
    }

    public void AbortAccountRun(string accountId, string runId)
    {
        try
        {
            Mutate((document, now) =>
            {
                if (!document.Accounts.TryGetValue(accountId, out var record))
                    return (false, false);
                if (record.LocalDate != LocalDateKey(now))
                    return (false, false);
                if (record.ActiveRun == null || record.ActiveRun.RunId != runId)
                    return (false, false);
                record.ActiveRun = null;
                record.UpdatedAt = now;
                return (true, true);
            });
        }
        catch
        {
            // 释放失败不影响主流程，租约会按过期时间自动失效
        }
    }

    /// <summary>
    /// 用户自己在官方 App 完成今天的签到后，记下「今日已手动完成」。
    /// 不伪造服务端成功记录（Completed 不变），只让今日自动签到跳过该账号；次日记录随日期自然失效。
    /// </summary>
    public bool MarkManuallyCompletedToday(AccountRecord account)
    {
        if (account == null || string.IsNullOrWhiteSpace(account.Id)) return false;
        try
        {
            return Mutate((document, now) =>
            {
                var today = LocalDateKey(now);
                var record = GetOrCreateRecord(document, account.Id, today, now);
                record.ManuallyCompletedAt = now;
                record.UpdatedAt = now;
                return (true, true);
            });
        }
        catch
        {
            return false;
        }
    }

    public static bool IsAccountCompleteToday(
        AccountRecord account,
        TodayAccountRecord? record,
        out int completedCount,
        out int totalCount)
    {
        completedCount = 0;
        totalCount = 0;
        if (record == null || record.LocalDate != LocalDateKey())
            return false;

        NormalizeRecord(record);

        // 用户明确确认今天已在官方 App 手动完成：当天视为已完成，避免重复自动请求触发更多风控；
        // 这不是服务端完成证据，Completed / Evidence 不因此改写，次日自动恢复检查。
        if (record.ManuallyCompletedAt.HasValue
            && LocalDateKey(record.ManuallyCompletedAt) == record.LocalDate)
        {
            totalCount = account.Community == Community.Netease
                ? Math.Max(record.Expected.Count, 1)
                : BuildRequiredTargets(account).Count;
            completedCount = totalCount;
            return true;
        }

        // 网易大神没有本地勾选角色，按最近一次运行实际产生的目标项判断。
        if (account.Community == Community.Netease)
        {
            if (record.Expected.Count == 0)
                return false;
            totalCount = record.Expected.Count;
            completedCount = record.Expected.Keys.Count(key =>
                record.Completed.ContainsKey(key) && !record.Unconfirmed.ContainsKey(key));
            return completedCount == totalCount;
        }

        var required = BuildRequiredTargets(account);
        if (required.Count == 0)
            return false;

        totalCount = required.Count;
        foreach (var target in required)
        {
            var key = ItemKey(account.Id, target.Step, target.Game, target.Role);
            if (record.Completed.ContainsKey(key) && !record.Unconfirmed.ContainsKey(key))
                completedCount++;
        }

        return completedCount == totalCount;
    }

    /// <summary>
    /// 汇总账号当天的本地完成台账，供首页日签与七格周视图复用同一事实来源。
    /// 台账由每次签到结果原子提交，旧签到历史缺失或仍保留先前失败时，不能覆盖这里已确认的今日完成。
    /// 未确认/失败项保持未完成；手动完成标记只用于当天判定，不改写服务端确认条目。
    /// </summary>
    public static TodayAccountStatus GetTodayStatus(AccountRecord account, TodayAccountRecord? record, string? dateKey = null)
    {
        var requestedDate = dateKey ?? LocalDateKey();
        if (account == null || record == null || record.LocalDate != requestedDate)
            return TodayAccountStatus.NoEvidence;

        NormalizeRecord(record);
        var manual = record.ManuallyCompletedAt.HasValue
            && LocalDateKey(record.ManuallyCompletedAt) == record.LocalDate;
        var confirmed = new List<TodayCompletionItem>();
        if (account.Community == Community.Netease)
        {
            foreach (var key in record.Expected.Keys)
            {
                if (record.Completed.TryGetValue(key, out var item) && !record.Unconfirmed.ContainsKey(key))
                    confirmed.Add(item);
            }
        }
        else
        {
            foreach (var target in BuildRequiredTargets(account))
            {
                var key = ItemKey(account.Id, target.Step, target.Game, target.Role);
                if (record.Completed.TryGetValue(key, out var item) && !record.Unconfirmed.ContainsKey(key))
                    confirmed.Add(item);
            }
        }

        var hasFailure = record.Unconfirmed.Count > 0;
        var hasEvidence = manual || record.Expected.Count > 0 || record.Completed.Count > 0 || hasFailure;
        if (!hasEvidence)
            return TodayAccountStatus.NoEvidence;

        var complete = IsAccountCompleteToday(account, record, out _, out _);
        var allAlready = confirmed.Count > 0 ? confirmed.All(i => i.AlreadySigned) : manual;
        return new TodayAccountStatus(true, complete, complete && allAlready, hasFailure, confirmed.Count > 0);
    }

    private static List<(string Step, string Game, string Role)> BuildRequiredTargets(AccountRecord account)
    {
        var targets = new List<(string Step, string Game, string Role)>();
        var selected = account.Roles.Where(r => r.Selected).ToList();
        if (selected.Count == 0)
            return targets;

        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Add(string step, string game, string role)
        {
            step = Normalize(step);
            game = Normalize(game);
            role = Normalize(role);
            var key = step + "\u001f" + game + "\u001f" + role;
            if (seen.Add(key))
                targets.Add((step, game, role));
        }

        foreach (var role in selected)
            Add("游戏签到", role.Game, role.Name);

        switch (account.Community)
        {
            case Community.MiHoYo:
                foreach (var role in selected)
                    Add("社区签到", role.Game, string.Empty);
                break;
            case Community.Kuro:
                Add("社区签到", "库街区", string.Empty);
                break;
            case Community.Skland:
                foreach (var role in selected)
                {
                    var board = TicketBoardFor(role);
                    if (!string.IsNullOrEmpty(board))
                        Add("登岛检票", board, string.Empty);
                }
                break;
        }

        return targets;
    }

    private static string TicketBoardFor(RoleInfo role)
    {
        var key = Normalize(role.GameKey).ToLowerInvariant();
        var name = Normalize(role.Game);
        if (key.Contains("endfield", StringComparison.Ordinal) || name.Contains("终末地", StringComparison.Ordinal))
            return "明日方舟：终末地";
        if (key == "arknights" || name.Contains("明日方舟", StringComparison.Ordinal))
            return "明日方舟";
        return string.Empty;
    }

    private static string CanonicalRole(AccountRecord account, CheckinOutcome outcome)
    {
        var role = Normalize(outcome.Role);
        if (!string.Equals(Normalize(outcome.Step), "游戏签到", StringComparison.Ordinal))
            return role;

        var game = Normalize(outcome.Game);
        var matches = account.Roles
            .Where(r => string.Equals(Normalize(r.Game), game, StringComparison.Ordinal))
            .ToList();
        if (matches.Count == 0)
            return role;

        if (role.Length == 0)
            return matches.Count == 1 ? Normalize(matches[0].Name) : string.Empty;

        var matched = matches.FirstOrDefault(r =>
            string.Equals(Normalize(r.Name), role, StringComparison.Ordinal)
            || string.Equals(Normalize(r.Uid), role, StringComparison.Ordinal));
        return matched != null ? Normalize(matched.Name) : role;
    }

    private static string ItemKey(string accountId, string step, string game, string role)
        => Normalize(accountId) + "\u001f" + Normalize(step) + "\u001f" + Normalize(game) + "\u001f" + Normalize(role);

    private static string DescribeTarget(string step, string game, string role)
    {
        var parts = new List<string>();
        if (step.Length > 0)
            parts.Add(step);
        if (game.Length > 0)
            parts.Add(game);
        if (role.Length > 0)
            parts.Add(role);
        return string.Join(" · ", parts);
    }

    private static string Normalize(string? value) => (value ?? string.Empty).Trim();

    private static bool IsLeaseActive(ActiveCheckinLease lease, DateTimeOffset now)
    {
        if (lease.ExpiresAt <= now)
            return false;
        if (lease.ProcessId <= 0 || lease.ProcessId == Environment.ProcessId)
            return true;
        return IsProcessAlive(lease.ProcessId);
    }

    private static bool IsProcessAlive(int pid)
    {
        try
        {
            if (Directory.Exists("/proc"))
                return Directory.Exists("/proc/" + pid.ToString(CultureInfo.InvariantCulture));
            using var process = System.Diagnostics.Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch
        {
            return false;
        }
    }

    private static TodayAccountRecord GetOrCreateRecord(
        StoreDocument document, string accountId, string today, DateTimeOffset now)
    {
        if (!document.Accounts.TryGetValue(accountId, out var record) || record == null)
        {
            record = new TodayAccountRecord { LocalDate = today, UpdatedAt = now };
            document.Accounts[accountId] = record;
            return record;
        }

        if (record.LocalDate != today)
        {
            record = new TodayAccountRecord { LocalDate = today, UpdatedAt = now };
            document.Accounts[accountId] = record;
            return record;
        }

        NormalizeRecord(record);
        return record;
    }

    private static void NormalizeRecord(TodayAccountRecord record)
    {
        record.Completed ??= new Dictionary<string, TodayCompletionItem>();
        record.Expected ??= new Dictionary<string, string>();
        record.Unconfirmed ??= new Dictionary<string, string>();
    }

    private bool Mutate(Func<StoreDocument, DateTimeOffset, (bool Result, bool Save)> mutator)
    {
        var gate = FileGates.GetOrAdd(_path, _ => new SemaphoreSlim(1, 1));
        gate.Wait();
        FileStream? lockStream = null;
        try
        {
            var deadline = DateTime.UtcNow.AddSeconds(3);
            while (true)
            {
                try
                {
                    lockStream = new FileStream(_lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                    break;
                }
                catch (IOException) when (DateTime.UtcNow < deadline)
                {
                    Thread.Sleep(20);
                }
            }

            var now = DateTimeOffset.Now;
            var today = LocalDateKey(now);
            var document = ReadDocument();
            var pruned = PruneExpired(document, today, now);
            var (result, save) = mutator(document, now);
            if (save || pruned)
            {
                ArchiveCurrentDay(document, today);
                WriteDocument(document);
            }
            return result;
        }
        finally
        {
            lockStream?.Dispose();
            gate.Release();
        }
    }

    private static bool PruneExpired(StoreDocument document, string today, DateTimeOffset now)
    {
        var changed = false;
        foreach (var pair in document.Accounts.ToList())
        {
            var record = pair.Value;
            if (record == null || record.LocalDate != today)
            {
                // v3.15：跨日轮换前，把昨天已经确认的完成/部分/手动标记快照留在 RecentDays；
                // 否则周一到周日的“周五”等前一格会因当天台账被覆盖而退回无记录或未完成。
                if (record != null && record.LocalDate != today && HasLedgerEvidence(record))
                {
                    document.History[ArchiveKey(pair.Key, record.LocalDate)] = CloneArchived(record);
                    changed = true;
                }
                document.Accounts.Remove(pair.Key);
                changed = true;
                continue;
            }

            if (record.ActiveRun != null && !IsLeaseActive(record.ActiveRun, now))
            {
                record.ActiveRun = null;
                changed = true;
            }
        }

        var keepFrom = DateTime.Today.AddDays(-14).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        foreach (var key in document.History.Keys.ToList())
        {
            var rec = document.History[key];
            if (rec == null || string.CompareOrdinal(rec.LocalDate, keepFrom) < 0)
            {
                document.History.Remove(key);
                changed = true;
            }
        }
        return changed;
    }

    private static bool HasLedgerEvidence(TodayAccountRecord record)
        => record.Completed.Count > 0 || record.Expected.Count > 0 || record.Unconfirmed.Count > 0 || record.ManuallyCompletedAt.HasValue;

    private static string ArchiveKey(string accountId, string date) => accountId + "\u001f" + date;

    private static TodayAccountRecord CloneArchived(TodayAccountRecord record)
    {
        var clone = JsonSerializer.Deserialize<TodayAccountRecord>(JsonSerializer.Serialize(record, JsonOptions), JsonOptions) ?? new TodayAccountRecord { LocalDate = record.LocalDate };
        clone.ActiveRun = null;
        NormalizeRecord(clone);
        return clone;
    }

    private static void ArchiveCurrentDay(StoreDocument document, string today)
    {
        foreach (var pair in document.Accounts)
        {
            if (pair.Value != null && pair.Value.LocalDate == today && HasLedgerEvidence(pair.Value))
                document.History[ArchiveKey(pair.Key, today)] = CloneArchived(pair.Value);
        }
    }

    /// <summary>读取最近 14 日内保存的每日台账快照；键为账号 ID + 日期，仅用于本机周视图，不参与网络请求。</summary>
    public IReadOnlyDictionary<string, TodayAccountRecord> LoadRecentDays()
    {
        try
        {
            var document = ReadDocument();
            var today = DateTime.Today;
            var keepFrom = today.AddDays(-14).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var result = new Dictionary<string, TodayAccountRecord>(StringComparer.Ordinal);
            foreach (var pair in document.History)
            {
                if (pair.Value == null || string.IsNullOrWhiteSpace(pair.Value.LocalDate)) continue;
                if (string.CompareOrdinal(pair.Value.LocalDate, keepFrom) < 0 || string.CompareOrdinal(pair.Value.LocalDate, TodayKey(today)) > 0) continue;
                result[pair.Key] = pair.Value;
            }
            return result;
        }
        catch { return new Dictionary<string, TodayAccountRecord>(); }
    }

    private static string TodayKey(DateTime day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private StoreDocument ReadDocument()
    {
        if (TryReadDocument(_path, out var document))
            return document;
        if (TryReadDocument(_backupPath, out document))
            return document;
        return new StoreDocument();
    }

    private static bool TryReadDocument(string path, out StoreDocument document)
    {
        document = new StoreDocument();
        try
        {
            if (!File.Exists(path))
                return false;
            var json = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(json))
                return false;
            var parsed = JsonSerializer.Deserialize<StoreDocument>(json, JsonOptions);
            if (parsed == null)
                return false;
            parsed.Accounts ??= new Dictionary<string, TodayAccountRecord>();
            parsed.History ??= new Dictionary<string, TodayAccountRecord>();
            foreach (var pair in parsed.History)
            {
                if (pair.Value != null) NormalizeRecord(pair.Value);
            }
            foreach (var pair in parsed.Accounts)
            {
                if (pair.Value != null)
                    NormalizeRecord(pair.Value);
            }

            document = parsed;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void WriteDocument(StoreDocument document)
    {
        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var json = JsonSerializer.Serialize(document, JsonOptions);
        var temp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var bytes = new UTF8Encoding(false).GetBytes(json);
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(true);
            }

            if (File.Exists(_path))
            {
                try
                {
                    File.Replace(temp, _path, _backupPath, true);
                }
                catch
                {
                    File.Move(temp, _path, true);
                }
            }
            else
            {
                File.Move(temp, _path, true);
            }
        }
        finally
        {
            if (File.Exists(temp))
            {
                try
                {
                    File.Delete(temp);
                }
                catch
                {
                    // 临时文件清理失败不影响已完成的原子替换
                }
            }
        }
    }

    private void CleanupStaleTempFiles(string dataDirectory)
    {
        try
        {
            var prefix = Path.GetFileName(_path) + ".";
            foreach (var file in Directory.EnumerateFiles(dataDirectory, prefix + "*.tmp"))
            {
                try
                {
                    if (DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > TimeSpan.FromMinutes(10))
                        File.Delete(file);
                }
                catch
                {
                    // 忽略单个临时文件清理失败
                }
            }
        }
        catch
        {
            // 忽略清理失败
        }
    }

    private sealed class StoreDocument
    {
        public int Version { get; set; } = 1;

        public Dictionary<string, TodayAccountRecord> Accounts { get; set; } = new();

        /// <summary>v3.15 最近 14 日的不可变完成快照；键为账号 ID + 日期。旧版文件缺少此字段时按空历史兼容。</summary>
        public Dictionary<string, TodayAccountRecord> History { get; set; } = new();
    }
}
