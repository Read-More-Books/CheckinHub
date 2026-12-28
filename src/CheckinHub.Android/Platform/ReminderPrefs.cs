using Android.Content;
using Android.Runtime;

namespace CheckinHub.Android.Platform;

/// <summary>刷新 / 提醒 / 权限相关设置，统一放在 checkinhub 偏好中，改动即时持久化。</summary>
public static class ReminderPrefs
{
    public const string PrefsName = "checkinhub";

    public const string KeyAutoRefreshOpen = "auto_refresh_open";
    public const string KeyAutoRefreshResume = "auto_refresh_resume";
    public const string KeyBgRefreshEnabled = "bg_refresh_enabled";
    public const string KeyStaminaCycleMinutes = "stamina_refresh_minutes";
    public const string KeyInfoCacheMinutes = "info_cache_minutes";
    public const string KeyInfoStaleHours = "info_stale_hours";
    public const string KeyStaminaReminderEnabled = "stamina_reminder_enabled";
    public const string KeyStaminaAdvanceMinutes = "stamina_advance_minutes";
    public const string KeyQuietEnabled = "quiet_hours_enabled";
    public const string KeyQuietStart = "quiet_start_minutes";
    public const string KeyQuietEnd = "quiet_end_minutes";
    public const string KeyActivityReminderEnabled = "activity_reminder_enabled";
    public const string KeyActivityLeadMask = "activity_lead_mask";
    public const string KeyNotifyStaminaFull = "notify_stamina_full";
    public const string KeyNotifyActivityEnding = "notify_activity_ending";
    public const string KeyUpdateWifiOnly = "update_wifi_only";
    public const string KeyPermNotificationState = "perm_notification_state";
    public const string KeyPermExactAlarmState = "perm_exact_alarm_state";
    public const string KeyPermBatteryState = "perm_battery_state";
    public const string KeyLastInfoRefresh = "last_info_refresh_ts";
    public const string KeyLastBgRefresh = "last_bg_refresh_ts";
    public const string KeyBgFailureCount = "bg_failure_count";
    public const string KeyScheduledInterval = "scheduled_interval_minutes";
    public const string KeyDefaultsV32Migrated = "refresh_defaults_v32_migrated";

    public static ISharedPreferences Prefs(Context context)
        => context.GetSharedPreferences(PrefsName, FileCreationMode.Private)!;

    public static void SaveBool(Context c, string key, bool value)
        => Prefs(c).Edit()!.PutBoolean(key, value)!.Apply();

    public static void SaveInt(Context c, string key, int value)
        => Prefs(c).Edit()!.PutInt(key, value)!.Apply();

    /// <summary>
    /// 打开 App 自动联网刷新默认关闭：冷启动只展示本地缓存，不校验登录态、不请求游戏平台。
    /// 只有用户在刷新设置中显式开启才在启动时刷新；旧版未写入该键的用户自动采用新默认值，已显式开启的保持开启。
    /// </summary>
    public static bool AutoRefreshOnOpen(Context c) => Prefs(c).GetBoolean(KeyAutoRefreshOpen, false);

    /// <summary>回前台自动刷新已删除；保留键只为把旧版本保存的 true 一次性关闭，永不参与调度。</summary>
    public static bool AutoRefreshOnResume(Context c) => false;

    /// <summary>后台周期刷新默认关闭；只有用户主动开启提醒（或显式打开后台刷新）才允许运行。</summary>
    public static bool BackgroundRefreshEnabled(Context c) => Prefs(c).GetBoolean(KeyBgRefreshEnabled, false);

    /// <summary>用户主动开启任一提醒时一并打开后台刷新；返回是否由本次操作打开了后台刷新。关闭提醒不会偷偷把刷新重新打开。</summary>
    public static bool EnableReminderWithBackground(Context c, string reminderKey, bool on)
    {
        var prefs = Prefs(c);
        var opened = false;
        var editor = prefs.Edit()!;
        editor.PutBoolean(reminderKey, on);
        if (on && !prefs.GetBoolean(KeyBgRefreshEnabled, false))
        {
            editor.PutBoolean(KeyBgRefreshEnabled, true);
            opened = true;
        }
        editor.Apply();
        return opened;
    }

