using CheckinHub.Core.Updates;

namespace CheckinHub.Tests;

/// <summary>v3.11.01 修复：安装新版本后重新打开 App 不直接提示更新。冷启动必查一次、默认恢复开启并迁移旧的强制关闭值。</summary>
internal static class Round40LaunchUpdatePromptTests
{
    private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
    private static void Has(string source, string token, string what) => Check(source.Contains(token, StringComparison.Ordinal), what + " (missing: " + token + ")");
    private static string Root()
    {
        var root = AppContext.BaseDirectory;
        for (var i = 0; i < 10 && !Directory.Exists(Path.Combine(root, "src", "CheckinHub.Android")); i++) root = Path.GetDirectoryName(root) ?? root;
        return root;
    }
    private static string Source(string relative) => File.ReadAllText(Path.Combine(Root(), relative.Replace('/', Path.DirectorySeparatorChar))).Replace("\r\n", "\n");
    private static string Between(string source, string start, string end)
    {
        var a = source.IndexOf(start, StringComparison.Ordinal);
        var b = a < 0 ? -1 : source.IndexOf(end, a + start.Length, StringComparison.Ordinal);
        if (a < 0 || b <= a) throw new InvalidOperationException("section not found: " + start);
        return source[a..b];
    }

    public static void Run(Action<string, Action> run)
    {
        run("R67 cold launch is due even after a recent successful check or ordinary failure backoff; only an active server rate-limit window defers it", () =>
        {
            const long now = 1_800_000_000L;
            const long hour = 3600L;
            // 发布新版本前刚成功核对过：旧逻辑会静默跳过最多 12 小时，这正是打开 App 不提示的直接原因之一。
            Check(!UpdateSchedule.IsDue(now, now - hour, now - hour, 0, 0), "recent success would suppress warm resume checks");
            Check(UpdateSchedule.IsLaunchCheckDue(now, 0), "cold launch must not be suppressed by recent success");
            Check(UpdateSchedule.IsLaunchCheckDue(now, now - 100), "expired rate-limit marker does not suppress launch");
            Check(UpdateSchedule.IsLaunchCheckDue(now, now), "rate-limit boundary equal to now allows a launch check");
            Check(!UpdateSchedule.IsLaunchCheckDue(now, now + 1), "active server rate-limit still blocks launch retry");
            Check(!UpdateSchedule.IsLaunchCheckDue(now, now + 120), "future server cooldown is respected at cold launch");
            Check(UpdateSchedule.IsLaunchCheckDue(now, now - 24 * hour), "old rate-limit marker eventually expires for launch");
            Check(!UpdateSchedule.IsDue(now, 0, now - 60, 0, 1), "first failure still throttles warm resume");
            Check(UpdateSchedule.IsLaunchCheckDue(now, 0), "ordinary failure backoff does not hide a new version on the next cold launch");
        });

        run("R67 legacy opt-in default is repaired once: schema 3 writes auto_update=true for existing installs; new installs default on and later explicit off survives", () =>
        {
            var main = Source("src/CheckinHub.Android/MainActivity.cs");
            Has(main, "private const int PrefSchemaCurrent = 3;", "preference schema bumped for one-time repair");
            var load = Between(main, "var prefSchema = _prefs.GetInt(\"pref_schema\", 0);", "RefreshMotionPolicy();");
            Has(load, "if (prefSchema < PrefSchemaCurrent)\n        {\n            _autoUpdateEnabled = true;\n            _prefs.Edit()!.PutBoolean(\"auto_update\", true)!.PutInt(\"pref_schema\", PrefSchemaCurrent)!.Apply();\n        }", "legacy schema2/older installs get update prompts enabled once");
            Has(load, "else\n        {\n            _autoUpdateEnabled = _prefs.GetBoolean(\"auto_update\", true);\n        }", "new installs default on; explicit opt-out is read back after migration");
            var persist = Between(main, "private void PersistPrefs()", "private void ApplyMotionSetting()");
            Has(persist, "PutBoolean(\"auto_update\", _autoUpdateEnabled)!", "setting a later opt-out is persisted");
            Has(persist, "PutInt(\"pref_schema\", PrefSchemaCurrent)!", "saving preferences keeps schema at 3 so migration does not repeat");
            Check(!load.Contains("_autoUpdateEnabled = false;", StringComparison.Ordinal), "migration no longer disables updates on launch");
        });

        run("R67 launch path is wired end to end: startup owns the first forced check, warm resume cannot race it, and found updates open the dialog without manual mode", () =>
        {
            var main = Source("src/CheckinHub.Android/MainActivity.cs");
            var update = Source("src/CheckinHub.Android/MainActivity.Update.cs");
            var pages = Source("src/CheckinHub.Android/MainActivity.Pages.cs");
            var startup = Between(main, "private async Task OnStartupAsync()", "if (_profile.Accounts.Count == 0)");
            Check(startup.IndexOf("await Task.Delay(80);", StringComparison.Ordinal) < startup.IndexOf("_startupUpdateCheckScheduled = true;", StringComparison.Ordinal), "startup handoff flag is set before dispatch");
            Has(startup, "_startupUpdateCheckScheduled = true;\n        if (_autoUpdateEnabled)\n            _ = CheckForUpdatesAsync(manual: false, launch: true);", "startup dispatches forced auto check when enabled");
            var resume = Between(main, "protected override void OnResume()", "protected override void OnPause()");
            Has(resume, "if (_autoUpdateEnabled && _startupUpdateCheckScheduled)\n            _ = CheckForUpdatesAsync(manual: false);", "initial resume waits for startup and warm resume stays gated by the setting");
            var helper = Between(update, "private bool IsAutoUpdateCheckDue(bool launch = false)", "private void RecordUpdateSuccess()");
            Has(helper, "if (launch)\n                return UpdateSchedule.IsLaunchCheckDue(now, rateLimitUntil);", "launch flag reaches the new Core rule");
            Has(helper, "return UpdateSchedule.IsDue(now,\n                _prefs.GetLong(PrefUpdateLastSuccess, 0),", "warm resume still uses the persisted 12-hour scheduler");
            var check = Between(update, "private async Task CheckForUpdatesAsync(bool manual, bool launch = false)", "private bool IsAutoUpdateCheckDue(bool launch = false)");
            Has(check, "if (!manual && !IsAutoUpdateCheckDue(launch))\n            return;", "automatic callers pass launch to the gate; manual callers bypass it");
            Has(check, "if (manual)\n                SetManualUpdateNotice($\"发现新版本 v{result.Update.Version} · {DateTime.Now:HH:mm} 已检查\", Palette.Warning);\n            ShowUpdateDialog(result.Update, current);", "manual notice stays manual-only, then new-version dialog opens for both automatic and manual checks");
            var toggle = Between(pages, "updateSwitch.Toggled += (_, _) =>", "AddSettingRow(updateGroup, \"自动检查更新\"");
            Has(toggle, "if (_autoUpdateEnabled)\n                _ = CheckForUpdatesAsync(manual: false, launch: true);", "turning the switch on immediately runs the same forced check");
        });
    }
}
