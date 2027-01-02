using System.Text.Json;
using System.Text.Json.Serialization;
using CheckinHub.Core.Models;

namespace CheckinHub.Core.Services;

/// <summary>一次账号级刷新/签到结果的失败类型。网络瞬时故障与平台明确要求验证/限流绝不混为一谈。</summary>
public enum RefreshFailureKind
{
    None = 0,
    Network = 1,
    PlatformVerificationOrRateLimit = 2,
    LoginExpired = 3,
    Other = 4,
}

/// <summary>账号级刷新健康记录：只保存非敏感的时间和分类文案，不保存 Cookie、Token、请求头或设备指纹。</summary>
public sealed class AccountRefreshHealth
{
    public string AccountId { get; set; } = string.Empty;
    public DateTimeOffset? LastAttemptAt { get; set; }
    public DateTimeOffset? LastSuccessAt { get; set; }
    public string LastSuccessStage { get; set; } = string.Empty;
    /// <summary>资源与活动缓存自己的成功时间；签到或登录校验成功不会把资源缓存“洗新”。</summary>
    public DateTimeOffset? LastInfoSuccessAt { get; set; }
    /// <summary>战绩缓存自己的成功时间；与资源缓存独立。</summary>
    public DateTimeOffset? LastBattleSuccessAt { get; set; }
    public DateTimeOffset? LastFailureAt { get; set; }
    public RefreshFailureKind LastFailureKind { get; set; }
    public string LastFailureStage { get; set; } = string.Empty;
    public string LastFailureMessage { get; set; } = string.Empty;
    public DateTimeOffset? CooldownUntil { get; set; }

    /// <summary>用户点「知道了」收起风控提示的时间；只隐藏提示，不解除冷却或自动任务暂停。</summary>
    public DateTimeOffset? AlertDismissedAt { get; set; }

    /// <summary>用户确认「今天已在官方 App 手动完成」的本地日期（yyyy-MM-dd）。仅当天抑制提示与重复自动签到，不伪造服务端成功，也不提前清零风控冷却。</summary>
    public string ManualResolvedForDate { get; set; } = string.Empty;
}

public sealed class RefreshHealthLedger
{
    public int Version { get; set; } = 1;
    public Dictionary<string, AccountRefreshHealth> Accounts { get; set; } = new(StringComparer.Ordinal);

    public AccountRefreshHealth For(string accountId)
    {
        if (!Accounts.TryGetValue(accountId, out var state))
        {
            state = new AccountRefreshHealth { AccountId = accountId };
            Accounts[accountId] = state;
        }
        return state;
    }

    public bool TryGet(string accountId, out AccountRefreshHealth state) => Accounts.TryGetValue(accountId, out state!);

    public bool IsCoolingDown(string accountId, DateTimeOffset now)
        => Accounts.TryGetValue(accountId, out var state) && state.CooldownUntil.HasValue && state.CooldownUntil.Value > now;

    /// <summary>仍在冷却中的平台验证/频率限制是需要在界面醒目提示人工处理的事项；网络失败和普通错误不进入这里。</summary>
    public IReadOnlyList<AccountRefreshHealth> ActivePlatformAlerts(DateTimeOffset now)
    {
        var today = LocalDateKey(now);
        return Accounts.Values
            .Where(s => s.LastFailureKind == RefreshFailureKind.PlatformVerificationOrRateLimit
                        && s.CooldownUntil.HasValue && s.CooldownUntil.Value > now
                        && !IsAlertDismissed(s)
                        && !string.Equals(s.ManualResolvedForDate, today, StringComparison.Ordinal))
            .OrderBy(s => s.AccountId, StringComparer.Ordinal)
            .ToList();
    }

    public static string LocalDateKey(DateTimeOffset now)
        => now.ToLocalTime().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>本次风控失败之后用户是否已点过「知道了」。新的失败会更新时间并让提示重新出现。</summary>
    public static bool IsAlertDismissed(AccountRefreshHealth state)
        => state.AlertDismissedAt.HasValue && state.LastFailureAt.HasValue
           && state.AlertDismissedAt.Value >= state.LastFailureAt.Value;

