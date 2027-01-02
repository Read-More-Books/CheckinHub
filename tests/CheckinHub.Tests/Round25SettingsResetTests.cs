using System.Text.RegularExpressions;

namespace CheckinHub.Tests;

/// <summary>恢复默认设置：清全部应用偏好/壁纸/保留网页登录并停后台任务，账号与历史不动；开发规则双推与 ponytail 常驻。</summary>
internal static class Round25SettingsResetTests
{
    private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
    private static string Root()
    {
        var root = AppContext.BaseDirectory;
        for (var i = 0; i < 10 && !Directory.Exists(Path.Combine(root, "src", "CheckinHub.Android")); i++) root = Path.GetDirectoryName(root) ?? root;
        return root;
    }
    private static string Source(string relative) => File.ReadAllText(Path.Combine(Root(), relative.Replace('/', Path.DirectorySeparatorChar))).Replace("\r\n", "\n");
    private static void Has(string source, string token, string what) { Check(source.Contains(token, StringComparison.Ordinal), what + " (missing: " + token + ")"); }
    private static void HasNot(string source, string token, string what) { Check(!source.Contains(token, StringComparison.Ordinal), what + " (unexpected: " + token + ")"); }

    public static void Run(Action<string, Action> run)
    {
        run("R34 rules: ponytail is opt-in and every push updates GitHub and Gitee main", () =>
        {
            var rules = Source("AGENTS.md");
            HasNot(rules, "ponytail", "ponytail is not enabled by default rules");
            Has(rules, "**每次提交推送必须同时推送 GitHub 和 Gitee**", "dual remote push mandatory");
            Has(rules, "以两个远端引用都指向本次提交为完成标准", "push completion requires both refs");
            Has(rules, "发布 APK、tag 与更新线上 feed 仍按发布流程另行核验", "source push is not automatic binary release");
        });

        run("R34 complete reset: clears all preferences and wallpaper, disables auto checkin and background work, preserves accounts/history", () =>
        {
            var main = Source("src/CheckinHub.Android/MainActivity.cs");
            Has(main, "_prefs = GetSharedPreferences(\"checkinhub\", FileCreationMode.Private)!;", "all settings and reminders use one preference file");
            Has(Source("src/CheckinHub.Android/MainActivity.Pages.cs"), "_profile.Settings.AutoCheckinOnStartup = autoSwitch.IsOn;", "auto checkin is persisted in profile settings");
            var reset = Source("src/CheckinHub.Android/MainActivity.SettingsReset.cs");
            Has(reset, "if (_profile.Settings.AutoCheckinOnStartup)", "only rewrite profile when a profile setting differs from default");
            Has(reset, "_profile.Settings.AutoCheckinOnStartup = false;\n                signSettingsChanged = true;", "reset disables auto check-in");
            Has(reset, "_profile.Settings.SafeCheckinMode = true;\n                if (_registry.Get(Community.MiHoYo) is CheckinHub.Core.Adapters.MiHoYoAdapter mi)\n                    mi.SafeCheckinMode = true;\n                signSettingsChanged = true;", "reset restores preventive safe mode in profile and live adapter");
            Has(reset, "if (signSettingsChanged)\n                _store.Save(_profile);", "reset saves changed sign settings once");
            Has(reset, "_prefs.Edit()!.Clear()!.Commit()", "synchronous clear of every shared preference including appearance/reminders/update/retention");
            Has(reset, "backgroundPath + \".tmp\"", "interrupted wallpaper temp is removed too");
            Has(reset, "if (File.Exists(path)) File.Delete(path);", "private wallpaper copy erased");
            Has(reset, "StaminaReminderScheduler.Reschedule(this);", "cleared defaults cancel WorkManager and exact alarms");
            Has(reset, "WuwaCloudWebData.ClearEphemeral();", "retained web login cookies/storage cleared");
            Has(reset, "if (!_prefs.Edit()!.Clear()!.Commit())", "clear failure reported, not silent success");
            Has(reset, "设置尚未恢复，请重试", "wallpaper delete failure does not clear other settings");
            Has(reset, "_settingsDirty = true;\n        _reopenSettingsAfterRecreate = true;\n        ShowToast", "recreate reloads defaults at settings");
            Has(reset, "Recreate();", "apply defaults to live UI and process state");
            foreach (var forbidden in new[] { "Directory.Delete", "DeleteAllData", "gacha-records", "accounts.json", "File.Move", "File.WriteAll", "_profile.Accounts", "RemoveAccount" })
                HasNot(reset, forbidden, "reset does not delete user data or accounts");
            Has(reset, "不会删除账号、签到历史或抽卡记录", "destructive scope stated truthfully");
        });

        run("R34 settings UI: discoverable reset button with explicit confirm, cancel does nothing, accessibility label and scope copy", () =>
        {
            var pages = Source("src/CheckinHub.Android/MainActivity.Pages.cs");
            var reset = Source("src/CheckinHub.Android/MainActivity.SettingsReset.cs");
            var start = pages.IndexOf("var resetRow = new LinearLayout", StringComparison.Ordinal);
            Check(start > 0 && start > pages.IndexOf("var dataGroup = BuildSettingsGroup", StringComparison.Ordinal), "reset lives in settings data group");
            Has(pages, "new AuroraButton(this, \"恢复默认设置\", Resource.Drawable.ic_refresh, ButtonKind.Secondary, small: true)", "one clear full-row control");
            Has(pages, "一键恢复软件原本的设置，包括主题、壁纸、透明度、排版、动效、提醒与更新", "scope includes all settings and wallpaper");
            Has(pages, "不会删除账号、签到历史或抽卡记录", "history promise visible before tap");
            Has(pages, "resetSettings.ContentDescription = \"恢复全部默认设置，不影响账号和历史记录\";", "screen reader label");
            Has(pages, "resetSettings.Click += (_, _) => ShowResetAllSettingsConfirmDialog();", "tap opens confirmation");
            Has(reset, "cancel.Click += (_, _) => CloseModal();", "cancel closes without reset");
            Has(reset, "CloseModal();\n                ResetAllSettings();", "confirm invokes reset");
            Has(reset, "自定义壁纸及保留的网页登录状态将被清除", "confirm explains non-record settings erased");
            Check(!Regex.IsMatch(pages, @"resetSettings\.Click.*ResetAllSettings\(\)", RegexOptions.Singleline), "button cannot bypass confirmation");
        });
    }
}
