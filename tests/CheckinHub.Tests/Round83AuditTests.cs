using CheckinHub.Core.Services;

namespace CheckinHub.Tests;

/// <summary>v3.15.01 审计回归：等宽统计、唯一折叠入口、完整立绘门槛、去标签资产与米游社风控策略。</summary>
internal static class Round83AuditTests
{
    private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
    private static void Contains(string text, string token, string what) => Check(text.Contains(token, StringComparison.Ordinal), what + " (missing: " + token + ")");
    private static void HasNot(string text, string token, string what) => Check(!text.Contains(token, StringComparison.Ordinal), what + " (unexpected: " + token + ")");
    private static string Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null) { if (Directory.Exists(Path.Combine(d.FullName, "src", "CheckinHub.Core"))) return d.FullName; d = d.Parent; }
        throw new InvalidOperationException("找不到仓库根目录");
    }
    private static string Src(params string[] parts) => File.ReadAllText(Path.Combine(new[] { Root(), "src" }.Concat(parts).ToArray()));

    public static void Run(Action<string, Action> run)
    {
        run("R83 statistics: every pool metric occupies an equal-weight cell and an odd last item keeps its half-width place", () =>
        {
            var g = Src("CheckinHub.Android", "MainActivity.Gacha.cs");
            var a = g.IndexOf("private View BuildGachaStatGrid(", StringComparison.Ordinal);
            var b = g.IndexOf("private View BuildGachaPoolCard(", a, StringComparison.Ordinal);
            Check(a > 0 && b > a, "equal-width grid helper scope");
            var helper = g[a..b];
            Contains(helper, "private View BuildGachaStatGrid(IReadOnlyList<(string Label, string Value, Color Tone)> items, int columns = 4)", "pool metric grid defaults to four equal columns");
            Contains(helper, "var lp = new LinearLayout.LayoutParams(0, UiKit.Dp(52), 1f);", "every metric cell has equal weight and equal height");
            Contains(helper, "if (col < columns - 1) lp.RightMargin = UiKit.Dp(6);", "only inter-column gaps consume width");
            Contains(helper, "row.AddView(new View(this), lp);", "unused trailing cells keep their equal-width slots");
            Contains(helper, "var label = UiKit.Text(this, item.Label, 9.4f, Palette.Text3);", "first line is the metric label");
            Contains(helper, "var value = UiKit.Text(this, item.Value, 13.2f, item.Tone, bold: true, mono: false);", "second line is the bold metric value");
            var ps = g.IndexOf("var stats = new List<(string Label, string Value, Color Tone)>();", StringComparison.Ordinal);
            var pe = g.IndexOf("if (sklandRanking && gameKey == \"endfield\" && pool.FreeCount > 0)", ps, StringComparison.Ordinal);
            Check(ps > 0 && pe > ps, "pool metric definitions scope");
            var block = g[ps..pe];
            foreach (var metric in new[] { "数量", "平均出金", "出货率", "不歪率", "UP 命中", "歪（非UP）", "未判定" }) Contains(block, metric, "two-line metric family includes " + metric);
            Contains(block, "statsWrap.AddView(BuildGachaStatGrid(stats)", "pool cards use the shared equal-width two-line grid");
            HasNot(block, "new FlowLayout(this)", "no wrapping FlowLayout remains in pool statistics");
        });

        run("R83 folding: records and HSR type panels each expose only one bottom toggle, both directions", () =>
        {
            var g = Src("CheckinHub.Android", "MainActivity.Gacha.cs");
            var s = g.IndexOf("private void AppendGachaAllRecords(", StringComparison.Ordinal);
            var e = g.IndexOf("private static string GachaDetailTime(", s, StringComparison.Ordinal);
            Check(s > 0 && e > s, "append records scope");
            var block = g[s..e];
            Check(block.Split("收起抽卡记录 ▲").Length - 1 == 1, "records have exactly one collapse affordance");
            Contains(block, "var toggle = UiKit.Text(this, expanded ? \"收起抽卡记录 ▲\" : $\"展开抽卡记录 · {ordered.Count} 条 ▼\"", "record toggle shows expand or collapse in the same bottom control");
            Contains(block, "if (expanded) { Collapse(); return; }", "toggle collapses first, otherwise expands and persists");
            var h = Src("CheckinHub.Android", "MainActivity.GachaHsrStats.cs");
            var hs = h.IndexOf("private View BuildHsrTypePanel(", StringComparison.Ordinal);
            Check(hs > 0, "HSR type panel scope");
            var type = h[hs..];
            Check(type.Split("收起完整记录 ▲").Length - 1 == 1, "HSR type panel has exactly one collapse affordance");
            HasNot(type, "head.Clickable = true", "type header no longer toggles independently");
            HasNot(type, "head.AddView(arrow", "type header no longer owns a second arrow toggle");
            Contains(type, "AddFoldToggle(false);", "collapsed branch renders the single bottom expand button");
            Contains(type, "AddFoldToggle(true);", "expanded branch renders the single bottom collapse button");
        });

        run("R83 illustrations: weapons and low ranks never open an enlarged catalog image; only classified full art decodes", () =>
        {
            var v = Src("CheckinHub.Android", "MainActivity.GachaArtwork.cs");
            Contains(v, "private static bool HasGachaFullIllustration(string gameKey, string? itemName, string? resourceId)", "shared full-illustration gate exists");
            Contains(v, "GachaPortraitCatalog.Has(assetId) && GachaPortraitCatalog.IsFullIllustration(assetId)", "classification requires both packaged and verified full art");
            Contains(v, "if (!GachaDisplayRules.CanOpenLargeArtwork(gameKey, rank) || !HasGachaFullIllustration(gameKey, itemName, resourceId)) return;", "rank and artwork gates both enforced");
            Contains(v, "if (!GachaPortraitCatalog.Has(assetId) || !GachaPortraitCatalog.IsFullIllustration(assetId)) return null;", "decode never falls back to square thumbnails or weapons");
            Contains(v, "var maxHeight = Math.Min(UiKit.Dp(680), (int)(screenH * 0.70f));", "viewer uses a taller stage");
            Contains(v, "image.SetScaleType(ImageView.ScaleType.FitCenter);", "whole illustration remains uncropped");
            HasNot(v, "DecodePackagedBitmap(normalPath)", "ordinary thumbnail fallback deleted");
        });

        run("R83 artwork cleanup: five newly detected HSR labels are replaced by real non-trivial RGBA WebP files", () =>
        {
            var dir = Path.Combine(Root(), "src", "CheckinHub.Android", "Assets", "gacha-items");
            foreach (var id in new[] { "hsr_c_003", "hsr_c_004", "hsr_c_005", "hsr_c_006", "hsr_w_003" })
            {
                var bytes = File.ReadAllBytes(Path.Combine(dir, id + ".webp"));
                Check(bytes.Length > 5000 && bytes[0] == (byte)'R' && bytes[1] == (byte)'I' && bytes[8] == (byte)'W' && bytes[9] == (byte)'E', "clean WebP exists: " + id);
            }
            var fill = File.ReadAllText(Path.Combine(Root(), "build", "r83_fill_bg.py"));
            Contains(fill, "rect=['hsr_c_001','hsr_c_002','hsr_c_003','hsr_c_004','hsr_c_005','hsr_c_006']", "yellow reprint and purple satellite rectangles included");
            Contains(fill, "ribbons=['hsr_w_001','hsr_w_002','hsr_w_003']", "diagonal reprint ribbon included");
            Contains(fill, "x0=max(0,157+y); x1=min(w-1,239+y)", "ribbon reconstruction removes antialiased colored borders");
        });

        run("R83 risk policy: UIGF/open-source risk codes trip the breaker; already-signed -5003 stays success", () =>
        {
            foreach (var raw in new[] { "retcode 1034", "retcode 10035", "retcode 10041", "retcode 5003", "retcode -110", "retcode 1028", "retcode 10101", "retcode 429", "retcode 403", "http 429", "invalid request", "retcode -10001", "retcode -3101", "retcode -3202", "retcode -3235", "retcode -3503" })
                Check(RefreshHealthLedger.ClassifyMessage(raw) == RefreshFailureKind.PlatformVerificationOrRateLimit, "risk code must stop automation: " + raw);
            Check(RefreshHealthLedger.ClassifyMessage("retcode -5003") != RefreshFailureKind.PlatformVerificationOrRateLimit, "negative -5003 is already signed, not captcha");
            Check(RefreshHealthLedger.ClassifyMessage("retcode 0 今日任务完成") == RefreshFailureKind.Other, "ordinary success text is not misclassified as risk");
            Check(RefreshHealthLedger.ClassifyMessage("网络连接超时") == RefreshFailureKind.Network, "network failure stays separate from risk");
        });

        run("R83 MiHoYo response handling: challenge, rate limit and rejected headers stop further boards", () =>
        {
            var m = Src("CheckinHub.Core", "Adapters", "MiHoYoAdapter.cs");
            Contains(m, "if (verificationBlocked || authBlocked)", "halted accounts send no following game request");
            var a = m.IndexOf("private async Task<(bool ok, bool already, string message, string rewards, bool needsVerification)> BbsSignAsync(", StringComparison.Ordinal);
            var b = m.IndexOf("private static string BuildBbsCookie(", a, StringComparison.Ordinal);
            Check(a > 0 && b > a, "BbsSign scope");
            var sign = m[a..b];
            Contains(sign, "var riskKind = RefreshHealthLedger.ClassifyMessage($\"{msg} retcode {code} http {(int)response.StatusCode}\");", "HTTP status and business message both classified");
            Contains(sign, "if (code is 1034 or 10035 || riskKind == RefreshFailureKind.PlatformVerificationOrRateLimit)", "all risk codes stop the remaining boards");
            Contains(sign, "var profileRejected = code == -10001;", "header/version rejection reported distinctly");
            Contains(sign, "已停止后续自动请求", "stopped state visible to user");
            HasNot(sign, "while (", "write is never retried in a loop");
            Check(sign.Split("needsVerification", StringSplitOptions.None).Length >= 2 && sign.Contains("string.Empty, true);", StringComparison.Ordinal), "risk branch returns flag that trips verificationBlocked");
        });
    }
}