    /// <summary>只收起当前这次风控提示，保留风控暂停与冷却；返回是否确有可收起的提示。</summary>
    public bool DismissAlert(string accountId, DateTimeOffset now)
    {
        if (!TryGet(accountId, out var state)) return false;
        if (state.LastFailureKind != RefreshFailureKind.PlatformVerificationOrRateLimit) return false;
        state.AlertDismissedAt = now;
        return true;
    }

    /// <summary>用户明确告知今天已在官方 App 手动完成：今天不再提示、不再自动签到；保留平台风控冷却，明天恢复检查。</summary>
    public bool MarkManualResolvedToday(string accountId, DateTimeOffset now)
    {
        if (!TryGet(accountId, out var state)) return false;
        state.ManualResolvedForDate = LocalDateKey(now);
        // 只按「今天」抑制；不写通用的已读时间，否则明天的提示也会被一并压住。
        state.AlertDismissedAt = null;
        return true;
    }

    public void Remove(string accountId) => Accounts.Remove(accountId);

    public static TimeSpan CooldownFor(RefreshFailureKind kind) => kind switch
    {
        // 本地保守退避，不是平台承诺的解封时间。冷却只阻止自动请求；官方 App 人工处理后可手动重试一次。
        RefreshFailureKind.PlatformVerificationOrRateLimit => TimeSpan.FromHours(6),
        RefreshFailureKind.LoginExpired => TimeSpan.FromHours(12),
        _ => TimeSpan.Zero,
    };

    public static RefreshFailureKind ClassifyMessage(string? raw)
    {
        var text = (raw ?? string.Empty).Trim();
        if (text.Length == 0) return RefreshFailureKind.Other;
        // 风控/限流/客户端配置被拒必须先判：平台可能在挑战提示里写「请稍后重试」甚至「重新登录」，
        // 但这不是凭据失效，不能据此引导用户反复重新登录。
        // 码表依据 UIGF 与开源实现：1034/10035/10041/5003 为验证挑战，-110/1028/10101/HTTP429 为频率限制，
        // -10001/invalid request 为请求头或客户端版本不被接受。按接口族可能变化，因此只做保守熔断，不猜新参数。
        if (ContainsAny(text, "安全验证", "人机验证", "极验", "滑块验证", "验证码", "风控", "频率限制", "访问频繁", "操作频繁", "请求过于频繁", "请求频繁", "请求过多", "请求过多", "访问受限", "暂时限制", "被限流", "限流", "拒绝访问", "captcha", "geetest", "rate limit", "too many requests", "http 403", "http 429", "retcode 1034", "retcode 10035", "retcode 5003", "retcode 10041", "retcode -110", "retcode 429", "retcode 403", "retcode 1028", "retcode 10101", "retcode -10001", "retcode -3101", "retcode -3202", "retcode -3235", "retcode -3503", "invalid request"))
            return RefreshFailureKind.PlatformVerificationOrRateLimit;
        if (ContainsAny(text, "登录状态已过期", "登录已过期", "登录已失效", "请重新登录", "需要重新登录", "缺少库街区 Token", "token 过期", "token过期", "token 已失效", "token已失效", "cookie 已失效", "cookie已失效", "cookie_token 已失效", "凭证已失效", "凭据已失效", "授权已失效", "Cookie 过期", "未授权", "Unauthorized", "HTTP 401", "code 220", "（220）", "873"))
            return RefreshFailureKind.LoginExpired;
        if (ContainsAny(text, "网络", "连接", "超时", "断网", "离线", "无法访问", "暂时不可用", "timed out", "timeout", "socket", "DNS", "refused", "unreachable", "host not found", "SSL", "TLS", "EOF", "network"))
            return RefreshFailureKind.Network;
        return RefreshFailureKind.Other;
    }

    public static RefreshFailureKind Classify(InfoState state, string? error)
    {
        if (state is InfoState.Ok or InfoState.Unsupported) return RefreshFailureKind.None;
        if (state == InfoState.AuthExpired) return RefreshFailureKind.LoginExpired;
        if (state == InfoState.VerificationRequired)
        {
            // 便笺未开启是平台配置要求，不是风险挑战，也不应尝试人机验证。
            if (ContainsAny(error ?? string.Empty, "尚未开启实时便笺", "未开启实时便笺", "retcode 10102"))
                return RefreshFailureKind.Other;
            return RefreshFailureKind.PlatformVerificationOrRateLimit;
        }
        return ClassifyMessage(error);
    }

