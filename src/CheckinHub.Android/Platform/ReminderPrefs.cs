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

    public static ISharedPreferences Prefs(Context context)
        => context.GetSharedPreferences(PrefsName, FileCreationMode.Private)!;

    public static void SaveBool(Context c, string key, bool value)
        => Prefs(c).Edit()!.PutBoolean(key, value)!.Apply();

    public static void SaveInt(Context c, string key, int value)
        => Prefs(c).Edit()!.PutInt(key, value)!.Apply();

    public static bool AutoRefreshOnOpen(Context c) => Prefs(c).GetBoolean(KeyAutoRefreshOpen, true);

    public static bool AutoRefreshOnResume(Context c) => Prefs(c).GetBoolean(KeyAutoRefreshResume, true);

    public static bool BackgroundRefreshEnabled(Context c) => Prefs(c).GetBoolean(KeyBgRefreshEnabled, true);

    public static int CycleMinutes(Context c) => Math.Clamp(Prefs(c).GetInt(KeyStaminaCycleMinutes, 360), 15, 1440);

    public static int InfoCacheMinutes(Context c) => Math.Clamp(Prefs(c).GetInt(KeyInfoCacheMinutes, 5), 1, 1440);

    public static bool StaminaReminderEnabled(Context c) => Prefs(c).GetBoolean(KeyStaminaReminderEnabled, true);

    public static int AdvanceMinutes(Context c) => Math.Clamp(Prefs(c).GetInt(KeyStaminaAdvanceMinutes, 30), 5, 240);

    public static bool QuietEnabled(Context c) => Prefs(c).GetBoolean(KeyQuietEnabled, true);

    public static int QuietStartMinutes(Context c) => Math.Clamp(Prefs(c).GetInt(KeyQuietStart, 23 * 60), 0, 1439);

    public static int QuietEndMinutes(Context c) => Math.Clamp(Prefs(c).GetInt(KeyQuietEnd, 8 * 60), 0, 1439);

    public static bool ActivityReminderEnabled(Context c) => Prefs(c).GetBoolean(KeyActivityReminderEnabled, true);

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
