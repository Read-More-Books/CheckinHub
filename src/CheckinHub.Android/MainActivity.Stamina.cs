using Android.App;
using Android.Content;
using Android.OS;
using Android.Text;
using Android.Views;
using Android.Widget;
using CheckinHub.Android.Platform;
using CheckinHub.Android.Ui;
using Orientation = Android.Widget.Orientation;

namespace CheckinHub.Android;

public partial class MainActivity
{
    private string _permStatusKey = string.Empty;
    private string? _pendingNotifyPage;

    private TimeSpan InfoCacheWindow => TimeSpan.FromMinutes(ReminderPrefs.InfoCacheMinutes(this));

    private bool AutoRefreshOnOpenEnabled() => ReminderPrefs.AutoRefreshOnOpen(this);

    private void OnAppForegroundForReminders()
    {
        try
        {
            StaminaReminderScheduler.EnsureScheduledOnStart(this);
            TryOpenPendingNotificationTarget();
            RefreshPermissionStates(allowRender: true);
        }
        catch
        {
            // 前台钩子失败不影响界面
        }
    }

    private void RefreshPermissionStates(bool allowRender)
    {
        var notif = ReminderPermissions.HasNotificationPermission(this);
        var exact = ReminderPermissions.HasExactAlarmPermission(this);
        var battery = ReminderPermissions.IsIgnoringBatteryOptimizations(this);
        var stateKey = $"{notif}|{exact}|{battery}|{ReminderPermissions.IsChannelEnabled(this, StaminaReminderNotifier.StaminaFullChannel)}|{ReminderPermissions.IsChannelEnabled(this, StaminaReminderNotifier.ActivityEndingChannel)}";

        UpdatePermState(ReminderPrefs.KeyPermNotificationState, notif);
        UpdatePermState(ReminderPrefs.KeyPermExactAlarmState, exact);
        UpdatePermState(ReminderPrefs.KeyPermBatteryState, battery);

        if (allowRender && _permStatusKey.Length > 0 && _permStatusKey != stateKey && _page == AppPage.Settings && _shellRow != null && !IsBusy)
        {
            _settingsDirty = true;
            RenderPage();
        }
        _permStatusKey = stateKey;
    }

    private void UpdatePermState(string key, bool granted)
    {
        var current = ReminderPrefs.GetPermState(this, key);
        if (granted && current != 1)
            ReminderPrefs.SetPermState(this, key, 1);
        else if (!granted && current == 1)
            ReminderPrefs.SetPermState(this, key, 2);
    }

    // ---------------- 通知点击打开对应游戏页 ----------------

    private void CaptureNotificationIntent(Intent? intent)
    {
        var page = intent?.GetStringExtra(StaminaReminderNotifier.ExtraNotifyPage);
        if (string.IsNullOrWhiteSpace(page))
            return;
        _pendingNotifyPage = page;
        intent!.RemoveExtra(StaminaReminderNotifier.ExtraNotifyPage);
    }

    private void TryOpenPendingNotificationTarget()
    {
        CaptureNotificationIntent(Intent);
        if (string.IsNullOrWhiteSpace(_pendingNotifyPage))
            return;
        if (_shellRow == null || _pageHost == null)
        {
            _root?.PostDelayed(() => TryOpenPendingNotificationTarget(), 120);
            return;
        }
        var page = Enum.TryParse<AppPage>(_pendingNotifyPage, out var parsed) ? parsed : AppPage.Overview;
        _pendingNotifyPage = null;
        SelectPage(page);
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        CaptureNotificationIntent(intent);
        TryOpenPendingNotificationTarget();
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, global::Android.Content.PM.Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        if (requestCode != ReminderPermissions.RequestCodeNotification)
            return;
        var granted = grantResults.Length > 0 && grantResults[0] == global::Android.Content.PM.Permission.Granted;
        ReminderPrefs.SetPermState(this, ReminderPrefs.KeyPermNotificationState, granted ? 1 : 2);
        SetStatus(granted ? "通知已开启" : "通知未开启，将只用应用内提示");
        if (_page == AppPage.Settings)
        {
            _settingsDirty = true;
            RenderPage();
        }
    }

    // ---------------- 权限说明与跳转 ----------------