    private static bool ContainsAny(string text, params string[] needles)
        => needles.Any(n => text.Contains(n, StringComparison.OrdinalIgnoreCase));

    public static RefreshFailureKind Worst(IEnumerable<RefreshFailureKind> kinds)
        => kinds.Where(k => k != RefreshFailureKind.None)
            .OrderByDescending(k => k switch
            {
                RefreshFailureKind.PlatformVerificationOrRateLimit => 5,
                RefreshFailureKind.LoginExpired => 4,
                RefreshFailureKind.Other => 3,
                RefreshFailureKind.Network => 2,
                _ => 0,
            }).FirstOrDefault();

    private static string Clean(string? message)
    {
        var s = (message ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (s.Length == 0) return "未提供错误详情";
        return s.Length <= 320 ? s : s[..320];
    }

    private void MarkSuccess(string accountId, string stage, DateTimeOffset now)
    {
        var state = For(accountId);
        state.LastAttemptAt = now;
        state.LastSuccessAt = now;
        state.LastSuccessStage = stage;
        if (stage == "资源与活动") state.LastInfoSuccessAt = now;
        else if (stage == "战绩") state.LastBattleSuccessAt = now;
    }

    private void MarkFailure(string accountId, string stage, RefreshFailureKind kind, string message, DateTimeOffset now)
    {
        if (kind == RefreshFailureKind.None) return;
        var state = For(accountId);
        state.LastAttemptAt = now;
        state.LastFailureAt = now;
        state.LastFailureKind = kind;
        state.LastFailureStage = stage;
        state.LastFailureMessage = Clean(message);
        state.AlertDismissedAt = null;
        state.ManualResolvedForDate = string.Empty;
        var cooldown = CooldownFor(kind);
        if (cooldown > TimeSpan.Zero)
        {
            var until = now + cooldown;
            if (!state.CooldownUntil.HasValue || state.CooldownUntil.Value < until)
                state.CooldownUntil = until;
        }
    }

    private void ClearIfStage(string accountId, string stage, DateTimeOffset now)
    {
        var state = For(accountId);
        state.LastAttemptAt = now;
        if (state.LastFailureStage == stage)
        {
            state.LastFailureKind = RefreshFailureKind.None;
            state.LastFailureStage = string.Empty;
            state.LastFailureMessage = string.Empty;
            state.CooldownUntil = null;
            state.AlertDismissedAt = null;
            state.ManualResolvedForDate = string.Empty;
        }
    }

    public void RecordInfo(IReadOnlyList<GameInfoSnapshot> snapshots, DateTimeOffset now)
    {
        foreach (var group in snapshots.GroupBy(s => s.AccountId))
        {
            var items = group.ToList();
            var usable = items.Any(s => s.State == InfoState.Ok || (s.State == InfoState.Partial && s.HasData));
            var failures = items.Where(s => s.State is InfoState.Error or InfoState.VerificationRequired or InfoState.AuthExpired
                                              || (s.State == InfoState.Partial && !string.IsNullOrWhiteSpace(s.Error))).ToList();
            if (usable) MarkSuccess(group.Key, "资源与活动", now);
            if (failures.Count > 0)
            {
                var kind = Worst(failures.Select(s => Classify(s.State, s.Error)));
                MarkFailure(group.Key, "资源与活动", kind, failures.First(s => Classify(s.State, s.Error) == kind).Error, now);
            }
            else if (usable) ClearIfStage(group.Key, "资源与活动", now);
        }
    }

    public void RecordBattle(IReadOnlyList<BattleRecordSnapshot> snapshots, DateTimeOffset now)
    {
        foreach (var group in snapshots.GroupBy(s => s.AccountId))
        {
            var items = group.ToList();
            var usable = items.Any(s => s.State is InfoState.Ok or InfoState.Partial);
            var failures = items.Where(s => s.State is InfoState.Error or InfoState.VerificationRequired or InfoState.AuthExpired).ToList();
            if (usable) MarkSuccess(group.Key, "战绩", now);
            if (failures.Count > 0)
            {
                var kind = Worst(failures.Select(s => Classify(s.State, s.Error)));
                MarkFailure(group.Key, "战绩", kind, failures.First(s => Classify(s.State, s.Error) == kind).Error, now);
            }
            else if (usable) ClearIfStage(group.Key, "战绩", now);
        }
    }

    public void RecordValidation(string accountId, bool valid, bool expired, string? message, DateTimeOffset now,
        RefreshFailureKind kind = RefreshFailureKind.None)
    {
        if (valid)
        {
            MarkSuccess(accountId, "登录状态", now);
            ClearIfStage(accountId, "登录状态", now);
            return;
        }
        var resolved = kind != RefreshFailureKind.None
            ? kind
            : expired ? RefreshFailureKind.LoginExpired : ClassifyMessage(message);
        MarkFailure(accountId, "登录状态", resolved, message ?? "登录状态校验失败", now);
    }

    public void RecordCheckin(string accountId, IReadOnlyList<CheckinOutcome> outcomes, DateTimeOffset now)
    {
        if (outcomes.Count == 0) return;
        if (outcomes.Any(o => o.Success)) MarkSuccess(accountId, "签到", now);
        var failures = outcomes.Where(o => !o.Success).ToList();
        if (failures.Count == 0)
        {
            ClearIfStage(accountId, "签到", now);
            // 一次真实成功的签到说明平台挑战已由用户人工解除。只清风控标记与冷却，
            // 不把资源/战绩的 LastSuccessAt 或其它阶段失败洗新。
            var state = For(accountId);
            if (state.LastFailureKind == RefreshFailureKind.PlatformVerificationOrRateLimit)
            {
                state.LastFailureKind = RefreshFailureKind.None;
                state.LastFailureStage = string.Empty;
                state.LastFailureMessage = string.Empty;
                state.CooldownUntil = null;
                state.AlertDismissedAt = null;
                state.ManualResolvedForDate = string.Empty;
            }
            return;
        }
        var risk = failures.Where(o => o.FailureKind == RefreshFailureKind.PlatformVerificationOrRateLimit
                                       || o.RequiresVerification || o.UpstreamVerificationBlocked
                                       || (o.FailureKind == RefreshFailureKind.None && ClassifyMessage(o.Message) == RefreshFailureKind.PlatformVerificationOrRateLimit)).ToList();
        if (risk.Count > 0)
        {
            MarkFailure(accountId, "签到", RefreshFailureKind.PlatformVerificationOrRateLimit, risk[0].Message, now);
            return;
        }
        RefreshFailureKind KindOf(CheckinOutcome o) => o.FailureKind != RefreshFailureKind.None ? o.FailureKind : ClassifyMessage(o.Message);
        var kind = Worst(failures.Select(KindOf));
        MarkFailure(accountId, "签到", kind, failures.First(o => KindOf(o) == kind).Message, now);
    }
}

/// <summary>refresh-health.json 的原子读写。损坏时回退空账本，不影响账号或其他文件。</summary>
public sealed class RefreshHealthStore
{
    public const string FileName = "refresh-health.json";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly string _path;
    public RefreshHealthStore(string dataDirectory)
    {
        Directory.CreateDirectory(dataDirectory);
        _path = Path.Combine(dataDirectory, FileName);
    }

    public RefreshHealthLedger Load()
    {
        try
        {
            if (!File.Exists(_path)) return new RefreshHealthLedger();
            var loaded = JsonSerializer.Deserialize<RefreshHealthLedger>(File.ReadAllText(_path), JsonOptions);
            if (loaded == null) return new RefreshHealthLedger();
            loaded.Accounts = loaded.Accounts == null
                ? new Dictionary<string, AccountRefreshHealth>(StringComparer.Ordinal)
                : new Dictionary<string, AccountRefreshHealth>(loaded.Accounts, StringComparer.Ordinal);
            foreach (var pair in loaded.Accounts) pair.Value.AccountId = pair.Key;
            return loaded;
        }
        catch
        {
            return new RefreshHealthLedger();
        }
    }

    public void Save(RefreshHealthLedger ledger)
    {
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(ledger, JsonOptions));
        File.Move(tmp, _path, overwrite: true);
    }
}
