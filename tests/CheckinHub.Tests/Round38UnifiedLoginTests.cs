using System.Text.RegularExpressions;

namespace CheckinHub.Tests;

/// <summary>v3.10.01：全软件共用完整登录中心；抽卡不再使用临时只读扫码，任何入口登录都保存完整账号并可复用。</summary>
internal static class Round38UnifiedLoginTests
{
    private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
    private static void Contains(string text, string value, string what)
        => Check(text.Contains(value, StringComparison.Ordinal), what + " (missing: " + value + ")");
    private static void NotContains(string text, string value, string what)
        => Check(!text.Contains(value, StringComparison.Ordinal), what + " (unexpected: " + value + ")");
    private static string SourceRoot()
    {
        var root = AppContext.BaseDirectory;
        while (root.Length > 0 && !Directory.Exists(Path.Combine(root, "src", "CheckinHub.Core"))) root = Directory.GetParent(root)?.FullName ?? string.Empty;
        if (root.Length == 0) throw new InvalidOperationException("source root not found");
        return root;
    }
    private static string Source(string relative) => File.ReadAllText(Path.Combine(SourceRoot(), relative));

    public static void Run(Action<string, Action> run)
    {
        run("R61 unified login chooser: one implementation exposes every MiHoYo method and saves a complete encrypted account", () =>
        {
            var dialogs = Source("src/CheckinHub.Android/MainActivity.Dialogs.cs");
            var adapter = Source("src/CheckinHub.Core/Adapters/MiHoYoAdapter.cs");
            Contains(adapter, "public sealed class MiHoYoAdapter : ICommunityAdapter, IPhoneLoginAdapter, IPasswordLoginAdapter", "MiHoYo adapter implements all full-login capabilities");
            Contains(adapter, "public bool SupportsQrLogin => true;", "QR available");
            Contains(adapter, "public bool SupportsPasswordLogin => true;", "password available");
            Contains(dialogs, "AddMethod(Resource.Drawable.ic_key, \"账号密码登录\"", "password method in shared chooser");
            Contains(dialogs, "AddMethod(Resource.Drawable.ic_phone, label, desc, () => ShowPhoneLoginDialog(community, target));", "phone method in shared chooser");
            Contains(dialogs, "AddMethod(Resource.Drawable.ic_qr_code, \"扫码登录\"", "QR method in shared chooser");
            Contains(dialogs, "AddMethod(Resource.Drawable.ic_key, importLabel, importDesc, () => ShowManualImportDialog(community, target));", "import method in shared chooser");
            Contains(dialogs, "AddMethod(Resource.Drawable.ic_key, \"账号密码登录\", passwordDesc, () => ShowPasswordLoginDialog(community, target));", "chooser passes relogin target to password dialog");
            Check(Regex.Matches(dialogs, "await SaveNewAccountAsync\\(account, target\\);").Count == 4, "manual import, QR, phone and Netease fallback all persist with target");
            Contains(dialogs, "existing.Secrets = account.Secrets;", "full encrypted credentials replace the stored session");
            Contains(dialogs, "_store.Save(_profile);", "shared login writes the encrypted profile store");
            Contains(dialogs, "await ValidateAccountAsync(target);", "saved login refreshes roles for later reuse");
        });

        run("R61 all concrete login dialogs route through the shared chooser only outside its own dispatch", () =>
        {
            var root = Path.Combine(SourceRoot(), "src", "CheckinHub.Android");
            var offenders = new List<string>();
            foreach (var file in Directory.GetFiles(root, "MainActivity*.cs"))
            {
                var name = Path.GetFileName(file);
                if (name is "MainActivity.Dialogs.cs" or "MainActivity.PasswordLogin.cs") continue;
                var text = File.ReadAllText(file);
                if (Regex.IsMatch(text, @"Show(Phone|Password|ManualImport|Qr)LoginDialog\(") || Regex.IsMatch(text, @"ShowNeteasePhoneLoginDialog\("))
                    offenders.Add(name);
            }
            Check(offenders.Count == 0, "only shared chooser dispatches concrete login dialogs, offenders: " + string.Join(",", offenders));
            var pages = Source("src/CheckinHub.Android/MainActivity.Pages.cs");
            Contains(pages, "(() => ShowAddMethodDialog(community, null))", "community empty state uses the full chooser");
            NotContains(pages, "ShowPhoneLoginDialog(community, null)", "no reduced phone-only shortcut");
            NotContains(pages, "ShowQrLoginDialog(community, null)", "no separate QR-only shortcut from empty panels");
            NotContains(pages, "ShowManualImportDialog(community, null)", "no separate import-only shortcut from empty panels");
        });

        run("R61 Genshin/ZZZ gacha login opens full shared chooser and never creates an unsaved gacha-only session", () =>
        {
            var gachaLogin = Source("src/CheckinHub.Android/MainActivity.GachaLogin.cs");
            Contains(gachaLogin, "ShowAddMethodDialog(Community.MiHoYo, null)", "no-session path opens the same full login chooser as account page");
            Contains(gachaLogin, "ShowAddMethodDialog(Community.MiHoYo, candidates.Count == 1 ? candidates[0].Account : null)", "relogin targets existing slot or adds different account");
            Contains(gachaLogin, "登录成功会加密保存完整账号并拉取角色", "status explains persisted full account");
            Contains(gachaLogin, "FindStoredLogins(_profile, rule.GameKey)", "later reads reuse saved encrypted account");
            foreach (var banned in new[] { "ShowGachaQrLoginDialog", "AuthorizeGachaFromQrAsync", "BeginQrLoginAsync", "CompleteQrLoginAsync", "PollGachaQrAsync", "TrySaveGachaQrToGallery", "仅读取抽卡记录", "不保存新登录", "com.mihoyo.hyperion" })
                NotContains(gachaLogin, banned, "transient gacha-only login removed: " + banned);
        });

        run("R61 Skland and HSR gacha login open the shared chooser in place with all methods", () =>
        {
            var skland = Source("src/CheckinHub.Android/MainActivity.GachaSkland.cs");
            var hsr = Source("src/CheckinHub.Android/MainActivity.GachaHsrStats.cs");
            Contains(skland, "new AuroraButton(this, \"登录森空岛账号\"", "Skland login is a direct primary action");
            Contains(skland, "ShowAddMethodDialog(Community.Skland, null);", "Skland login opens full chooser with phone/import/QR");
            NotContains(skland, "SelectPage(AppPage.Skland);", "Skland login no longer leaves gacha page for a reduced route");
            Contains(hsr, "ShowAddMethodDialog(Community.MiHoYo, null);", "HSR no-account flow opens full login chooser directly");
            Contains(hsr, "var go = new AuroraButton(this, \"登录 / 添加米游社账号\"", "HSR secondary action is honest about login");
            Contains(hsr, "不用反复登录", "HSR still discloses one-time login and reuse");
            NotContains(hsr, "ShowHsrNeedLoginDialog", "intermediate reduced login prompt removed");
            NotContains(hsr, "去账号页登录", "no page redirect required for login");
            NotContains(hsr, "BeginQrLoginAsync", "login stays inside shared dialog, stats fetch never opens QR");
        });

        run("R61 every successful login persists to the right account slot without overwriting a different identity", () =>
        {
            var dialogs = Source("src/CheckinHub.Android/MainActivity.Dialogs.cs");
            var password = Source("src/CheckinHub.Android/MainActivity.PasswordLogin.cs");
            Check(Regex.Matches(password, "await SaveNewAccountAsync\\(account, target\\);").Count == 1, "password login saves the complete returned account to target");
            NotContains(password, "await SaveNewAccountAsync(account);", "password login never drops relogin target");
            NotContains(dialogs, "await SaveNewAccountAsync(account);", "none of the shared login completions drops relogin target");
            Contains(dialogs, "private async Task SaveNewAccountAsync(AccountRecord account, AccountRecord? replaceTarget = null)", "save helper accepts optional target");
            Contains(dialogs, "replaceTarget.Community == account.Community && _profile.Accounts.Contains(replaceTarget)", "target must be the same community and still saved");
            Contains(dialogs, "account.Identity == replaceTarget.Identity", "different identity is not written over the target account");
            Contains(dialogs, "if (existing != null)", "identity or role UID match still deduplicates same account");
            Contains(dialogs, "existing.Meta = account.Meta;", "new full login metadata replaces old session metadata");
            NotContains(password, "passwordInput.Text = password", "password never echoed or stored");
            NotContains(dialogs, "[\"password\"] =", "password never saved to account secrets");
        });
    }
}