    private void ShowPermissionExplain(
        string title, string message, Action onAllow, Action? onLater = null)
    {
        new AlertDialog.Builder(this)
            .SetTitle(title)
            .SetMessage(message)
            .SetPositiveButton("允许", (_, _) =>
            {
                UiKit.Haptic(_root);
                onAllow();
            })
            .SetNegativeButton("以后再说", (_, _) =>
            {
                onLater?.Invoke();
            })
            .Show();
    }

    private void ShowPermissionPath(string title, string path)
    {
        new AlertDialog.Builder(this)
            .SetTitle(title)
            .SetMessage($"请手动前往：\n{path}")
            .SetPositiveButton("知道了", (_, _) => { })
            .Show();
    }

    private void RequestNotificationPermissionWithExplain()
    {
        if (ReminderPermissions.HasNotificationPermission(this))
        {
            ReminderPrefs.SetPermState(this, ReminderPrefs.KeyPermNotificationState, 1);
            return;
        }
        var state = ReminderPrefs.GetPermState(this, ReminderPrefs.KeyPermNotificationState);
        if (state == 0)
        {
            ShowPermissionExplain("开启通知", "用于提醒体力回满与活动到期。",
                () =>
                {
                    if (Build.VERSION.SdkInt >= BuildVersionCodes.Tiramisu)
                    {
                        RequestPermissions(new[] { ReminderPermissions.PostNotifications }, ReminderPermissions.RequestCodeNotification);
                    }
                    else
                    {
                        OpenNotificationSettingsPage();
                    }
                },
                () =>
                {
                    ReminderPrefs.SetPermState(this, ReminderPrefs.KeyPermNotificationState, 2);
                    if (_page == AppPage.Settings)
                        RenderPage();
                });
        }
        else
        {
            OpenNotificationSettingsPage();
        }
    }

    private void OpenNotificationSettingsPage()
    {
        if (ReminderPermissions.TryOpenNotificationSettings(this))
            ReminderPrefs.SetPermState(this, ReminderPrefs.KeyPermNotificationState, 2);
        else
            ShowPermissionPath("开启通知", "设置 → 应用 → CheckinHub → 通知");
    }

    /// <summary>开启提醒类开关时：仅在首次未询问过时解释并申请，被拒后不再自动弹。</summary>
    private void EnsureNotificationPermissionOnEnable()
    {
        if (ReminderPermissions.HasNotificationPermission(this))
        {
            ReminderPrefs.SetPermState(this, ReminderPrefs.KeyPermNotificationState, 1);
            return;
        }
        if (ReminderPrefs.GetPermState(this, ReminderPrefs.KeyPermNotificationState) == 0)
            RequestNotificationPermissionWithExplain();
    }

    private void OnExactAlarmAction()
    {
        if (ReminderPermissions.HasExactAlarmPermission(this))
        {
            ReminderPrefs.SetPermState(this, ReminderPrefs.KeyPermExactAlarmState, 1);
            return;
        }
        var state = ReminderPrefs.GetPermState(this, ReminderPrefs.KeyPermExactAlarmState);
        if (state == 0)
        {
            ShowPermissionExplain("精确闹钟",
                "用于在体力回满前 30 分钟和回满时准时提醒；未开启时改为按周期检查。",
                () => OpenExactAlarmPage(),
                () =>
                {
                    ReminderPrefs.SetPermState(this, ReminderPrefs.KeyPermExactAlarmState, 2);
                    if (_page == AppPage.Settings)
                        RenderPage();
                });
        }
        else
        {
            OpenExactAlarmPage();
        }
    }

    private void OpenExactAlarmPage()
    {
        ReminderPrefs.SetPermState(this, ReminderPrefs.KeyPermExactAlarmState, 2);
        if (!ReminderPermissions.TryOpenExactAlarmSettings(this))
            ShowPermissionPath("精确闹钟", "设置 → 应用 → CheckinHub → 闹钟和提醒（或 特殊应用权限 → 闹钟和提醒）");
    }

    private void OnBatteryAction()
    {
        if (ReminderPermissions.IsIgnoringBatteryOptimizations(this))
        {
            ReminderPrefs.SetPermState(this, ReminderPrefs.KeyPermBatteryState, 1);
            return;
        }
        var state = ReminderPrefs.GetPermState(this, ReminderPrefs.KeyPermBatteryState);
        if (state == 0)
        {
            ShowPermissionExplain("后台运行",
                "用于让后台周期检查更稳定；未开启时系统省电可能延后刷新。",
                () => OpenBatteryPage(),
                () =>
                {
                    ReminderPrefs.SetPermState(this, ReminderPrefs.KeyPermBatteryState, 2);
                    if (_page == AppPage.Settings)
                        RenderPage();
                });
        }
        else
        {
            OpenBatteryPage();
        }
    }

