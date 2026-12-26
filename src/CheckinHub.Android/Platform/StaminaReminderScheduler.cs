using Android.App;
using Android.Content;
using Android.OS;
using AndroidX.Work;

namespace CheckinHub.Android.Platform;

/// <summary>后台周期任务（WorkManager）与精确闹钟调度；失败由 WorkManager 指数退避。</summary>
public static class StaminaReminderScheduler
{
    public const string WorkName = "checkinhub_stamina_refresh";
    public const string ExtraRoleKey = "role_key";
    public const string ExtraIsFull = "is_full";
    public const int MinCycleMinutes = 15;

    public static void EnsureScheduledOnStart(Context context)
    {
        try
        {
            StaminaReminderNotifier.EnsureChannels(context);
            ReminderPrefs.MigrateDefaultsV32(context);
            var prefs = ReminderPrefs.Prefs(context);
            var scheduled = prefs.GetInt(ReminderPrefs.KeyScheduledInterval, 0);
            var wantScheduled = ReminderPrefs.BackgroundRefreshEnabled(context)
                                && (ReminderPrefs.StaminaReminderEnabled(context) || ReminderPrefs.ActivityReminderEnabled(context));
            if (!wantScheduled)
            {
                // 即使迁移已把间隔标记清零，也必须取消旧版可能留下的唯一周期任务。
                Reschedule(context);
                return;
            }
            var minutes = ReminderPrefs.CycleMinutes(context);
            if (scheduled != minutes)
            {
                Reschedule(context);
                return;
            }
            ReArmAll(context);
        }
        catch
        {
            // 调度失败不阻塞界面，下次启动/开机重试
        }
    }

    public static void Reschedule(Context context)
    {
        try
        {
            StaminaReminderNotifier.EnsureChannels(context);
            ReminderPrefs.MigrateDefaultsV32(context);
            var wantScheduled = ReminderPrefs.BackgroundRefreshEnabled(context)
                                && (ReminderPrefs.StaminaReminderEnabled(context) || ReminderPrefs.ActivityReminderEnabled(context));
            if (!wantScheduled)
            {
                CancelPeriodic(context);
                CancelAllAlarms(context);
                ReminderPrefs.SaveInt(context, ReminderPrefs.KeyScheduledInterval, 0);
                return;
            }

            var minutes = ReminderPrefs.CycleMinutes(context);
            EnqueuePeriodic(context, minutes);
            ReminderPrefs.SaveInt(context, ReminderPrefs.KeyScheduledInterval, minutes);
            if (ReminderPrefs.StaminaReminderEnabled(context))
                ReArmAll(context);
            else
                CancelAllAlarms(context);
        }
        catch
        {
            // 个别 ROM 的 WorkManager 初始化异常时保留旧任务
        }
    }

    private static void EnqueuePeriodic(Context context, int minutes)
    {
        var constraints = new Constraints.Builder()
            .SetRequiredNetworkType(NetworkType.Connected)
            .Build();
        var request = PeriodicWorkRequest.Builder.From<StaminaReminderWorker>(TimeSpan.FromMinutes(Math.Max(MinCycleMinutes, minutes)))
            .SetConstraints(constraints)
            .SetBackoffCriteria(BackoffPolicy.Exponential, TimeSpan.FromMinutes(30))
            .Build();
        WorkManager.GetInstance(context)
            .EnqueueUniquePeriodicWork(WorkName, ExistingPeriodicWorkPolicy.Replace, request);
    }

    private static void CancelPeriodic(Context context)
    {
        try
        {
            WorkManager.GetInstance(context).CancelUniqueWork(WorkName);
        }
        catch
        {
            // 忽略
        }
    }

    public static void ReArmAll(Context context)
    {
        if (!ReminderPrefs.StaminaReminderEnabled(context))
            return;
        foreach (var state in StaminaReminderNotifier.GetRoleStates(context))
        {
            if (!state.FullNotified && state.FullAt > DateTimeOffset.UtcNow.ToUnixTimeSeconds())
                ScheduleForState(context, state, DateTimeOffset.Now);
        }
    }

