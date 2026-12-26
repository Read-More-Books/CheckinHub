using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Net;
using Android.OS;
using Android.Provider;
using Android.Runtime;

[assembly: UsesPermission("android.permission.POST_NOTIFICATIONS")]
[assembly: UsesPermission("android.permission.SCHEDULE_EXACT_ALARM")]
[assembly: UsesPermission("android.permission.RECEIVE_BOOT_COMPLETED")]
[assembly: UsesPermission("android.permission.REQUEST_IGNORE_BATTERY_OPTIMIZATIONS")]

namespace CheckinHub.Android.Platform;

/// <summary>权限状态检测与精确跳转；任何跳转都用 try/catch 处理 ActivityNotFoundException。</summary>
public static class ReminderPermissions
{
    public const string PostNotifications = "android.permission.POST_NOTIFICATIONS";
    public const int RequestCodeNotification = 9901;

    public static bool HasNotificationPermission(Context context)
    {
        if (Build.VERSION.SdkInt >= BuildVersionCodes.Tiramisu)
            return context.CheckSelfPermission(PostNotifications) == Permission.Granted;
        var nm = context.GetSystemService(Context.NotificationService) as NotificationManager;
        return nm == null || nm.AreNotificationsEnabled();
    }

    public static bool IsChannelEnabled(Context context, string channelId)
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.O)
            return true;
        try
        {
            var nm = context.GetSystemService(Context.NotificationService) as NotificationManager;
            var channel = nm?.GetNotificationChannel(channelId);
            return channel == null || channel.Importance != NotificationImportance.None;
        }
        catch
        {
            return true;
        }
    }

    public static bool HasExactAlarmPermission(Context context)
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.S)
            return true;
        try
        {
            var am = context.GetSystemService(Context.AlarmService) as AlarmManager;
            return am?.CanScheduleExactAlarms() ?? false;
        }
        catch
        {
            return false;
        }
    }

    public static bool IsIgnoringBatteryOptimizations(Context context)
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.M)
            return true;
        try
        {
            var pm = context.GetSystemService(Context.PowerService) as PowerManager;
            return pm?.IsIgnoringBatteryOptimizations(context.PackageName!) ?? false;
        }
        catch
        {
            return false;
        }
    }

    public static bool IsWifiConnected(Context context)
    {
        try
        {
            var cm = context.GetSystemService(Context.ConnectivityService) as ConnectivityManager;
            if (cm == null)
                return false;
            if (Build.VERSION.SdkInt >= BuildVersionCodes.M)
            {
                var network = cm.ActiveNetwork;
                if (network == null)
                    return false;
                var caps = cm.GetNetworkCapabilities(network);
                return caps != null && caps.HasTransport(TransportType.Wifi);
            }
#pragma warning disable CA1422
            return cm.ActiveNetworkInfo?.Type == ConnectivityType.Wifi;
#pragma warning restore CA1422
        }
        catch
        {
            return false;
        }
    }

    /// <summary>1. 通知总开关：ACTION_APP_NOTIFICATION_SETTINGS + EXTRA_APP_PACKAGE。</summary>
    public static bool TryOpenNotificationSettings(Context context)
    {
        try
        {
            var intent = Build.VERSION.SdkInt >= BuildVersionCodes.O
                ? new Intent(Settings.ActionAppNotificationSettings!)
                    .PutExtra(Settings.ExtraAppPackage, context.PackageName!)
                : new Intent(Settings.ActionApplicationDetailsSettings!)
                    .SetData(global::Android.Net.Uri.Parse("package:" + context.PackageName!));
            return Start(context, intent) || TryOpenAppDetails(context);
        }
        catch
        {
            return TryOpenAppDetails(context);
        }
    }

    /// <summary>2. 单个通知渠道：ACTION_CHANNEL_NOTIFICATION_SETTINGS + EXTRA_CHANNEL_ID。</summary>
    public static bool TryOpenChannelSettings(Context context, string channelId)
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.O)
            return TryOpenNotificationSettings(context);
        try
        {
            var intent = new Intent(Settings.ActionChannelNotificationSettings!)
                .PutExtra(Settings.ExtraAppPackage, context.PackageName!)
                .PutExtra(Settings.ExtraChannelId, channelId);
            return Start(context, intent) || TryOpenNotificationSettings(context);
        }
        catch
        {
            return TryOpenNotificationSettings(context);
        }
    }

    /// <summary>3. 精确闹钟：ACTION_REQUEST_SCHEDULE_EXACT_ALARM + package URI（API 31+）。</summary>
    public static bool TryOpenExactAlarmSettings(Context context)
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.S)
            return TryOpenAppDetails(context);
        try
        {
            var intent = new Intent(Settings.ActionRequestScheduleExactAlarm!)
                .SetData(global::Android.Net.Uri.Parse("package:" + context.PackageName!));
            return Start(context, intent) || TryOpenAppDetails(context);
        }
        catch
        {
            return TryOpenAppDetails(context);
        }
    }

    /// <summary>4. 电池优化：ACTION_REQUEST_IGNORE_BATTERY_OPTIMIZATIONS，失败退回应用详情页。</summary>
    public static bool TryOpenBatteryOptimizationSettings(Context context)
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.M)
            return TryOpenAppDetails(context);
        try
        {
            var intent = new Intent("android.settings.REQUEST_IGNORE_BATTERY_OPTIMIZATIONS")
                .SetData(global::Android.Net.Uri.Parse("package:" + context.PackageName!));
            return Start(context, intent) || TryOpenAppDetails(context);
        }
        catch
        {
            return TryOpenAppDetails(context);
        }
    }

    /// <summary>
    /// 打开系统 Wi-Fi 选择界面（不申请定位/扫描权限、不替用户开关 Wi-Fi）。
    /// Android 10+ 优先用系统 Wi-Fi 面板；厂商裁剪或旧系统回退到 WLAN 设置页。
    /// </summary>
    public static bool TryOpenWifiSettings(Context context)
    {
        try
        {
            if (Build.VERSION.SdkInt >= BuildVersionCodes.Q && Start(context, new Intent("android.settings.panel.action.WIFI")))
                return true;
        }
        catch
        {
            // 继续尝试标准设置页
        }
        try
        {
            if (Start(context, new Intent(Settings.ActionWifiSettings!)))
                return true;
        }
        catch
        {
            // 继续尝试无线网络设置
        }
        try
        {
            return Start(context, new Intent(Settings.ActionWirelessSettings!));
        }
        catch
        {
            return false;
        }
    }

    public static bool TryOpenAppDetails(Context context)
    {
        try
        {
            var intent = new Intent(Settings.ActionApplicationDetailsSettings!)
                .SetData(global::Android.Net.Uri.Parse("package:" + context.PackageName!));
            return Start(context, intent);
        }
        catch
        {
            return false;
        }
    }

    private static bool Start(Context context, Intent intent)
    {
        try
        {
            if (context is not Activity)
                intent.AddFlags(ActivityFlags.NewTask);
            context.StartActivity(intent);
            return true;
        }
        catch (ActivityNotFoundException)
        {
            return false;
        }
        catch (Java.Lang.Exception)
        {
            return false;
        }
        catch
        {
            return false;
        }
    }
}
