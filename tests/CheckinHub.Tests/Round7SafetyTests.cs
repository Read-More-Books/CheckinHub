using System.Text.Json;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CheckinHub.Core.Models;

namespace CheckinHub.Tests;

/// <summary>R14: 风控未完成语义、奖励来源、自动启动默认关闭、派遣明细与全页大图标回归。离线纯逻辑/源码接线测试。</summary>
internal static class Round7SafetyTests
{
    private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
    private static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what}: expected [{expected}], got [{actual}]");
    }
    private static void Contains(string haystack, string needle, string what)
        => Check(haystack.Contains(needle, StringComparison.Ordinal), what + " (missing: " + needle + ")");

    private static CheckinOutcome Row(string account, bool ok, bool already = false, bool verify = false, string rewards = "", bool calendar = false)
        => new()
        {
            AccountId = account, AccountName = account, Community = Community.MiHoYo,
            Step = "游戏签到", Game = "原神", Success = ok, AlreadySigned = already,
            RequiresVerification = verify, Rewards = rewards, RewardIsCalendar = calendar,
            Message = verify ? "未完成 · 需要安全验证" : ok ? "游戏签到成功" : "未完成",
        };

    public static void Run(Action<string, Action> run)
    {
        run("R14 safety: verification challenge stays unfinished, never promoted to completed by reward data", () =>
        {
            var pending = Row("a", false, verify: true, rewards: "杏仁豆腐 ×3", calendar: true);
            var totals = CheckinResultPresentation.Count(new[] { pending });
            Equal(0, totals.Completed, "risk challenge is not completed");
            Equal(1, totals.Unfinished, "risk challenge is unfinished");
            Equal(1, totals.VerificationRequired, "risk challenge is counted as pending verification");
            Equal("未完成 · 1 项待验证", CheckinResultPresentation.AccountStatus(new[] { pending }), "account header says pending verification");
            Equal(string.Empty, CheckinResultPresentation.RewardBadge(pending), "unfinished row never presents a reward badge");
            Check(!pending.Success && pending.Success == false && !pending.AlreadySigned, "no implicit success flag");
        });

        run("R14 safety: mixed account headline separates completed items from unfinished and verification-pending items", () =>
        {
            var rows = new[]
            {
                Row("a", true, rewards: "摩拉 ×1000"),
                Row("a", false, verify: true),
                Row("a", true, already: true, rewards: "杏仁豆腐 ×3"),
                Row("a", false),
                Row("b", true, already: true),
            };
            var n = CheckinResultPresentation.Count(rows);
            Equal(3, n.Completed, "new successes and already-signed both completed");
            Equal(2, n.Unfinished, "explicit failure and verification both unfinished");
            Equal(1, n.VerificationRequired, "only explicit verification counts as pending verification");
            var empty = CheckinResultPresentation.Count(Array.Empty<CheckinOutcome>());
            Equal(0, empty.Completed, "empty input has zero completed");
            Equal(0, empty.Unfinished, "empty input has zero unfinished");
            Equal(0, empty.VerificationRequired, "empty input has zero pending verification");
        });

        run("R14 safety: headline reports completed, unfinished and pending count without legacy settled wording", () =>
        {
            var rows = new[] { Row("a", true), Row("a", false, verify: true), Row("b", true, already: true) };
            var head = CheckinResultPresentation.Headline(rows, new DateTime(2026, 12, 26, 15, 8, 0), "全部社区", false);
            Equal("15:08 · 全部社区 · 已完成 2 项 · 未完成 1 项（其中 1 项待安全验证）", head, "explicit item counts");
            Check(!head.Contains("落定") && !head.Contains("失败项"), "removed vague settled/failed item counts");
            Check(CheckinResultPresentation.Headline(rows, new DateTime(2026, 12, 26, 15, 8, 0), "全部社区", true).Contains("已停止"), "stopped remains visible");
            Equal("已完成 1 · 未完成 1（1 项待验证）", CheckinResultPresentation.AccountStatus(rows.Where(r => r.AccountId == "a")), "mixed account status names both sides");
            Equal("全部完成 2/2", CheckinResultPresentation.AccountStatus(new[] { Row("c", true), Row("c", true, already: true) }), "complete account");
            Equal("未完成 2 项", CheckinResultPresentation.AccountStatus(new[] { Row("c", false), Row("c", false) }), "generic failures do not claim verification");
        });

        run("R15 rewards: completed game sign keeps its real reward wording; calendar is name provenance only", () =>
        {
            var alreadySigned = Row("a", true, already: true, rewards: "杏仁豆腐 ×3", calendar: true);
            Equal("今日签到奖励 · 杏仁豆腐 ×3", CheckinResultPresentation.RewardBadge(alreadySigned), "is_sign=true with real credited reward is not called preview");
            var oldHistory = Row("a", true, already: true, rewards: "杏仁豆腐 ×3");
            Equal("今日签到奖励 · 杏仁豆腐 ×3", CheckinResultPresentation.RewardBadge(oldHistory), "already-signed history also keeps real reward wording");
            var actual = Row("a", true, rewards: "摩拉 ×1000");
            Equal("今日签到奖励 · 摩拉 ×1000", CheckinResultPresentation.RewardBadge(actual), "same game reward wording for a fresh success");
            var fallback = Row("a", true, rewards: "摩拉 ×1000", calendar: true);
            Equal("今日签到奖励 · 摩拉 ×1000", CheckinResultPresentation.RewardBadge(fallback), "confirmed success with calendar-supplied name is still the day's reward");
            var directCommunity = new CheckinOutcome { Community = Community.MiHoYo, Step = "社区签到", Success = true, Rewards = "米游币 ×5" };
            Equal("本次奖励 · 米游币 ×5", CheckinResultPresentation.RewardBadge(directCommunity), "non-game reward remains labeled as this run");
            Equal(string.Empty, CheckinResultPresentation.RewardBadge(Row("a", true)), "no reward means no empty badge");
            Check(!CheckinResultPresentation.RewardBadge(alreadySigned).Contains("预览"), "completed reward never says preview");
        });

        run("R15 cross-channel: community check-in may be unfinished while game sign succeeded and reward is retained", () =>
        {
            var bbsPending = new CheckinOutcome
            {
                AccountId = "a", AccountName = "a", Community = Community.MiHoYo, Step = "社区签到", Game = "原神",
                Success = false, RequiresVerification = true, Message = "未完成 · 需要安全验证"
            };
            var gameDone = Row("a", true, already: true, rewards: "杏仁豆腐 ×3", calendar: true);
            var rows = new[] { bbsPending, gameDone };
            var totals = CheckinResultPresentation.Count(rows);
            Equal(1, totals.Completed, "successful game sign remains completed");
            Equal(1, totals.Unfinished, "failed community check-in remains unfinished");
            Equal(1, totals.VerificationRequired, "community risk stays verification-pending");
            Equal("已完成 1 · 未完成 1（1 项待验证）", CheckinResultPresentation.AccountStatus(rows), "same account names both sides");
            Equal(string.Empty, CheckinResultPresentation.RewardBadge(bbsPending), "failed community check-in shows no reward");
            Equal("今日签到奖励 · 杏仁豆腐 ×3", CheckinResultPresentation.RewardBadge(gameDone), "successful game reward is shown as real daily reward");
            var head = CheckinResultPresentation.Headline(rows, new DateTime(2026, 12, 26, 15, 8, 0), "全部社区", false);
            Equal("15:08 · 全部社区 · 已完成 1 项 · 未完成 1 项（其中 1 项待安全验证）", head, "headline separates channels");
        });

        run("R14 persistence: new outcome evidence survives JSON round trip and settings default is off", () =>
        {
            var source = new CheckinOutcome { Success = false, RequiresVerification = true, Message = "需要验证", Rewards = "日程奖励", RewardIsCalendar = true };
            var json = JsonSerializer.Serialize(source);
            Contains(json, "RequiresVerification", "verification persisted for history export");
            Contains(json, "RewardIsCalendar", "reward provenance persisted");
            var back = JsonSerializer.Deserialize<CheckinOutcome>(json)!;
            Check(back.RequiresVerification && back.RewardIsCalendar && !back.Success && back.Rewards == "日程奖励", "evidence equality after round trip");
            var old = JsonSerializer.Deserialize<CheckinOutcome>("{\"Success\":true,\"Message\":\"旧记录\"}")!;
            Check(!old.RequiresVerification && !old.RewardIsCalendar, "legacy records default new flags false");
            var settings = new AppSettings();
            Check(!settings.AutoCheckinOnStartup, "new profile auto check-in default off");
            Check(!settings.AutoStartDefaultsMigrated, "preferences migration marker starts false");
        });

        run("R14 wiring: risk circuit breaker, write spacing and calendar-only provenance exist in MiHoYo adapter", () =>
        {
            var root = SourceRoot();
            var adapter = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Core", "Adapters", "MiHoYoAdapter.cs"));
            Contains(adapter, "private const int SignWriteSpacingMs = 2200", "preventive pacing constant");
            Contains(adapter, "if (verificationBlocked)", "later writes stop after challenge");
            Contains(adapter, "await SignWriteSpacingAsync(cancellationToken)", "jittered spacing between consecutive writes");
            Contains(adapter, "SignWriteSpacingMs + Random.Shared.Next(SignWriteJitterMaxMs + 1)", "every check-in request waits at least 2.2s with bounded random jitter");
            Contains(adapter, "var challengeMarker = ReadOptionalBool(signData?[\"success\"]);", "game sign marker read tri-state");
            Contains(adapter, "if (challengeMarker == true)", "explicit truthy marker is verification, not success");
            Contains(adapter, "else if (challengeMarker == false)", "only explicit false marker can succeed");
            Contains(adapter, "服务端响应缺少可识别的 success 标记", "missing/unknown marker stays unfinished");
            Contains(adapter, "needsVerification: true", "risk branches carry explicit pending flag");
            Contains(adapter, "rewardIsCalendar: reward.Length > 0", "game reward from calendar marked preview");
            Contains(adapter, "if (!isSign && ReadBool(infoData?[\"first_bind\"]))", "first bind remains unfinished");
            Check(adapter.Contains("if (challengeMarker == true)\n                {\n                    verificationBlocked = true;", StringComparison.Ordinal), "success-marker risk trips breaker before next game");
            var model = adapter.IndexOf("if (challengeMarker == true)", StringComparison.Ordinal);
            var successOutcome = adapter.IndexOf("游戏签到成功", model, StringComparison.Ordinal);
            Check(successOutcome > model, "success outcome exists only in else branch");
            Check(!adapter.Contains("奖励明细 · " + "杏仁豆腐", StringComparison.Ordinal), "no hardcoded reward claim");
            var android = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "MainActivity.Checkin.cs"));
            Contains(android, "未完成 · 待安全验证", "distinct pending-verification label");
            Contains(android, "已完成 · 本次成功", "explicit completed label");
            Contains(android, "CheckinResultPresentation.RewardBadge(outcome)", "reward badge uses tested provenance");
            Contains(android, "CheckinResultPresentation.AccountStatus(groupRows)", "account header uses tested counts");
            var pages = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "MainActivity.Pages.cs"));
            Contains(pages, "奖励信息,进度", "CSV header no longer says all rewards are current earnings");
            Contains(pages, "o.Success && !string.IsNullOrWhiteSpace(o.Rewards)", "CSV keeps rewards for completed items only");
            Check(!pages.Contains("非本次领取凭证", StringComparison.Ordinal), "CSV no longer dismisses real completed game rewards as previews");
        });

        run("R14 root cause: numeric success=1 is truthy; only explicit zero/false may be treated as success", () =>
        {
            var method = typeof(CheckinHub.Core.Adapters.MiHoYoAdapter).GetMethod("ReadOptionalBool", BindingFlags.NonPublic | BindingFlags.Static)!;
            bool? Read(JsonNode? node) => (bool?)method.Invoke(null, new object?[] { node });
            Equal(true, Read(JsonValue.Create(1)), "numeric 1 is the risk/challenge marker (observed API shape)");
            Equal(true, Read(JsonValue.Create(true)), "bool true is truthy");
            Equal(true, Read(JsonValue.Create("1")), "string 1 is truthy");
            Equal(true, Read(JsonValue.Create("true")), "string true is truthy");
            Equal(false, Read(JsonValue.Create(0)), "numeric 0 is explicit success");
            Equal(false, Read(JsonValue.Create(false)), "bool false is explicit success");
            Equal(false, Read(JsonValue.Create("0")), "string 0 is explicit success");
            Equal(false, Read(JsonValue.Create("False")), "string false is explicit success");
            Equal(null, Read(null), "missing marker is unknown, never coerced to success");
            Equal(null, Read(JsonValue.Create("unexpected")), "unrecognized marker is unknown");
        });

        run("R14 wiring: check-in auto-start stays opt-in; update checks migrate to default on so cold launch can prompt", () =>
        {
            var root = SourceRoot();
            var main = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "MainActivity.cs"));
            Check(!main.Contains("GetBoolean(\"auto_update\", false)", StringComparison.Ordinal), "update check no longer stays opt-in after login-prompt regression");
            Contains(main, "GetBoolean(\"auto_update\", true)", "update check default on after schema migration");
            Contains(main, "if (prefSchema < PrefSchemaCurrent)", "old preference migrated once more");
            Contains(main, "_autoUpdateEnabled = true;", "migration restores launch update checks");
            Contains(main, "PutBoolean(\"auto_update\", true)", "migration persists on for legacy false written by old default");
            Contains(main, "PutInt(\"pref_schema\", PrefSchemaCurrent)", "migration schema persisted");
            var shell = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "MainActivity.Shell.cs"));
            Contains(shell, "if (!_profile.Settings.AutoStartDefaultsMigrated)", "profile migration is one-time");
            Contains(shell, "_profile.Settings.AutoCheckinOnStartup = false;\n            _profile.Settings.AutoStartDefaultsMigrated = true;", "old auto check-in turned off and marker saved");
            var pages = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "MainActivity.Pages.cs"));
            Contains(pages, "AddSettingRow(signGroup, \"启动时自动签到\", \"每次打开应用时自动签到已选角色。\", autoSwitch);", "auto check-in row explains what the switch does");
            Contains(pages, "AddSettingRow(updateGroup, \"自动检查更新\", \"每次打开应用时检查新版本并直接提示；关闭后不再自动检查。\", updateSwitch);", "update row explains that opening the app checks and prompts directly");
        });

        run("R14 dispatch regression: expanded children are populated before first click; note verification is visible beside calendar fallback", () =>
        {
            var root = SourceRoot();
            var info = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "MainActivity.Info.cs"));
            var details = info.IndexOf("var details = new LinearLayout(this) { Orientation = Orientation.Vertical };", info.IndexOf("private View BuildCollapsibleProgressGroup", StringComparison.Ordinal), StringComparison.Ordinal);
            var click = info.IndexOf("head.Click += (_, _) =>", details, StringComparison.Ordinal);
            var populate = info.IndexOf("foreach (var item in group.Items)\n            details.AddView(BuildProgressRow(item, isEvent));", details, StringComparison.Ordinal);
            Check(details > 0 && populate > details && populate < click, "all child rows created before the disclosure click handler");
            Check(!info.Contains("if (expanded)\n        {\n            foreach (var item in group.Items)", StringComparison.Ordinal), "old lazy-create-only-if-initially-open bug removed");
            Contains(info, "details.Visibility = expanded ? ViewStates.Visible : ViewStates.Gone", "default collapsed remains");
            var section = info.IndexOf("private View BuildActivitySection", StringComparison.Ordinal);
            var warning = info.IndexOf("section.AddView(BuildInfoPartialNotice(snapshot.Error));", section, StringComparison.Ordinal);
            var activities = info.IndexOf("ProgressOrdering.OrderActivities", section, StringComparison.Ordinal);
            Check(warning > section && activities > warning, "partial note error is rendered in the activity section even when calendar data exists");
            Contains(info, "部分实时数据未读到：", "warning names the failed realtime note");
            Contains(info, "以下仅显示已读取内容。", "warning makes clear only successfully read data is shown");
        });

        run("R14 icons: every numeric identity icon in Android source is enlarged; none of the 16-20dp game icons remain", () =>
        {
            var root = SourceRoot();
            var files = Directory.GetFiles(Path.Combine(root, "src", "CheckinHub.Android"), "*.cs", SearchOption.AllDirectories);
            var sizes = new List<(string File, int Size)>();
            foreach (var file in files)
            {
                foreach (Match m in Regex.Matches(File.ReadAllText(file), @"new GameIconView\([^\r\n]*?,\s*(\d+)\)"))
                    sizes.Add((Path.GetFileName(file), int.Parse(m.Groups[1].Value)));
            }
            Check(sizes.Count >= 9, "numeric game-icon call sites found: " + sizes.Count);
            Check(sizes.All(s => s.Size >= 24), "no tiny numeric game icon remains: " + string.Join(",", sizes.Select(s => s.File + ":" + s.Size)));
            Check(sizes.Count(s => s.Size >= 36) >= 8, "all identity contexts enlarged to 36-56dp: " + string.Join(",", sizes.Select(s => s.File + ":" + s.Size)));
            var accounts = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "MainActivity.Accounts.cs"));
            Contains(accounts, "threeLine ? 52f : 44f", "role detail icons enlarged to 52/44dp");
            Contains(accounts, "new GameIconView(this, iconKey, 44)", "game chooser enlarged to 44dp");
            var banners = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "MainActivity.Banners.cs"));
            Contains(banners, "GameCatalog.IconKeyFor(first.Game, first.GameKey), 48)", "banner game header enlarged to 48dp");
            var records = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "MainActivity.GameRecords.cs"));
            Contains(records, "GameCatalog.IconKeyFor(snapshot.Game, snapshot.GameKey), BattleIconSizeDp, flushToBounds: true)", "battle record header stays at shared 48dp constant and paints flush to its visible edge");
            Contains(records, "private const int BattleIconSizeDp = 48;", "battle record header icon stays 48dp");
            var checkin = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "MainActivity.Checkin.cs"));
            Contains(checkin, "new GameIconView(this, GameCatalog.IconKeyFor(outcome.Game, string.Empty), 52)", "result rows enlarged to 52dp");
            Check(!checkin.Contains("GameIconView(this, GameCatalog.IconKeyFor(outcome.Game, string.Empty), 16)", StringComparison.Ordinal), "old small result icon removed");
            var info = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "MainActivity.Info.cs"));
            Contains(info, "GameCatalog.IconKeyFor(snapshot.Game, snapshot.GameKey), 56)", "resource game icon enlarged to 56dp");
            Contains(info, "GameCatalog.IconKeyFor(snapshot.Game, snapshot.GameKey), 52)", "activity game header enlarged to 52dp");
            Contains(info, "GameCatalog.IconKeyFor(snapshot.Game, snapshot.GameKey), 48)", "failure card icon enlarged to 48dp");
            var scope = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "MainActivity.DisplayScope.cs"));
            Check(!scope.Contains("GameIconView(this, GameCatalog.IconKeyFor(groupRoles[0].Game, groupRoles[0].GameKey), 20)", StringComparison.Ordinal), "old small game-display filter icon removed");
            Contains(scope, "groupRoles[0].GameKey), 44)", "display filter game icon enlarged to 44dp");
        });
    }

    private static string SourceRoot()
    {
        var root = AppContext.BaseDirectory;
        while (root.Length > 0 && !Directory.Exists(Path.Combine(root, "src", "CheckinHub.Core")))
        {
            var parent = Directory.GetParent(root);
            root = parent?.FullName ?? string.Empty;
        }
        if (root.Length == 0) throw new InvalidOperationException("source root not locatable");
        return root;
    }
}