    public static void ScheduleForState(Context context, RoleReminderState state, DateTimeOffset now)
    {
        CancelForRole(context, state.RoleKey);
        if (!ReminderPrefs.StaminaReminderEnabled(context))
            return;
        // 无精确闹钟权限时自动降级为周期任务，不排精确闹钟。
        if (!ReminderPermissions.HasExactAlarmPermission(context))
            return;
        var am = context.GetSystemService(Context.AlarmService) as AlarmManager;
        if (am == null || state.FullAt <= 0)
            return;
        var nowMs = now.ToUnixTimeMilliseconds();
        var fullMs = state.FullAt * 1000L;
        if (fullMs <= nowMs + 1000)
            return;
        var advanceSec = ReminderPrefs.AdvanceMinutes(context) * 60L;
        var preMs = fullMs - advanceSec * 1000L;
        if (preMs > nowMs + 5000)
            ScheduleAlarm(context, am, state.RoleKey, false, preMs);
        ScheduleAlarm(context, am, state.RoleKey, true, fullMs);
    }

    public static void CancelForRole(Context context, string roleKey)
    {
        try
        {
            var am = context.GetSystemService(Context.AlarmService) as AlarmManager;
            if (am == null || string.IsNullOrWhiteSpace(roleKey))
                return;
            CancelAlarm(context, am, roleKey, false);
            CancelAlarm(context, am, roleKey, true);
        }
        catch
        {
            // 忽略
        }
    }

    public static void CancelAllAlarms(Context context)
    {
        try
        {
            foreach (var state in StaminaReminderNotifier.GetRoleStates(context))
                CancelForRole(context, state.RoleKey);
        }
        catch
        {
            // 忽略
        }
    }

    private static void ScheduleAlarm(Context context, AlarmManager am, string roleKey, bool isFull, long triggerMs)
    {
        try
        {
            var intent = new Intent(context, typeof(StaminaAlarmReceiver));
            intent.PutExtra(ExtraRoleKey, roleKey);
            intent.PutExtra(ExtraIsFull, isFull);
            var flags = PendingIntentFlags.UpdateCurrent;
            if (Build.VERSION.SdkInt >= BuildVersionCodes.M)
                flags |= PendingIntentFlags.Immutable;
            var pi = PendingIntent.GetBroadcast(context, RequestCode(roleKey, isFull), intent, flags);
            if (pi == null)
                return;
            if (Build.VERSION.SdkInt >= BuildVersionCodes.M)
                am.SetExactAndAllowWhileIdle(AlarmType.RtcWakeup, triggerMs, pi);
            else
                am.SetExact(AlarmType.RtcWakeup, triggerMs, pi);
        }
        catch
        {
            // 无精确闹钟权限或厂商限制时自动降级为周期任务
        }
    }

    private static void CancelAlarm(Context context, AlarmManager am, string roleKey, bool isFull)
    {
        var intent = new Intent(context, typeof(StaminaAlarmReceiver));
        intent.PutExtra(ExtraRoleKey, roleKey);
        intent.PutExtra(ExtraIsFull, isFull);
        var flags = PendingIntentFlags.NoCreate;
        if (Build.VERSION.SdkInt >= BuildVersionCodes.M)
            flags |= PendingIntentFlags.Immutable;
        var pi = PendingIntent.GetBroadcast(context, RequestCode(roleKey, isFull), intent, flags);
        if (pi != null)
            am.Cancel(pi);
    }

    private static int RequestCode(string roleKey, bool isFull)
    {
        unchecked
        {
            uint hash = 2166136261;
            foreach (var ch in roleKey)
            {
                hash ^= ch;
                hash *= 16777619;
            }
            return (int)(hash & 0x3FFFFFF) + (isFull ? 400000 : 0);
        }
    }
}