    private void OpenBatteryPage()
    {
        ReminderPrefs.SetPermState(this, ReminderPrefs.KeyPermBatteryState, 2);
        if (!ReminderPermissions.TryOpenBatteryOptimizationSettings(this))
            ShowPermissionPath("后台运行", "设置 → 应用 → CheckinHub → 电池 → 允许后台运行");
    }

    private void OpenChannelOrGuide(string channelId, string channelName)
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.O)
            return;
        StaminaReminderNotifier.EnsureChannels(this);
        if (!ReminderPermissions.TryOpenChannelSettings(this, channelId))
            ShowPermissionPath($"{channelName}通知", $"设置 → 应用 → CheckinHub → 通知 → {channelName}");
    }

    // ---------------- 刷新设置分组 ----------------

    private LinearLayout BuildRefreshSettingsGroup()
    {
        var group = BuildSettingsGroup("刷新");

        var openSwitch = new ToggleSwitch(this);
        openSwitch.SetMotion(_motionEnabled);
        openSwitch.SetOn(ReminderPrefs.AutoRefreshOnOpen(this));
        openSwitch.Toggled += (_, _) =>
        {
            ReminderPrefs.SaveBool(this, ReminderPrefs.KeyAutoRefreshOpen, openSwitch.IsOn);
            SetStatus(openSwitch.IsOn
                ? "打开应用自动刷新已开启：启动时会联网校验登录态并读取资源"
                : "打开应用自动刷新已关闭：启动只显示上次读取的本地数据");
        };
        AddSettingRow(group, "打开 App 自动刷新", "默认关闭；普通启动只显示上次读取的本地数据，不联网校验登录态。开启后仅在启动且当前页展示数据时，对已过缓存有效期、未冷却的已勾选角色刷新资源与活动；访问次数过多可能触发平台风控。不含战绩、不因回前台触发。", openSwitch);

        // 「回前台自动刷新」已删除：不保留开关，不在任何生命周期入口发请求。旧偏好由默认迁移永久关闭。
        var bgSwitch = new ToggleSwitch(this);
        bgSwitch.SetMotion(_motionEnabled);
        bgSwitch.SetOn(ReminderPrefs.BackgroundRefreshEnabled(this));
        bgSwitch.Toggled += (_, _) =>
        {
            ReminderPrefs.SaveBool(this, ReminderPrefs.KeyBgRefreshEnabled, bgSwitch.IsOn);
            StaminaReminderScheduler.Reschedule(this);
            var anyReminder = ReminderPrefs.StaminaReminderEnabled(this) || ReminderPrefs.ActivityReminderEnabled(this);
            SetStatus(!bgSwitch.IsOn
                ? "后台刷新已关闭，已有提醒不会在后台定时检查"
                : anyReminder
                    ? "后台刷新已开启：只查已勾选角色，验证/登录冷却账号会跳过"
                    : "后台刷新已开启，还需主动开启满体提醒或活动提醒才会定时运行");
        };
        AddSettingRow(group, "后台刷新", "默认关闭；只在后台查询已勾选账号与角色。主动开启提醒时会一并打开。", bgSwitch);

        // 后台周期：预设 + 自定义时分
        var currentCycle = ReminderPrefs.CycleMinutes(this);
        var cyclePresets = new (int Minutes, string Label)[]
        {
            (15, "15 分钟"), (30, "30 分钟"), (60, "1 小时"),
            (180, "3 小时"), (360, "6 小时"), (720, "12 小时"),
        };
        var cycleContent = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var cycleChips = BuildChipRow(cyclePresets.Select(p => (p.Label, currentCycle == p.Minutes, (Action)(() =>
        {
            ReminderPrefs.SaveInt(this, ReminderPrefs.KeyStaminaCycleMinutes, p.Minutes);
            StaminaReminderScheduler.Reschedule(this);
            SetStatus($"后台周期已设为 {p.Label}");
            RenderPage();
        }))).ToList());
        cycleContent.AddView(cycleChips);
        var customCycleRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        customCycleRow.SetGravity(GravityFlags.CenterVertical);
        customCycleRow.SetPadding(0, UiKit.Dp(8), 0, 0);
        var cycleLabel = UiKit.Text(this, "自定义", 12f, Palette.Text3);
        customCycleRow.AddView(cycleLabel);
        var hoursInput = BuildNumberInput((currentCycle / 60).ToString(), 44);
        var minInput = BuildNumberInput((currentCycle % 60).ToString(), 44);
        AddInputWithSuffix(customCycleRow, hoursInput, "小时");
        AddInputWithSuffix(customCycleRow, minInput, "分钟");
        var cycleSave = new AuroraButton(this, "保存", 0, ButtonKind.Secondary, small: true);
        cycleSave.Click += (_, _) =>
        {
            if (!int.TryParse(hoursInput.Text, out var h) || !int.TryParse(minInput.Text, out var m) || h < 0 || m < 0 || m > 59)
            {
                ShowToast("请输入正确的小时和分钟");
                return;
            }
            var total = h * 60 + m;
            if (total < 15)
            {
                ShowToast("后台周期最短 15 分钟");
                return;
            }
            if (total > 1440)
            {
                ShowToast("后台周期最长 24 小时");
                return;
            }
            ReminderPrefs.SaveInt(this, ReminderPrefs.KeyStaminaCycleMinutes, total);
            StaminaReminderScheduler.Reschedule(this);
            SetStatus($"后台周期已设为 {FormatHourMinute(total)}");
            RenderPage();
        };
        var saveLp = new LinearLayout.LayoutParams(UiKit.Dp(58), UiKit.Dp(32)) { LeftMargin = UiKit.Dp(8) };
        customCycleRow.AddView(cycleSave, saveLp);
        cycleContent.AddView(customCycleRow);
        AddSettingContent(group, "后台周期", "默认 6 小时，仅后台刷新与提醒同时开启时生效；系统可能延迟，最短 15 分钟。", cycleContent);

        // 缓存有效期
        var cache = ReminderPrefs.InfoCacheMinutes(this);
        var cachePresets = new (int Minutes, string Label)[]
        {
            (1, "1 分钟"), (5, "5 分钟"), (10, "10 分钟"), (30, "30 分钟"), (60, "60 分钟"),
        };
        var cacheContent = BuildChipRow(cachePresets.Select(p => (p.Label, cache == p.Minutes, (Action)(() =>
        {
            ReminderPrefs.SaveInt(this, ReminderPrefs.KeyInfoCacheMinutes, p.Minutes);
            SetStatus($"缓存有效期已设为 {p.Label}");
            RenderPage();
        }))).ToList());
        AddSettingContent(group, "缓存有效期", "按账号记录各自成功时间；有效期内启动不重复取资源。资源与战绩是独立缓存、分别手动刷新。", cacheContent);

        // 未刷新提示阈值：显示上次读取的数据，超过这个时长提示及时更新；默认 6 小时。
        var staleHours = ReminderPrefs.InfoStaleHours(this);
        var stalePresets = new (int Hours, string Label)[]
        {
            (1, "1 小时"), (3, "3 小时"), (6, "6 小时"), (12, "12 小时"), (24, "24 小时"), (48, "48 小时"),
        };
        var staleContent = BuildChipRow(stalePresets.Select(p => (p.Label, staleHours == p.Hours, (Action)(() =>
        {
            ReminderPrefs.SaveInt(this, ReminderPrefs.KeyInfoStaleHours, p.Hours);
            SetStatus($"未刷新提醒阈值已设为 {p.Label}");
            _settingsDirty = true;
            RenderPage();
        }))).ToList());
        AddSettingContent(group, "未刷新提醒阈值", "未刷新时直接显示上次读取的数据与读取时间；超过这个时长会提示点「刷新」及时更新。默认 6 小时。", staleContent);
        return group;
    }

    // ---------------- 提醒设置分组 ----------------

    private LinearLayout BuildReminderSettingsGroup()
    {
        var group = BuildSettingsGroup("提醒与权限");
        RefreshPermissionStates(allowRender: false);

        // 满体提醒
        var staminaSwitch = new ToggleSwitch(this);
        staminaSwitch.SetMotion(_motionEnabled);
        staminaSwitch.SetOn(ReminderPrefs.StaminaReminderEnabled(this));
        staminaSwitch.Toggled += (_, _) =>
        {
            var openedBackground = ReminderPrefs.EnableReminderWithBackground(this, ReminderPrefs.KeyStaminaReminderEnabled, staminaSwitch.IsOn);
            StaminaReminderScheduler.Reschedule(this);
            SetStatus(staminaSwitch.IsOn
                ? openedBackground ? "满体提醒已开启，并已主动打开后台刷新；只查已勾选角色" : "满体提醒已开启"
                : "满体提醒已关闭");
            if (staminaSwitch.IsOn)
                EnsureNotificationPermissionOnEnable();
        };
        AddSettingRow(group, "满体提醒", "默认关闭；开启时一并打开后台刷新，只查已勾选角色并记录各账号状态。", staminaSwitch);

        // 提前提醒分钟
        var advance = ReminderPrefs.AdvanceMinutes(this);
        var advanceRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        advanceRow.SetGravity(GravityFlags.CenterVertical);
        var advInput = BuildNumberInput(advance.ToString(), 56);
        advanceRow.AddView(advInput);
        var advSuffix = UiKit.Text(this, "分钟", 12f, Palette.Text3);
        advSuffix.SetPadding(UiKit.Dp(6), 0, 0, 0);
        advanceRow.AddView(advSuffix);
        var advSave = new AuroraButton(this, "保存", 0, ButtonKind.Secondary, small: true);
        advSave.Click += (_, _) =>
        {
            if (!int.TryParse(advInput.Text, out var minutes) || minutes < 5 || minutes > 240)
            {
                ShowToast("请输入 5–240 之间的分钟数");
                return;
            }
            ReminderPrefs.SaveInt(this, ReminderPrefs.KeyStaminaAdvanceMinutes, minutes);
            StaminaReminderScheduler.ReArmAll(this);
            SetStatus($"提前提醒已设为 {minutes} 分钟");
            RenderPage();
        };
        advSave.LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(58), UiKit.Dp(32)) { LeftMargin = UiKit.Dp(8) };
        advanceRow.AddView(advSave);
        AddSettingContent(group, "提前提醒", "默认提前 30 分钟；系统可能稍有延迟。", advanceRow);

        // 夜间免打扰
        var quietSwitch = new ToggleSwitch(this);
        quietSwitch.SetMotion(_motionEnabled);
        quietSwitch.SetOn(ReminderPrefs.QuietEnabled(this));
        quietSwitch.Toggled += (_, _) =>
        {
            ReminderPrefs.SaveBool(this, ReminderPrefs.KeyQuietEnabled, quietSwitch.IsOn);
            SetStatus($"夜间免打扰已{(quietSwitch.IsOn ? "开启" : "关闭")}");
        };
        AddSettingRow(group, "夜间免打扰", "开启后只静默通知，不弹横幅。", quietSwitch);

        var quietContent = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var quietRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        quietRow.SetGravity(GravityFlags.CenterVertical);
        var quietStart = BuildNumberInput(FormatHourMinute(ReminderPrefs.QuietStartMinutes(this)), 70);
        quietStart.InputType = InputTypes.ClassText;
        var quietEnd = BuildNumberInput(FormatHourMinute(ReminderPrefs.QuietEndMinutes(this)), 70);
        quietEnd.InputType = InputTypes.ClassText;
        quietRow.AddView(quietStart);
        var dash = UiKit.Text(this, "至", 12f, Palette.Text3);
        dash.SetPadding(UiKit.Dp(8), 0, UiKit.Dp(8), 0);
        quietRow.AddView(dash);
        quietRow.AddView(quietEnd);
        var quietSave = new AuroraButton(this, "保存", 0, ButtonKind.Secondary, small: true);
        quietSave.Click += (_, _) =>
        {
            if (!TryParseHourMinute(quietStart.Text, out var start) || !TryParseHourMinute(quietEnd.Text, out var end))
            {
                ShowToast("请输入 HH:mm 格式，如 23:00");
                return;
            }
            ReminderPrefs.SaveInt(this, ReminderPrefs.KeyQuietStart, start);
            ReminderPrefs.SaveInt(this, ReminderPrefs.KeyQuietEnd, end);
            SetStatus($"夜间时段已设为 {FormatHourMinute(start)}–{FormatHourMinute(end)}");
            RenderPage();
        };
        quietSave.LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(58), UiKit.Dp(32)) { LeftMargin = UiKit.Dp(8) };
        quietRow.AddView(quietSave);
        quietContent.AddView(quietRow);
        AddSettingContent(group, "免打扰时段", "默认 23:00–8:00，可自行修改。", quietContent);

        // 活动到期提醒
        var activitySwitch = new ToggleSwitch(this);
        activitySwitch.SetMotion(_motionEnabled);
        activitySwitch.SetOn(ReminderPrefs.ActivityReminderEnabled(this));
        activitySwitch.Toggled += (_, _) =>
        {
            var openedBackground = ReminderPrefs.EnableReminderWithBackground(this, ReminderPrefs.KeyActivityReminderEnabled, activitySwitch.IsOn);
            StaminaReminderScheduler.Reschedule(this);
            SetStatus(activitySwitch.IsOn
                ? openedBackground ? "活动到期提醒已开启，并已主动打开后台刷新；只查已勾选角色" : "活动到期提醒已开启"
                : "活动到期提醒已关闭");
            if (activitySwitch.IsOn)
                EnsureNotificationPermissionOnEnable();
        };
        AddSettingRow(group, "活动到期提醒", "默认关闭；开启时一并打开后台刷新，只查已勾选角色并记录各账号状态。", activitySwitch);

        var mask = ReminderPrefs.ActivityLeadMask(this);
        var leadItems = new List<(string, bool, Action)>
        {
            ("3 天", (mask & 4) != 0, () => ToggleLeadMask(4)),
            ("1 天", (mask & 2) != 0, () => ToggleLeadMask(2)),
            ("当天", (mask & 1) != 0, () => ToggleLeadMask(1)),
        };
        var leadContent = BuildChipRow(leadItems);
        AddSettingContent(group, "提前天数", "可多选；没有结束时间的活动不提醒。", leadContent);

        // 两个 App 端通知渠道开关
        var fullSwitch = new ToggleSwitch(this);
        fullSwitch.SetMotion(_motionEnabled);
        fullSwitch.SetOn(ReminderPrefs.NotifyStaminaFull(this));
        fullSwitch.Toggled += (_, _) =>
        {
            ReminderPrefs.SaveBool(this, ReminderPrefs.KeyNotifyStaminaFull, fullSwitch.IsOn);
            SetStatus($"体力已满通知已{(fullSwitch.IsOn ? "开启" : "关闭")}");
            if (fullSwitch.IsOn)
                EnsureNotificationPermissionOnEnable();
        };
        AddSettingRow(group, "体力已满通知", "单独关闭「体力已满」通知渠道。", fullSwitch);

        var actSwitch = new ToggleSwitch(this);
        actSwitch.SetMotion(_motionEnabled);
        actSwitch.SetOn(ReminderPrefs.NotifyActivityEnding(this));
        actSwitch.Toggled += (_, _) =>
        {
            ReminderPrefs.SaveBool(this, ReminderPrefs.KeyNotifyActivityEnding, actSwitch.IsOn);
            SetStatus($"活动即将结束通知已{(actSwitch.IsOn ? "开启" : "关闭")}");
            if (actSwitch.IsOn)
                EnsureNotificationPermissionOnEnable();
        };
        AddSettingRow(group, "活动即将结束通知", "单独关闭「活动即将结束」通知渠道。", actSwitch);

        // 通知权限
        var notifGranted = ReminderPermissions.HasNotificationPermission(this);
        var notifState = ReminderPrefs.GetPermState(this, ReminderPrefs.KeyPermNotificationState);
        var notifTrailing = notifGranted
            ? BuildBadge("已同意", true)
            : BuildPermissionButton(notifState == 0 ? "开启通知" : "去开启", RequestNotificationPermissionWithExplain);
        AddSettingRow(group, "通知权限",
            notifGranted ? "已授权；未授权时只显示应用内提示条。" : "未授权时只显示应用内提示条。",
            notifTrailing);

        // 系统通知渠道状态（外部被关闭时明确提示）
        if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
        {
            foreach (var (channelId, name) in new[]
                     {
                         (StaminaReminderNotifier.StaminaFullChannel, "体力已满"),
                         (StaminaReminderNotifier.ActivityEndingChannel, "活动即将结束"),
                     })
            {
                var enabled = ReminderPermissions.IsChannelEnabled(this, channelId);
                var trailing = enabled
                    ? BuildBadge("已开启", true)
                    : BuildPermissionButton("去开启", () => OpenChannelOrGuide(channelId, name));
                AddSettingRow(group, $"{name}渠道",
                    enabled ? "系统通知渠道已开启。" : "系统已关闭此渠道，点击去开启。", trailing);
            }
        }

        // 精确闹钟
        var exactGranted = ReminderPermissions.HasExactAlarmPermission(this);
        var exactState = ReminderPrefs.GetPermState(this, ReminderPrefs.KeyPermExactAlarmState);
        var exactTrailing = exactGranted
            ? BuildBadge("已同意", true)
            : BuildPermissionButton(exactState == 0 ? "开启" : "去开启", OnExactAlarmAction);
        AddSettingRow(group, "精确闹钟",
            exactGranted ? "准时提醒已开启。" : "未开启时改为按周期检查。", exactTrailing);

        // 后台运行（电池优化）
        var batteryGranted = ReminderPermissions.IsIgnoringBatteryOptimizations(this);
        var batteryState = ReminderPrefs.GetPermState(this, ReminderPrefs.KeyPermBatteryState);
        var batteryTrailing = batteryGranted
            ? BuildBadge("已同意", true)
            : BuildPermissionButton(batteryState == 0 ? "开启" : "去开启", OnBatteryAction);
        AddSettingRow(group, "后台运行",
            batteryGranted ? "已允许后台运行。" : "未开启时省电策略可能延后刷新。", batteryTrailing);

        var tip = UiKit.Text(this,
            "后台刷新与提醒默认关闭，主动开启提醒时才会一并打开后台；周期最短 15 分钟。只查已勾选角色；网络失败与平台验证/限流分开记录，验证或登录冷却账号自动跳过。",
            10.5f, Palette.Text3);
        tip.SetLineSpacing(0, 1.4f);
        tip.SetPadding(UiKit.Dp(14), UiKit.Dp(8), UiKit.Dp(14), UiKit.Dp(12));
        group.AddView(tip);
        return group;
    }

    private void ToggleLeadMask(int bit)
    {
        var mask = ReminderPrefs.ActivityLeadMask(this);
        mask ^= bit;
        if (mask == 0)
        {
            ShowToast("至少保留一个提前天数");
            return;
        }
        ReminderPrefs.SaveInt(this, ReminderPrefs.KeyActivityLeadMask, mask);
        SetStatus("提醒天数已更新");
        RenderPage();
    }

    private TextView BuildPermissionButton(string label, Action onClick)
    {
        var button = UiKit.Text(this, label, 11f, Palette.Accent, bold: true);
        button.SetPadding(UiKit.Dp(10), UiKit.Dp(5), UiKit.Dp(10), UiKit.Dp(5));
        button.Background = UiKit.Ripple(
            UiKit.RoundRect(Palette.AccentSoft, 999, Palette.Alpha(Palette.Accent, 0.25f), 1),
            Palette.InkAlpha(20), 999);
        button.Clickable = true;
        button.Click += (_, _) => onClick();
        return button;
    }

    private LinearLayout BuildChipRow(List<(string Label, bool Active, Action OnClick)> items)
    {
        var scroll = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var chip = BuildFilterChipSmall(item.Label, item.Active, item.OnClick);
            if (i > 0 && chip.LayoutParameters is LinearLayout.LayoutParams lp)
            {
                lp.LeftMargin = UiKit.Dp(6);
                chip.LayoutParameters = lp;
            }
            row.AddView(chip);
        }
        scroll.AddView(row);
        var wrapper = new LinearLayout(this) { Orientation = Orientation.Vertical };
        wrapper.AddView(scroll);
        return wrapper;
    }

    private EditText BuildNumberInput(string text, int widthDp)
    {
        var input = new EditText(this)
        {
            Text = text,
            TextSize = 12f,
            InputType = InputTypes.ClassNumber,
        };
        input.SetTextColor(Palette.Text);
        input.SetHintTextColor(Palette.Text4);
        input.SetPadding(UiKit.Dp(8), UiKit.Dp(7), UiKit.Dp(8), UiKit.Dp(7));
        input.Background = UiKit.RoundRect(Palette.InputBg, 9, Palette.Line, 1);
        input.LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(widthDp), UiKit.Dp(34));
        input.SetSingleLine(true);
        return input;
    }

    private void AddInputWithSuffix(LinearLayout row, EditText input, string suffix)
    {
        if (row.ChildCount > 0)
        {
            if (input.LayoutParameters is LinearLayout.LayoutParams lp)
                lp.LeftMargin = UiKit.Dp(6);
        }
        row.AddView(input);
        var text = UiKit.Text(this, suffix, 12f, Palette.Text3);
        text.SetPadding(UiKit.Dp(5), 0, UiKit.Dp(4), 0);
        row.AddView(text);
    }

    private void AddSettingContent(LinearLayout group, string title, string description, View content)
    {
        var row = new LinearLayout(this) { Orientation = Orientation.Vertical };
        row.SetPadding(UiKit.Dp(14), UiKit.Dp(13), UiKit.Dp(14), UiKit.Dp(12));
        var heading = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        heading.SetGravity(GravityFlags.CenterVertical);
        heading.AddView(BuildSettingGlyph(title, 32f), new LinearLayout.LayoutParams(UiKit.Dp(32), UiKit.Dp(32)) { RightMargin = UiKit.Dp(11) });
        var words = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var titleView = UiKit.Text(this, title, 14f, Palette.Text, bold: true);
        titleView.SetLineSpacing(0f, 1.24f);
        words.AddView(titleView, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        var desc = UiKit.Text(this, description, 12f, Palette.Text2);
        desc.SetLineSpacing(0, 1.42f);
        desc.SetPadding(0, UiKit.Dp(4), 0, 0);
        words.AddView(desc, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        heading.AddView(words, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        row.AddView(heading);
        var controls = new LinearLayout(this) { Orientation = Orientation.Vertical };
        controls.SetPadding(0, UiKit.Dp(11), 0, 0);
        controls.AddView(content);
        row.AddView(controls);
        group.AddView(row);
        group.AddView(UiKit.Divider(this));
    }

    private static string FormatHourMinute(int minutes)
        => $"{Math.Clamp(minutes, 0, 1439) / 60:00}:{Math.Clamp(minutes, 0, 1439) % 60:00}";

    private static bool TryParseHourMinute(string? text, out int minutes)
    {
        minutes = 0;
        if (string.IsNullOrWhiteSpace(text))
            return false;
        var parts = text.Trim().Replace('：', ':').Split(':');
        if (parts.Length != 2 || !int.TryParse(parts[0], out var h) || !int.TryParse(parts[1], out var m))
            return false;
        if (h < 0 || h > 23 || m < 0 || m > 59)
            return false;
        minutes = h * 60 + m;
        return true;
    }

    // ---------------- 应用内降级提示条 ----------------

    private View? BuildReminderHintBanner()
    {
        var hint = StaminaReminderNotifier.GetInAppHint(this);
        if (hint == null)
            return null;
        var panel = UiKit.GlassPanel(this);
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(UiKit.Dp(12), UiKit.Dp(10), UiKit.Dp(10), UiKit.Dp(10));
        var icon = UiKit.Icon(this, Resource.Drawable.ic_alert_triangle, 16, Palette.Warning);
        row.AddView(icon);
        var text = UiKit.Text(this, hint.Value.Text, 11.5f, Palette.Text2);
        text.SetLineSpacing(0, 1.35f);
        text.SetPadding(UiKit.Dp(8), 0, UiKit.Dp(6), 0);
        row.AddView(text, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        var open = UiKit.Text(this, "查看", 10.5f, Palette.Accent, bold: true);
        open.SetPadding(UiKit.Dp(6), UiKit.Dp(4), UiKit.Dp(6), UiKit.Dp(4));
        open.Clickable = true;
        open.Click += (_, _) =>
        {
            StaminaReminderNotifier.ClearInAppHint(this);
            var page = Enum.TryParse<AppPage>(hint.Value.Page, out var parsed) ? parsed : AppPage.Overview;
            SelectPage(page);
        };
        row.AddView(open);
        var dismiss = UiKit.Text(this, "知道了", 10.5f, Palette.Text3, bold: true);
        dismiss.SetPadding(UiKit.Dp(6), UiKit.Dp(4), UiKit.Dp(6), UiKit.Dp(4));
        dismiss.Clickable = true;
        dismiss.Click += (_, _) =>
        {
            StaminaReminderNotifier.ClearInAppHint(this);
            RenderPage();
        };
        row.AddView(dismiss);
        panel.AddView(row);
        return panel;
    }
}
