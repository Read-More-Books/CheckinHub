using Android.App;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using CheckinHub.Android.Platform;
using CheckinHub.Android.Ui;
using CheckinHub.Core.Models;
using Orientation = Android.Widget.Orientation;

namespace CheckinHub.Android;

// 恢复默认只清设置、外观文件与网页登录保留；账号、签到/抽卡历史、诊断文件不在此范围。
public partial class MainActivity
{
    private void ShowResetAllSettingsConfirmDialog()
    {
        OpenModal(card =>
        {
            var iconBox = new FrameLayout(this);
            iconBox.Background = UiKit.RoundRect(Palette.DangerSoft, 12, Palette.Alpha(Palette.Danger, 0.22f), 1);
            var icon = UiKit.Icon(this, Resource.Drawable.ic_alert_triangle, 22, Palette.Danger);
            icon.LayoutParameters = new FrameLayout.LayoutParams(UiKit.Dp(22), UiKit.Dp(22)) { Gravity = GravityFlags.Center };
            iconBox.AddView(icon);
            card.AddView(iconBox, new FrameLayout.LayoutParams(UiKit.Dp(42), UiKit.Dp(42)) { BottomMargin = UiKit.Dp(12) });
            card.AddView(UiKit.Text(this, "恢复默认设置？", 16f, Palette.Text, bold: true));
            var message = UiKit.Text(this,
                "将恢复主题、壁纸、透明度、排版、动效、触感、提醒、刷新、更新和自动签到等全部设置。自定义壁纸及保留的网页登录状态将被清除。不会删除账号、签到历史或抽卡记录。",
                11.5f, Palette.Text2);
            message.SetPadding(0, UiKit.Dp(8), 0, 0);
            message.SetLineSpacing(0, 1.45f);
            card.AddView(message);
            var actions = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            actions.SetGravity(GravityFlags.End);
            actions.SetPadding(0, UiKit.Dp(16), 0, 0);
            var cancel = new AuroraButton(this, "取消", 0, ButtonKind.Secondary);
            cancel.Click += (_, _) => CloseModal();
            actions.AddView(cancel);
            var reset = new AuroraButton(this, "恢复默认", Resource.Drawable.ic_refresh, ButtonKind.DangerFilled);
            actions.AddView(reset, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, UiKit.Dp(36)) { LeftMargin = UiKit.Dp(8) });
            card.AddView(actions);
            reset.Click += (_, _) =>
            {
                CloseModal();
                ResetAllSettings();
            };
        });
    }

    internal static bool TryDeleteWallpaper(string backgroundPath)
    {
        foreach (var path in new[] { backgroundPath, backgroundPath + ".tmp" })
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch
            {
                return false;
            }
        }
        return true;
    }

    private void ResetAllSettings()
    {
        if (_appearanceBusy) return;
        if (!TryDeleteWallpaper(_backgroundPath))
        {
            ShowToast("无法移除自定义壁纸，设置尚未恢复，请重试");
            return;
        }
        try
        {
            var signSettingsChanged = false;
            if (_profile.Settings.AutoCheckinOnStartup)
            {
                _profile.Settings.AutoCheckinOnStartup = false;
                signSettingsChanged = true;
            }
            if (!_profile.Settings.SafeCheckinMode)
            {
                _profile.Settings.SafeCheckinMode = true;
                if (_registry.Get(Community.MiHoYo) is CheckinHub.Core.Adapters.MiHoYoAdapter mi)
                    mi.SafeCheckinMode = true;
                signSettingsChanged = true;
            }
            if (signSettingsChanged)
                _store.Save(_profile);
        }
        catch
        {
            ShowToast("恢复默认设置失败，设置尚未清除，请重试");
            return;
        }
        if (!_prefs.Edit()!.Clear()!.Commit())
        {
            ShowToast("恢复默认设置失败，请重试");
            return;
        }
        // 清空后按默认值关闭后台刷新并取消旧周期任务/精确闹钟，再做一次性存储清理。
        StaminaReminderScheduler.Reschedule(this);
        WuwaCloudWebData.ClearEphemeral();
        _settingsDirty = true;
        _reopenSettingsAfterRecreate = true;
        ShowToast("已恢复默认设置；账号与历史记录保持不变");
        Recreate();
    }
}
