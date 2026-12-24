using System.Text.Json;
using Android.App;
using Android.Content;
using Android.OS;
using CheckinHub.Core.Models;

namespace CheckinHub.Android.Platform;

public sealed class RoleReminderState
{
    public string RoleKey { get; set; } = string.Empty;
    public string AccountId { get; set; } = string.Empty;
    public string Community { get; set; } = string.Empty;
    public string Game { get; set; } = string.Empty;
    public string RoleName { get; set; } = string.Empty;
    public string Label { get; set; } = "体力";
    public int Current { get; set; }
    public int Max { get; set; }
    public long FullAt { get; set; }
    public bool FullNotified { get; set; }
    public string Page { get; set; } = "Overview";
}

public sealed class ActiveReminderRole
{
    public string RoleKey { get; set; } = string.Empty;
    public string Game { get; set; } = string.Empty;
    public string RoleName { get; set; } = string.Empty;
    public string Label { get; set; } = "体力";
    public int Current { get; set; }
    public int Max { get; set; }
    public long FullAt { get; set; }
    public bool IsFull { get; set; }
    public string Page { get; set; } = "Overview";
}

public static class StaminaReminderNotifier
{
    public const string StaminaFullChannel = "stamina_full";
    public const string ActivityEndingChannel = "activity_ending";
    // Android 8+ 的提示方式由渠道重要度决定，夜间静默必须投递到低重要度渠道，仅改 Builder 无效。
    public const string StaminaFullQuietChannel = "stamina_full_quiet";
    public const string ActivityEndingQuietChannel = "activity_ending_quiet";
    public const int StaminaNotificationId = 4201;
    public const int ActivityNotificationId = 4202;
    public const string ExtraNotifyPage = "notify_page";