    /// <summary>一次性迁移：旧版的 true 可能是默认值而非用户选择。升级后提醒与后台刷新全部回到关闭，需用户重新主动开启。</summary>
    public static void MigrateDefaultsV32(Context c)
    {
        var prefs = Prefs(c);
        if (prefs.GetBoolean(KeyDefaultsV32Migrated, false))
            return;
        prefs.Edit()!
            .PutBoolean(KeyBgRefreshEnabled, false)
            .PutBoolean(KeyAutoRefreshResume, false)
            .PutBoolean(KeyStaminaReminderEnabled, false)
            .PutBoolean(KeyActivityReminderEnabled, false)
            .PutInt(KeyScheduledInterval, 0)
            .PutBoolean(KeyDefaultsV32Migrated, true)
            .Apply();
    }

    public static int CycleMinutes(Context c) => Math.Clamp(Prefs(c).GetInt(KeyStaminaCycleMinutes, 360), 15, 1440);

    public static int InfoCacheMinutes(Context c) => Math.Clamp(Prefs(c).GetInt(KeyInfoCacheMinutes, 5), 1, 1440);

    /// <summary>未刷新数据超过多少小时后提示及时更新；默认 6 小时，可在设置里选择。</summary>
    public static int InfoStaleHours(Context c) => Math.Clamp(Prefs(c).GetInt(KeyInfoStaleHours, 6), 1, 72);

    public static bool StaminaReminderEnabled(Context c) => Prefs(c).GetBoolean(KeyStaminaReminderEnabled, false);

    public static int AdvanceMinutes(Context c) => Math.Clamp(Prefs(c).GetInt(KeyStaminaAdvanceMinutes, 30), 5, 240);

    public static bool QuietEnabled(Context c) => Prefs(c).GetBoolean(KeyQuietEnabled, true);

    public static int QuietStartMinutes(Context c) => Math.Clamp(Prefs(c).GetInt(KeyQuietStart, 23 * 60), 0, 1439);

    public static int QuietEndMinutes(Context c) => Math.Clamp(Prefs(c).GetInt(KeyQuietEnd, 8 * 60), 0, 1439);

    public static bool ActivityReminderEnabled(Context c) => Prefs(c).GetBoolean(KeyActivityReminderEnabled, false);

    /// <summary>bit0=当天，bit1=1 天前，bit2=3 天前；默认全选。</summary>
    public static int ActivityLeadMask(Context c) => Prefs(c).GetInt(KeyActivityLeadMask, 7);

    public static bool NotifyStaminaFull(Context c) => Prefs(c).GetBoolean(KeyNotifyStaminaFull, true);

    public static bool NotifyActivityEnding(Context c) => Prefs(c).GetBoolean(KeyNotifyActivityEnding, true);

    public static bool UpdateWifiOnly(Context c) => Prefs(c).GetBoolean(KeyUpdateWifiOnly, true);

    public static int GetPermState(Context c, string key) => Prefs(c).GetInt(key, 0);

    public static void SetPermState(Context c, string key, int state)
        => SaveInt(c, key, state);

    public static long LastInfoRefreshUnix(Context c) => Prefs(c).GetLong(KeyLastInfoRefresh, 0);

    public static void MarkInfoRefreshSuccess(Context c)
        => Prefs(c).Edit()!.PutLong(KeyLastInfoRefresh, DateTimeOffset.UtcNow.ToUnixTimeSeconds())!.Apply();

    public static long LastBgRefreshUnix(Context c) => Prefs(c).GetLong(KeyLastBgRefresh, 0);

    public static void MarkBgRefresh(Context c, bool success)
    {
        var editor = Prefs(c).Edit();
        if (success)
        {
            editor.PutLong(KeyLastBgRefresh, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            editor.PutInt(KeyBgFailureCount, 0);
        }
        else
        {
            var count = Prefs(c).GetInt(KeyBgFailureCount, 0) + 1;
            editor.PutInt(KeyBgFailureCount, count);
        }
        editor.Apply();
    }

    public static string DataDirectory(Context c)
        => Path.Combine(c.FilesDir?.AbsolutePath ?? c.CacheDir?.AbsolutePath ?? ".", "data");
}
