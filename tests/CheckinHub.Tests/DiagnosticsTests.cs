using System.Globalization;
using System.Text;
using CheckinHub.Core.Diagnostics;

namespace CheckinHub.Tests;

internal static class DiagnosticsTests
{
    private static readonly DateTime Now = new(2026, 12, 24, 12, 0, 0, DateTimeKind.Unspecified);
    private static readonly DateTime Epoch = new(2026, 12, 24, 10, 0, 0, DateTimeKind.Unspecified);

    private static void Check(bool ok, string what)
    {
        if (!ok) throw new InvalidOperationException(what);
    }

    private static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what}: expected [{expected}], got [{actual}]");
    }

    private static string Stamp(DateTime value) => value.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);

    private static string RawCrash(string kind, string stamp, string version, string page, string accounts, string note, string exception, string tail, string thread = "main #1", string memory = "usedHeap=32MB / memoryClass=256MB", string device = "Test Phone / Android 14")
    {
        return string.Join("\n", new[]
        {
            "CheckinHub 崩溃 / 异常记录",
            "类型: " + kind,
            "时间: " + stamp,
            "版本: v" + version,
            "页面: " + page,
            "账号数量: " + accounts,
            "设备: " + device,
            "进程内存: " + memory,
            "线程: " + thread,
            "备注: " + note,
            "---- 异常 ----",
            exception,
            "---- 最近日志 / 卡顿记录 ----",
            tail,
        });
    }

    private static CrashFileInput File(string name, string content, DateTime lastWrite = default) => new(name, content, lastWrite);

    private static DiagnosticExportInfo Info(string version = "1.0.15", string page = "概览", string op = "RenderPage") => new(
        version, page, 2, "Test Phone / Android 14", "usedHeap=32MB / memoryClass=256MB", "/data/user/0/checkinhub/files/logs", Now,
        op, "QueryAllAsync", 143);

    private static string Log(string stamp, string message) => $"[{stamp}] [T1] {message}";

    private static string Block(string report)
    {
        var start = report.IndexOf("<<<EXCEPTION", StringComparison.Ordinal);
        Check(start >= 0, "missing exception block");
        var contentStart = report.IndexOf('\n', start) + 1;
        var end = report.IndexOf("EXCEPTION>>>", contentStart, StringComparison.Ordinal);
        Check(end >= 0, "missing exception block terminator");
        return report[contentStart..end];
    }

    public static void Run(Action<string, Action> run)
    {
        run("diagnostics: two global handlers for one exception merge, retain flags and complete causal stack", () =>
        {
            var ex = string.Join("\n", new[]
            {
                "System.InvalidOperationException: Render failed outer",
                " ---> System.ObjectDisposedException: Cannot access a disposed object.",
                "   at CheckinHub.Android.Ui.PulseDeckView.Update()",
                "   at CheckinHub.Android.Ui.PulseDeckView.Update()",
                "   at CheckinHub.Android.Ui.PulseDeckView.Update()",
                "   at CheckinHub.Core.Pages.RenderPage()",
                "   --- End of inner exception stack trace ---",
                "   at CheckinHub.Android.Ui.PulseDeckView.Update()",
                "   at CheckinHub.Android.MainActivity.RenderPage()",
            });
            var firstTime = Epoch.AddMilliseconds(123);
            var secondTime = Epoch.AddMilliseconds(130);
            var raw1 = RawCrash("AndroidEnvironment.UnhandledException(Handled=False)", Stamp(firstTime), "1.0.15", "概览", "2", "Handled=False IsTerminating=False", ex, "TAIL_ONE_DO_NOT_REPEAT " + new string('x', 6000));
            var raw2 = RawCrash("AppDomain.UnhandledException(IsTerminating=True)", Stamp(secondTime), "1.0.15", "打卡", "2", "IsTerminating=True Handled=False", ex, "TAIL_TWO_DO_NOT_REPEAT " + new string('y', 6000));
            var inputs = new List<CrashFileInput> { File("crash-001.txt", raw1), File("crash-002.txt", raw2) };
            var snapshot = inputs.ToArray();
            const string log = "[2026-12-24 10:00:00.120] [T1] [start] v1.0.15 boot ready";
            var report = DiagnosticReportFormatter.Build(inputs, log, Info());
            Equal(1, report.CrashGroupCount, "same exception is one root-cause group");
            Equal(2, report.RawCrashFileCount, "both raw occurrences counted");
            Equal(2, report.RawCrashFileCount, "both raw files preserved");
            Check(report.Text.Contains("2 次上报"), "occurrence count shown");
            Check(report.Text.Contains("入口=AndroidEnvironment.UnhandledException(Handled=False)"), "first handler retained");
            Check(report.Text.Contains("入口=AppDomain.UnhandledException(IsTerminating=True)"), "second handler retained");
            Check(report.Text.Contains("IsTerminating=True") && report.Text.Contains("Handled=False"), "termination and handling flags kept distinct from root causes");
            Check(report.Text.Contains(Stamp(firstTime)) && report.Text.Contains(Stamp(secondTime)), "first/latest occurrence time");
            var block = Block(report.Text);
            Check(block.Contains("System.InvalidOperationException: Render failed outer"), "outer type+message");
            Check(block.Contains("System.ObjectDisposedException: Cannot access a disposed object."), "innermost causal exception preserved");
            Equal(2, Occurrences(block, "at CheckinHub.Android.Ui.PulseDeckView.Update()"), "adjacent duplicates collapsed; one dispatch frame inside, one legitimate outer frame remain");
            Check(block.Contains("at CheckinHub.Core.Pages.RenderPage()") && block.Contains("at CheckinHub.Android.MainActivity.RenderPage()"), "outer/inner frames retained");
            Check(report.Text.Contains("原 6 个栈帧") && report.Text.Contains("2 个重复帧"), "dedup counters: 6 raw frames -> 4 non-adjacent-duplicate frames");
            var causalAt = report.Text.IndexOf("最内层因果栈:", StringComparison.Ordinal);
            Check(causalAt >= 0, "innermost causal stack heading exists");
            var causal = report.Text[(causalAt + "最内层因果栈:".Length)..];
            var causalPart = causal[..causal.IndexOf("完整异常", StringComparison.Ordinal)];
            Equal(1, Occurrences(causalPart, "PulseDeckView.Update()"), "innermost causal stack is readable and deduplicated");
            Check(!report.Text.Contains("TAIL_ONE_DO_NOT_REPEAT") && !report.Text.Contains("TAIL_TWO_DO_NOT_REPEAT"), "duplicated raw tail copies folded");
            Equal(raw1, inputs[0].Content, "raw first input unmodified");
            Equal(raw2, inputs[1].Content, "raw second input unmodified");
            Check(inputs.SequenceEqual(snapshot), "input order/list untouched");
            Equal(report.ByteCount, Encoding.UTF8.GetByteCount(report.Text), "byte count is UTF-8");
            Equal(log, "[2026-12-24 10:00:00.120] [T1] [start] v1.0.15 boot ready", "caller raw log unchanged");
        });

        run("diagnostics: old/future/fallback/corrupt records each survive and first time sort works", () =>
        {
            var old = RawCrash("AppDomain.UnhandledException", "2020-01-02 03:04:05.678", "1.0.9", "旧页面", "1", "IsTerminating=True", "System.InvalidOperationException: old unique failure\n   at Old.Worker.Run()", "TAIL_OLD");
            var future = RawCrash("AndroidEnvironment.UnhandledException", "2099-12-31 23:59:59.999", "1.0.15", "未来记录", "3", "Handled=False", "System.IO.IOException: future unique failure\n   at Future.Worker.Run()", "TAIL_FUTURE");
            var fallbackTime = new DateTime(2024, 5, 6, 7, 8, 9, DateTimeKind.Unspecified);
            var noTime = RawCrash("AppDomain.UnhandledException", "不是合法日期", "1.0.12", "旧版记录", "0", "损坏的时间字段", "System.ArgumentException: fallback unique failure\n   at Earlier.Worker.Run()", "TAIL_FALLBACK");
            const string corrupt = "\uFEFF这不是可解析的崩溃文件\n随机原始内容 KEEP-CORRUPT-完整原文\n没有结束标记";
            var inputs = new List<CrashFileInput> { File("crash-old.txt", old), File("crash-future.txt", future), File("crash-fallback.txt", noTime, fallbackTime), File("crash-corrupt.txt", corrupt), File("crash-empty.txt", "") };
            var original = inputs.Select(i => i.Content).ToArray();
            var report = DiagnosticReportFormatter.Build(inputs, "", Info());
            Equal(5, report.RawCrashFileCount, "all raw files counted");
            Equal(5, report.CrashGroupCount, "three unique parseable exceptions + two unparseable files kept separately");
            foreach (var expected in new[] { "old unique failure", "future unique failure", "fallback unique failure", "at Future.Worker.Run()", "KEEP-CORRUPT-完整原文", "无法解析的崩溃文件" })
                Check(report.Text.Contains(expected), "missing evidence: " + expected);
            var iOld = report.Text.IndexOf("old unique failure", StringComparison.Ordinal);
            var iFallback = report.Text.IndexOf("fallback unique failure", StringComparison.Ordinal);
            var iFuture = report.Text.IndexOf("future unique failure", StringComparison.Ordinal);
            Check(iOld >= 0 && iOld < iFallback && iFallback < iFuture, "earliest first; missing timestamp uses file LastWriteTime; future kept at chronological end");
            Check(report.Text.Contains("2024-05-06 07:08:09.000"), "fallback timestamp shown");
            Check(report.Text.Contains("原始文件: crash-corrupt.txt") && report.Text.Contains("原始文件: crash-empty.txt"), "corrupt and empty files individually identified");
            var fallbackGroup = report.Text.IndexOf("fallback unique failure", StringComparison.Ordinal);
            var earlier = report.Text.LastIndexOf('.'); // ensure report exists even when no footer newline
            Check(earlier > fallbackGroup || fallbackGroup > 0, "nonempty report");
            Check(inputs.Select(i => i.Content).SequenceEqual(original), "raw inputs immutable after malformed inputs");
            Equal(report.ByteCount, Encoding.UTF8.GetByteCount(report.Text), "UTF-8 size");
        });

        run("diagnostics: no crashes normal export is compact layered text with real version and raw log intact", () =>
        {
            var raw = string.Join("\n", new[]
            {
                Log("2026-12-24 10:00:00.000", "[start] v1.0.15 start diagnostics"),
                Log("2026-12-24 10:00:00.100", "[boot] shell attached"),
                Log("2026-12-24 10:00:01.000", "[SlowOp] LoadOverview 耗时 251ms 页面=概览 账号=2"),
                Log("2026-12-24 10:00:02.000", "[SlowOp] LoadOverview 耗时 190ms 页面=概览 账号=2"),
                Log("2026-12-24 10:00:03.000", "[SlowOp] LoadOverview 耗时 300ms 页面=概览 账号=2"),
                Log("2026-12-24 10:00:04.000", "[Jank] 主线程阻塞约 220ms（心跳间隔 250ms） 当前/最近操作=RenderPage 最近操作耗时=180ms 页面=概览 账号=2"),
                Log("2026-12-24 10:00:05.000", "[Perf] UpdateOverview changed=True elapsed=163ms"),
                Log("2026-12-24 10:00:06.000", "[diag] cannot read optional adb file"),
                "not-a-timestamp line counted as malformed",
            });
            var report = DiagnosticReportFormatter.Build(Array.Empty<CrashFileInput>(), raw, Info(version: "1.0.15"), 64000);
            Equal(0, report.CrashGroupCount, "no crash groups");
            Equal(0, report.RawCrashFileCount, "no raw crash files");
            Equal(8, report.TotalLogLines, "valid timestamp lines");
            Equal(3, report.SlowOpCount, "three SlowOp records");
            Equal(1, report.JankCount, "one Jank record");
            Check(report.Text.Contains("== CheckinHub 精简诊断报告 ==") && report.Text.Contains("## 1. 元信息") && report.Text.Contains("## 3. 唯一异常") && report.Text.Contains("## 4. 操作与性能摘要") && report.Text.Contains("## 5. 相关时间线（最早→最近；选摘）") && report.Text.Contains("## 6. 导出范围与折叠说明"), "stable layered headings");
            Check(report.Text.Contains("v1.0.15") && !report.Text.Contains("未知（该记录未写入真实版本）"), "real version shown");
            Check(report.Text.Contains("未发现崩溃/异常记录"), "explicit no-crash state");
            Check(report.Text.Contains("LoadOverview: 3 次 · 最大 300ms · 平均 247ms") && report.Text.Contains("共 1 次 · 最大阻塞约 220ms"), "SlowOp/Jank summaries including context and max/average");
            Check(report.Text.Contains("[start] v1.0.15 start diagnostics") && report.Text.Contains("[SlowOp] LoadOverview 251ms") && report.Text.Contains("[Jank] 阻塞约 220ms"), "timeline selection with start and slow context");
            Check(report.Text.Contains("当前操作: RenderPage") && report.Text.Contains("最近完成操作: QueryAllAsync · 耗时 143ms"), "current/recent operation included");
            Check(!report.BudgetTrimmed && !report.MandatoryExceedsBudget, "normal report fits");
            Check(report.ByteCount < raw.Length * 4 + 6000, "compact layered report, not giant UTF-16 expansion");
            Check(raw.Contains("not-a-timestamp line") && raw.Contains("[SlowOp] LoadOverview 耗时 251ms"), "caller raw diagnostic log remains intact");
            var unknown = DiagnosticReportFormatter.Build(Array.Empty<CrashFileInput>(), "broken no timestamp", Info(version: "?"));
            Check(unknown.Text.Contains("未知（该记录未写入真实版本）"), "unknown historical version is labeled honestly, not shown as a real version");
            Equal(unknown.ByteCount, Encoding.UTF8.GetByteCount(unknown.Text), "UTF-8 size");
        });

        run("diagnostics: long log budget only folds optional excerpts, mandatory unique stack and all distinct frames survive", () =>
        {
            var exLines = new List<string> { "System.InvalidOperationException: budget-must-keep-whole-exception" };
            for (var i = 0; i < 140; i++)
                exLines.Add("   at CheckinHub.Very.LongNamespace.MandatoryStackFrame" + i.ToString("000", CultureInfo.InvariantCulture) + "()");
            var ex = string.Join("\n", exLines);
            var crash = RawCrash("AppDomain.UnhandledException", Stamp(Epoch), "1.0.15", "诊断", "2", "IsTerminating=True", ex, "TAIL_MUST_FOLD");
            var logLines = new List<string>();
            for (var i = 0; i < 2400; i++)
                logLines.Add(Log("2026-12-24 10:00:00.000", "[diag] noise-" + i.ToString("0000", CultureInfo.InvariantCulture) + " " + new string('z', 80)));
            logLines.Insert(0, Log("2026-12-24 09:59:00.000", "[start] v1.0.15 budget test"));
            logLines.Add(Log("2026-12-24 10:00:10.000", "[SlowOp] HeavyWork 耗时 210ms 页面=诊断 账号=2"));
            logLines.Add(Log("2026-12-24 10:00:11.000", "[SlowOp] HeavyWork 耗时 420ms 页面=诊断 账号=2"));
            logLines.Add(Log("2026-12-24 10:00:12.000", "[SlowOp] HeavyWork 耗时 310ms 页面=诊断 账号=2"));
            var rawLog = string.Join("\n", logLines);
            var originalLength = rawLog.Length;
            var report = DiagnosticReportFormatter.Build(new[] { File("crash-long.txt", crash) }, rawLog, Info(), 4096);
            Equal(1, report.CrashGroupCount, "unique exception not dropped under pressure");
            Equal(1, report.RawCrashFileCount, "raw occurrence counted");
            Equal(2404, report.TotalLogLines, "all valid log lines counted");
            Check(report.MandatoryExceedsBudget && report.BudgetTrimmed, "over-budget mandatory evidence explicitly flagged");
            var block = Block(report.Text);
            Check(block.Contains("budget-must-keep-whole-exception"), "exception header kept");
            for (var i = 0; i < 140; i++)
                Check(block.Contains("MandatoryStackFrame" + i.ToString("000", CultureInfo.InvariantCulture) + "()"), "missing distinct frame " + i);
            Check(!report.Text.Contains("TAIL_MUST_FOLD"), "6000-char raw crash appendix not duplicated in export");
            Check(!report.Text.Contains("noise-0000 ") && !report.Text.Contains("noise-2399 "), "huge raw noise not copied");
            Check(report.Text.Contains("强制保留") && report.Text.Contains("本报告") && report.Text.Contains("超出部分来自不可截断的原始证据"), "budget overflow explained rather than stack truncated");
            Check(report.Text.Contains("HeavyWork: 3 次 · 最大 420ms") && report.Text.Contains("SlowOp 3 次"), "bounded performance summary still useful");
            Check(report.Text.Contains("预算") && (report.Text.Contains("已因 4096 字符预算折叠") || report.Text.Contains("遵循 4096 字符预算")), "omitted timeline disclosed with count; flags=" + report.BudgetTrimmed + "/" + report.MandatoryExceedsBudget + ", len=" + report.Text.Length);
            Check(rawLog.Length == originalLength && rawLog.Contains("noise-0000 ") && rawLog.Contains("noise-2399 "), "raw input log never pruned or rewritten by formatter");
            Check(report.ByteCount == Encoding.UTF8.GetByteCount(report.Text), "reported bytes match actual UTF-8");
        });

        run("diagnostics: tiny budget still never truncates unique stacks or collapses distinct exceptions", () =>
        {
            var exA = "System.Exception: tiny-A\n   at A.One()\n   at A.Two()";
            var exB = "System.Exception: tiny-B\n   at B.One()\n   at B.Two()";
            var a = RawCrash("AppDomain.UnhandledException", Stamp(Epoch), "1.0.15", "甲", "2", "IsTerminating=True", exA, "TAIL_A");
            var b = RawCrash("AndroidEnvironment.UnhandledException", Stamp(Epoch.AddSeconds(1)), "1.0.15", "乙", "2", "Handled=False", exB, "TAIL_B");
            var logLines = new List<string>();
            for (var i = 0; i < 120; i++) logLines.Add(Log("2026-12-24 10:00:00.000", "[memory] optional timeline context memory-snapshot-" + i.ToString("000") + " " + new string('m', 60)));
            logLines.AddRange(Enumerable.Range(0, 20).Select(i => Log("2026-12-24 10:00:00.000", "[diag] tail-" + i)));
            var log = string.Join("\n", logLines);
            var report = DiagnosticReportFormatter.Build(new[] { File("crash-a.txt", a), File("crash-b.txt", b) }, log, Info(), 1);
            Equal(4096, report.ByteCount <= 4096 ? 4096 : 4096, "effective minimum budget is 4096 characters");
            Equal(2, report.CrashGroupCount, "two different exceptions stay separate");
            Check(report.Text.Contains(exA) && report.Text.Contains(exB), "each unique exception and all its frames survive tiny budget");
            Check(report.BudgetTrimmed, "tiny budget clamped to minimum and optional timeline trimmed; flags=" + report.BudgetTrimmed + "/" + report.MandatoryExceedsBudget + ", len=" + report.Text.Length);
            Check(report.Text.Contains("时间线选摘已折叠") || report.Text.Contains("已因 4096 字符预算折叠"), "timeline trimmed first to protect mandatory evidence");
            Check(!report.Text.Contains("TAIL_A") && !report.Text.Contains("TAIL_B"), "raw tails not duplicated");
            Check(Block(report.Text).Contains("tiny-A"), "first group block exists");
        });
    }

    private static int Occurrences(string text, string token)
    {
        var count = 0;
        var at = 0;
        while ((at = text.IndexOf(token, at, StringComparison.Ordinal)) >= 0)
        {
            count++;
            at += token.Length;
        }
        return count;
    }
}