    private const string KeyRoleStates = "stamina_role_states";
    private const string KeyActiveRoles = "stamina_active_roles";
    private const string KeyActivityTiers = "activity_notified_tiers";
    private const string KeyInAppText = "inapp_reminder_text";
    private const string KeyInAppTs = "inapp_reminder_ts";
    private const string KeyInAppPage = "inapp_reminder_page";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        PropertyNameCaseInsensitive = true,
    };

    public static void EnsureChannels(Context context)
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.O)
            return;
        try
        {
            var nm = context.GetSystemService(Context.NotificationService) as NotificationManager;
            if (nm == null)
                return;
            var full = new NotificationChannel(StaminaFullChannel, "体力已满", NotificationImportance.High)
            {
                Description = "体力即将回满或已回满时提醒",
            };
            var activity = new NotificationChannel(ActivityEndingChannel, "活动即将结束", NotificationImportance.Default)
            {
                Description = "活动临近结束时提醒",
            };
            var fullQuiet = new NotificationChannel(StaminaFullQuietChannel, "体力已满（夜间静默）", NotificationImportance.Low)
            {
                Description = "夜间免打扰时段使用的低优先级渠道，不响铃、不震动、不弹横幅",
            };
            fullQuiet.SetSound(null, null);
            fullQuiet.EnableVibration(false);
            var activityQuiet = new NotificationChannel(ActivityEndingQuietChannel, "活动即将结束（夜间静默）", NotificationImportance.Low)
            {
                Description = "夜间免打扰时段使用的低优先级渠道，不响铃、不震动、不弹横幅",
            };
            activityQuiet.SetSound(null, null);
            activityQuiet.EnableVibration(false);
            nm.CreateNotificationChannel(full);
            nm.CreateNotificationChannel(activity);
            nm.CreateNotificationChannel(fullQuiet);
            nm.CreateNotificationChannel(activityQuiet);
        }
        catch
        {
            // 个别 ROM 渠道创建异常时忽略，后续发送会走降级提示
        }
    }

    public static bool IsQuietNow(Context context, DateTimeOffset now)
    {
        if (!ReminderPrefs.QuietEnabled(context))
            return false;
        var start = ReminderPrefs.QuietStartMinutes(context);
        var end = ReminderPrefs.QuietEndMinutes(context);
        if (start == end)
            return false;
        var minute = now.LocalDateTime.Hour * 60 + now.LocalDateTime.Minute;
        return start < end ? minute >= start && minute < end : minute >= start || minute < end;
    }

    public static string CommunityPage(Community community) => community switch
    {
        Community.MiHoYo => "MiHoYo",
        Community.Kuro => "Kuro",
        Community.Skland => "Skland",
        Community.Netease => "Netease",
        _ => "Overview",
    };

    private static string RoleKey(GameInfoSnapshot s)
        => $"{s.AccountId}|{s.GameKey}|{s.Uid}|{s.RoleName}";

    private static ResourceStat? PickStamina(GameInfoSnapshot snapshot)
        => snapshot.Resources.FirstOrDefault(r => r.IsPrimary)
           ?? snapshot.Resources.FirstOrDefault(r => r.Max.HasValue && r.Max.Value > 0)
           ?? snapshot.Resources.FirstOrDefault();

    // ---------------- 拉取结果处理 ----------------

    public static void ProcessSnapshots(Context context, IReadOnlyList<GameInfoSnapshot> snapshots, DateTimeOffset now)
    {
        EnsureChannels(context);
        var prefs = ReminderPrefs.Prefs(context);
        var states = LoadJson(prefs, KeyRoleStates, new Dictionary<string, RoleReminderState>());
        var active = LoadJson(prefs, KeyActiveRoles, new List<ActiveReminderRole>());
        var fullEvents = new List<RoleReminderState>();
        var nowUnix = now.ToUnixTimeSeconds();

        foreach (var snapshot in snapshots)
        {
            var resource = PickStamina(snapshot);
            if (resource == null || !resource.Max.HasValue || resource.Max.Value <= 0 || !resource.Current.HasValue)
                continue;
            if (snapshot.State is InfoState.Error or InfoState.AuthExpired or InfoState.VerificationRequired)
                continue;
            var roleKey = RoleKey(snapshot);
            if (string.IsNullOrWhiteSpace(roleKey))
                continue;
            var full = resource.Current.Value >= resource.Max.Value;
            var fullAt = full
                ? nowUnix
                : resource.RecoverSeconds > 0 ? nowUnix + resource.RecoverSeconds : 0;
            states.TryGetValue(roleKey, out var old);
            var state = new RoleReminderState
            {
                RoleKey = roleKey,
                AccountId = snapshot.AccountId,
                Community = snapshot.Community.ToString(),
                Game = snapshot.Game,
                RoleName = snapshot.RoleName,
                Label = string.IsNullOrWhiteSpace(resource.Label) ? "体力" : resource.Label,
                Current = resource.Current.Value,
                Max = resource.Max.Value,
                FullAt = fullAt,
                FullNotified = old?.FullNotified ?? false,
                Page = CommunityPage(snapshot.Community),
            };

            if (!full)
            {
                state.FullNotified = false;
                active.RemoveAll(a => a.RoleKey == roleKey);
            }
            else if (!state.FullNotified)
            {
                fullEvents.Add(state);
            }

            states[roleKey] = state;

            if (ReminderPrefs.StaminaReminderEnabled(context) && !full && fullAt > nowUnix)
                StaminaReminderScheduler.ScheduleForState(context, state, now);
            else
                StaminaReminderScheduler.CancelForRole(context, roleKey);
        }

        // 已不在快照中的角色（取消勾选等）清理活动提醒
        foreach (var old in states.Values.Where(s => snapshots.All(x => RoleKey(x) != s.RoleKey)).ToList())
            active.RemoveAll(a => a.RoleKey == old.RoleKey);

        SaveJson(prefs, KeyRoleStates, states);
        SaveJson(prefs, KeyActiveRoles, active);
        if (active.Count == 0)
            CancelNotification(context, StaminaNotificationId);

        if (fullEvents.Count > 0 && ReminderPrefs.StaminaReminderEnabled(context) && ReminderPrefs.NotifyStaminaFull(context))
        {
            foreach (var evt in fullEvents)
                states[evt.RoleKey].FullNotified = true;
            DeliverStaminaEvents(context, fullEvents, active, isFull: true, now);
            SaveJson(prefs, KeyRoleStates, states);
            SaveJson(prefs, KeyActiveRoles, active);
        }

        if (ReminderPrefs.ActivityReminderEnabled(context))
            ProcessActivities(context, snapshots, now);
    }

    public static void HandleAlarm(Context context, string roleKey, bool isFull, DateTimeOffset now)
    {
        if (!ReminderPrefs.StaminaReminderEnabled(context) || !ReminderPrefs.NotifyStaminaFull(context) ||
            string.IsNullOrWhiteSpace(roleKey))
            return;
        if (!IsRoleSelected(context, roleKey))
            return;
        EnsureChannels(context);
        var prefs = ReminderPrefs.Prefs(context);
        var states = LoadJson(prefs, KeyRoleStates, new Dictionary<string, RoleReminderState>());
        if (!states.TryGetValue(roleKey, out var state))
            return;
        var nowUnix = now.ToUnixTimeSeconds();
        if (state.FullAt <= 0)
            return;
        if (isFull && state.FullNotified)
            return;
        if (isFull && nowUnix < state.FullAt - 180)
            return;
        if (!isFull && (state.FullNotified || nowUnix >= state.FullAt))
            return;

        var active = LoadJson(prefs, KeyActiveRoles, new List<ActiveReminderRole>());
        if (isFull)
            state.FullNotified = true;
        DeliverStaminaEvents(context, new List<RoleReminderState> { state }, active, isFull, now);
        SaveJson(prefs, KeyRoleStates, states);
        SaveJson(prefs, KeyActiveRoles, active);
    }

    private static void DeliverStaminaEvents(
        Context context, List<RoleReminderState> events, List<ActiveReminderRole> active, bool isFull, DateTimeOffset now)
    {
        if (!ReminderPrefs.NotifyStaminaFull(context))
            return;
        var delivered = new List<ActiveReminderRole>();
        var countedGames = new HashSet<string>();
        foreach (var evt in events)
        {
            if (!IsFull(evt) && isFull)
                continue;
            if (!ConsumeDailyQuota(context, GameKey(evt)))
                continue;
            active.RemoveAll(a => a.RoleKey == evt.RoleKey);
            var entry = new ActiveReminderRole
            {
                RoleKey = evt.RoleKey,
                Game = evt.Game,
                RoleName = evt.RoleName,
                Label = evt.Label,
                Current = evt.Current,
                Max = evt.Max,
                FullAt = evt.FullAt,
                IsFull = isFull,
                Page = evt.Page,
            };
            active.Add(entry);
            delivered.Add(entry);
            countedGames.Add(GameKey(evt));
        }
        if (active.Count > 5)
            active.RemoveRange(0, active.Count - 5);
        if (delivered.Count == 0)
            return;
        var notifyRoles = isFull
            ? active.Where(a => a.IsFull).ToList()
            : active.Where(a => !a.IsFull).ToList();
        if (notifyRoles.Count == 0)
            notifyRoles = delivered;
        ShowStaminaNotification(context, notifyRoles, isFull, now);
    }

    private static bool IsRoleSelected(Context context, string roleKey)
    {
        try
        {
            var parts = roleKey.Split('|');
            if (parts.Length < 4)
                return true;
            var accountId = parts[0];
            var uid = parts[2];
            var roleName = parts[3];
            var store = new CheckinHub.Core.Storage.ProfileStore(
                ReminderPrefs.DataDirectory(context), new AndroidSecretProtector());
            var profile = store.Load();
            var account = profile.Accounts.FirstOrDefault(a => a.Id == accountId);
            if (account == null)
                return false;
            if (account.Roles.Count == 0)
                return true;
            var match = account.Roles.FirstOrDefault(r => r.Uid == uid && (string.IsNullOrWhiteSpace(roleName) || r.Name == roleName))
                        ?? account.Roles.FirstOrDefault(r => r.Name == roleName);
            return match?.Selected ?? false;
        }
        catch
        {
            return true;
        }
    }

    private static bool IsFull(RoleReminderState state)
        => state.Max > 0 && state.Current >= state.Max;

    private static string GameKey(RoleReminderState state)
        => string.IsNullOrWhiteSpace(state.Community) ? state.Game : state.Game;

    private static void ShowStaminaNotification(
        Context context, List<ActiveReminderRole> roles, bool isFull, DateTimeOffset now)
    {
        if (roles.Count == 0)
            return;
        var lines = roles.Select(r =>
        {
            var remain = (int)Math.Max(0, r.FullAt - now.ToUnixTimeSeconds());
            return r.IsFull
                ? $"{r.Game} · {r.RoleName}：{r.Label}已满（{r.Current}/{r.Max}）"
                : $"{r.Game} · {r.RoleName}：约 {Math.Max(1, remain / 60)} 分钟后回满（预计 {DateTimeOffset.FromUnixTimeSeconds(r.FullAt).ToLocalTime():HH:mm}）";
        }).ToList();
        var anyFull = roles.Any(r => r.IsFull);
        var title = roles.Count > 1
            ? $"{roles.Count} 个{roles[0].Label}提醒"
            : (anyFull ? $"{roles[0].Game} {roles[0].Label}已满" : $"{roles[0].Game} {roles[0].Label}即将回满");
        var text = string.Join("；", lines);
        var page = roles[0].Page;
        var quiet = IsQuietNow(context, now);
        var channel = quiet ? StaminaFullQuietChannel : StaminaFullChannel;
        var canNotify = ReminderPermissions.HasNotificationPermission(context)
                        && ReminderPermissions.IsChannelEnabled(context, StaminaFullChannel)
                        && ReminderPermissions.IsChannelEnabled(context, channel);
        if (!canNotify)
        {
            SetInAppHint(context, title + "：" + text, page);
            return;
        }

        try
        {
            var builder = BuildNotificationBuilder(context, channel, title, text, page, now);
            builder.SetSubText(isFull ? "体力已满" : "即将回满");
            var nm = context.GetSystemService(Context.NotificationService) as NotificationManager;
            nm?.Notify(StaminaNotificationId, builder.Build());
        }
        catch
        {
            SetInAppHint(context, title + "：" + text, page);
        }
    }

    // ---------------- 活动到期提醒 ----------------

    private static void ProcessActivities(Context context, IReadOnlyList<GameInfoSnapshot> snapshots, DateTimeOffset now)
    {
        if (!ReminderPrefs.NotifyActivityEnding(context))
            return;
        var prefs = ReminderPrefs.Prefs(context);
        var tiers = LoadJson(prefs, KeyActivityTiers, new Dictionary<string, int>());
        var mask = ReminderPrefs.ActivityLeadMask(context);
        var showUnopened = prefs.GetBoolean(ProgressVisibility.PreferenceKey, ProgressVisibility.DefaultShowUnopened);
        var nowUnix = now.ToUnixTimeSeconds();
        var candidates = new List<(string Key, int Tier, string Game, string Label, string Role, string Detail, string Page)>();

        foreach (var snapshot in snapshots)
        {
            var roleKey = RoleKey(snapshot);
            var page = CommunityPage(snapshot.Community);
            foreach (var stat in snapshot.Events.Concat(snapshot.Activities))
            {
                if (!ProgressVisibility.ShouldEvaluateActivityExpiry(stat, showUnopened, nowUnix))
                    continue;
                var deadline = ActivityExpiry.Evaluate(stat.EndTimestamp, now);
                var tier = 0;
                if (deadline.Urgency == ActivityUrgency.Today && (mask & 7) != 0)
                    tier = 3;
                else if (deadline.Urgency == ActivityUrgency.WithinOneDay && (mask & 6) != 0)
                    tier = 2;
                else if (deadline.Urgency == ActivityUrgency.Soon && (mask & 4) != 0)
                    tier = 1;
                if (tier <= 0)
                    continue;
                var key = $"{roleKey}|{stat.Label}|{stat.EndTimestamp}";
                if (tiers.TryGetValue(key, out var sent) && sent >= tier)
                    continue;
                candidates.Add((key, tier, snapshot.Game, stat.Label, snapshot.RoleName, deadline.Label, page));
            }
        }

        if (candidates.Count == 0)
        {
            SaveJson(prefs, KeyActivityTiers, tiers);
            return;
        }

        // 同一活动只保留最高档位，按游戏限流
        var grouped = candidates
            .GroupBy(c => c.Key)
            .Select(g => g.OrderByDescending(x => x.Tier).First())
            .ToList();
        var allowed = new List<(string Key, int Tier, string Game, string Label, string Role, string Detail, string Page)>();
        foreach (var gameGroup in grouped.GroupBy(c => c.Game))
        {
            if (!ConsumeDailyQuota(context, gameGroup.Key))
                continue;
            allowed.AddRange(gameGroup.Take(3));
        }
        if (allowed.Count == 0)
            return;

        foreach (var item in allowed)
            tiers[item.Key] = item.Tier;
        SaveJson(prefs, KeyActivityTiers, tiers);

        var title = allowed.Count > 1 ? $"{allowed.Count} 项活动即将结束" : "活动即将结束";
        var text = string.Join("；", allowed.Take(3).Select(a => $"{a.Game}「{a.Label}」{a.Detail}"));
        if (allowed.Count > 3)
            text += $"；等 {allowed.Count} 项";
        var targetPage = allowed[0].Page;

        var quiet = IsQuietNow(context, now);
        var channel = quiet ? ActivityEndingQuietChannel : ActivityEndingChannel;
        var canNotify = ReminderPermissions.HasNotificationPermission(context)
                        && ReminderPermissions.IsChannelEnabled(context, ActivityEndingChannel)
                        && ReminderPermissions.IsChannelEnabled(context, channel);
        if (!canNotify)
        {
            SetInAppHint(context, title + "：" + text, targetPage);
            return;
        }

        try
        {
            var builder = BuildNotificationBuilder(context, channel, title, text, targetPage, now);
            builder.SetSubText("活动到期");
            var nm = context.GetSystemService(Context.NotificationService) as NotificationManager;
            nm?.Notify(ActivityNotificationId, builder.Build());
        }
        catch
        {
            SetInAppHint(context, title + "：" + text, targetPage);
        }
    }

    // ---------------- 通知构建 / 限额 ----------------

    private static Notification.Builder BuildNotificationBuilder(
        Context context, string channelId, string title, string text, string page, DateTimeOffset now)
    {
        var builder = Build.VERSION.SdkInt >= BuildVersionCodes.O
            ? new Notification.Builder(context, channelId)
            : new Notification.Builder(context);
        builder.SetSmallIcon(Resource.Drawable.ic_refresh);
        builder.SetContentTitle(title);
        builder.SetContentText(text);
        try
        {
            builder.SetStyle(new Notification.BigTextStyle().BigText(text));
        }
        catch
        {
            // 个别 ROM 不支持 BigTextStyle 时保持单行
        }
        builder.SetAutoCancel(true);
        builder.SetContentIntent(BuildContentIntent(context, page));
        var quiet = IsQuietNow(context, now);
        if (quiet)
        {
            // 等价于 NotificationCompat.setSilent：关闭声音/震动/提醒，低优先级，夜间只静默入栏。
            builder.SetDefaults(0);
            builder.SetVibrate(null);
            try { builder.SetSound(null); } catch { }
            if (Build.VERSION.SdkInt < BuildVersionCodes.O)
                builder.SetPriority((int)NotificationPriority.Low);
        }
        else if (Build.VERSION.SdkInt < BuildVersionCodes.O)
        {
            builder.SetPriority((int)NotificationPriority.High);
        }
        return builder;
    }

    private static PendingIntent BuildContentIntent(Context context, string page)
    {
        var intent = new Intent(context, typeof(MainActivity));
        intent.SetFlags(ActivityFlags.SingleTop | ActivityFlags.ClearTop);
        intent.PutExtra(ExtraNotifyPage, page);
        var flags = PendingIntentFlags.UpdateCurrent;
        if (Build.VERSION.SdkInt >= BuildVersionCodes.M)
            flags |= PendingIntentFlags.Immutable;
        var requestCode = 5000 + (((page ?? "Overview").GetHashCode() & 0x7FFFFFFF) % 100);
        return PendingIntent.GetActivity(context, requestCode, intent, flags)!;
    }

    /// <summary>删除账号后清理该账号的体力/活动提醒状态与精确闹钟，避免残留角色继续被重排。</summary>
    public static void RemoveAccountState(Context context, string accountId)
    {
        if (string.IsNullOrWhiteSpace(accountId))
            return;
        try
        {
            var prefs = ReminderPrefs.Prefs(context);
            var states = LoadJson(prefs, KeyRoleStates, new Dictionary<string, RoleReminderState>());
            var removed = states.Values.Where(s => s.AccountId == accountId).Select(s => s.RoleKey).ToList();
            if (removed.Count == 0)
                return;
            foreach (var key in removed)
            {
                states.Remove(key);
                StaminaReminderScheduler.CancelForRole(context, key);
            }

            var active = LoadJson(prefs, KeyActiveRoles, new List<ActiveReminderRole>());
            if (active.RemoveAll(a => removed.Contains(a.RoleKey)) > 0 && active.Count == 0)
                CancelNotification(context, StaminaNotificationId);
            SaveJson(prefs, KeyRoleStates, states);
            SaveJson(prefs, KeyActiveRoles, active);
        }
        catch
        {
            // 清理失败不影响删除账号主流程
        }
    }

    private static bool ConsumeDailyQuota(Context context, string gameKey)
    {
        var prefs = ReminderPrefs.Prefs(context);
        var day = DateTime.Now.ToString("yyyyMMdd");
        var dayKey = "notify_day_" + gameKey;
        var countKey = "notify_count_" + gameKey;
        if (prefs.GetString(dayKey, null) != day)
        {
            prefs.Edit()!.PutString(dayKey, day)!.PutInt(countKey, 0)!.Apply();
        }
        var count = prefs.GetInt(countKey, 0);
        if (count >= 2)
            return false;
        prefs.Edit()!.PutInt(countKey, count + 1)!.Apply();
        return true;
    }

    private static void CancelNotification(Context context, int id)
    {
        try
        {
            var nm = context.GetSystemService(Context.NotificationService) as NotificationManager;
            nm?.Cancel(id);
        }
        catch
        {
            // 忽略
        }
    }

    // ---------------- 应用内降级提示 ----------------

    public static void SetInAppHint(Context context, string text, string page)
    {
        try
        {
            ReminderPrefs.Prefs(context).Edit()!
                .PutString(KeyInAppText, text)
                .PutLong(KeyInAppTs, DateTimeOffset.UtcNow.ToUnixTimeSeconds())
                .PutString(KeyInAppPage, page)
                .Apply();
        }
        catch
        {
            // 忽略
        }
    }

    public static (string Text, string Page)? GetInAppHint(Context context)
    {
        var prefs = ReminderPrefs.Prefs(context);
        var text = prefs.GetString(KeyInAppText, null);
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var ts = prefs.GetLong(KeyInAppTs, 0);
        if (DateTimeOffset.UtcNow.ToUnixTimeSeconds() - ts > 24 * 3600)
            return null;
        return (text!, prefs.GetString(KeyInAppPage, "Overview") ?? "Overview");
    }

    public static void ClearInAppHint(Context context)
    {
        ReminderPrefs.Prefs(context).Edit()!
            .Remove(KeyInAppText)
            .Remove(KeyInAppTs)
            .Remove(KeyInAppPage)
            .Apply();
    }

    public static List<RoleReminderState> GetRoleStates(Context context)
    {
        var states = LoadJson(ReminderPrefs.Prefs(context), KeyRoleStates, new Dictionary<string, RoleReminderState>());
        return states.Values.ToList();
    }

    public static int? GetStaminaDailyCount(Context context, string gameKey)
    {
        var prefs = ReminderPrefs.Prefs(context);
        var day = DateTime.Now.ToString("yyyyMMdd");
        if (prefs.GetString("notify_day_" + gameKey, null) != day)
            return 0;
        return prefs.GetInt("notify_count_" + gameKey, 0);
    }

    private static T LoadJson<T>(ISharedPreferences prefs, string key, T fallback)
    {
        try
        {
            var text = prefs.GetString(key, null);
            if (string.IsNullOrWhiteSpace(text))
                return fallback;
            return JsonSerializer.Deserialize<T>(text, JsonOptions) ?? fallback;
        }
        catch
        {
            return fallback;
        }
    }

    private static void SaveJson<T>(ISharedPreferences prefs, string key, T value)
    {
        try
        {
            prefs.Edit()!.PutString(key, JsonSerializer.Serialize(value, JsonOptions))!.Apply();
        }
        catch
        {
            // 忽略
        }
    }
}
