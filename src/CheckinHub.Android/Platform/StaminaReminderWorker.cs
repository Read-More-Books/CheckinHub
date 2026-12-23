using Android.App;
using Android.Content;
using Android.Runtime;
using AndroidX.Work;
using CheckinHub.Core.Adapters;
using CheckinHub.Core.Models;
using CheckinHub.Core.Services;
using CheckinHub.Core.Storage;

namespace CheckinHub.Android.Platform;

[Register("com.checkinhub.app.StaminaReminderWorker")]
public sealed class StaminaReminderWorker : Worker
{
    private readonly Context _context;

    public StaminaReminderWorker(Context context, WorkerParameters workerParams) : base(context, workerParams)
    {
        _context = context;
    }

    public override Result DoWork()
    {
        var context = ApplicationContext ?? _context;
        try
        {
            var ok = RunAsync(context).GetAwaiter().GetResult();
            return ok ? Result.InvokeSuccess() : Result.InvokeRetry();
        }
        catch
        {
            ReminderPrefs.MarkBgRefresh(context, false);
            return Result.InvokeRetry();
        }
    }

    private static async Task<bool> RunAsync(Context context)
    {
        if (!ReminderPrefs.BackgroundRefreshEnabled(context))
            return true;
        if (!ReminderPrefs.StaminaReminderEnabled(context) && !ReminderPrefs.ActivityReminderEnabled(context))
            return true;

        StaminaReminderNotifier.EnsureChannels(context);
        AppProfile profile;
        try
        {
            var store = new ProfileStore(ReminderPrefs.DataDirectory(context), new AndroidSecretProtector());
            profile = store.Load();
        }
        catch
        {
            ReminderPrefs.MarkBgRefresh(context, false);
            return false;
        }
        if (profile.Accounts.Count == 0)
            return true;

        try
        {
            var deviceIds = new AndroidSklandDeviceIdProvider(ReminderPrefs.DataDirectory(context));
            var registry = new AdapterRegistry(new ICommunityAdapter[]
            {
                new MiHoYoAdapter(() => profile.Settings.DeviceId),
                new KuroAdapter(),
                new SklandAdapter(deviceIds),
                new NeteaseAdapter(),
            });
            var service = new GameInfoService(registry);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(150));
            var results = await service.QueryAllAsync(profile.Accounts, cts.Token).ConfigureAwait(false);
            var selected = results.Where(s => IsSelected(profile, s)).ToList();
            if (selected.Count == 0)
                return true;

            var usable = selected.Count(s => s.State is InfoState.Ok or InfoState.Partial);
            if (usable == 0)
            {
                ReminderPrefs.MarkBgRefresh(context, false);
                // 登录失效/验证码不是瞬时故障，等下一个周期；网络类错误交给 WorkManager 退避重试。
                var transient = selected.Any(s => s.State == InfoState.Error);
                return !transient;
            }

            ReminderPrefs.MarkBgRefresh(context, true);
            StaminaReminderNotifier.ProcessSnapshots(context, selected, DateTimeOffset.Now);
            return true;
        }
        catch (OperationCanceledException)
        {
            ReminderPrefs.MarkBgRefresh(context, false);
            return false;
        }
        catch
        {
            ReminderPrefs.MarkBgRefresh(context, false);
            return false;
        }
    }

    private static bool IsSelected(AppProfile profile, GameInfoSnapshot snapshot)
    {
        var account = profile.Accounts.FirstOrDefault(a => a.Id == snapshot.AccountId);
        if (account == null)
            return false;
        if (account.Roles.Count == 0)
            return true;
        var match = account.Roles.FirstOrDefault(r =>
                        r.Uid == snapshot.Uid &&
                        (string.IsNullOrWhiteSpace(snapshot.RoleName) || r.Name == snapshot.RoleName))
                    ?? account.Roles.FirstOrDefault(r => !string.IsNullOrWhiteSpace(r.Name) && r.Name == snapshot.RoleName);
        return match?.Selected ?? false;
    }
}

[BroadcastReceiver(Enabled = true, Exported = false)]
[Register("com.checkinhub.app.StaminaAlarmReceiver")]
public sealed class StaminaAlarmReceiver : BroadcastReceiver
{
    public override void OnReceive(Context context, Intent intent)
    {
        try
        {
            var roleKey = intent.GetStringExtra(StaminaReminderScheduler.ExtraRoleKey) ?? string.Empty;
            var isFull = intent.GetBooleanExtra(StaminaReminderScheduler.ExtraIsFull, true);
            StaminaReminderNotifier.HandleAlarm(context, roleKey, isFull, DateTimeOffset.Now);
        }
        catch
        {
            // 闹钟处理失败不崩溃
        }
    }
}

[BroadcastReceiver(Enabled = true, Exported = true)]
[IntentFilter(new[] { "android.intent.action.BOOT_COMPLETED", "android.intent.action.MY_PACKAGE_REPLACED" })]
[Register("com.checkinhub.app.StaminaBootReceiver")]
public sealed class StaminaBootReceiver : BroadcastReceiver
{
    public override void OnReceive(Context context, Intent intent)
    {
        try
        {
            StaminaReminderScheduler.Reschedule(context);
        }
        catch
        {
            // 开机重排失败时下次打开 App 再尝试
        }
    }
}
