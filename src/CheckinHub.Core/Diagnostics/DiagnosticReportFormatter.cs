using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace CheckinHub.Core.Diagnostics;

/// <summary>一份已读取的原始崩溃文件；FileName 仅作标注，Content 不会被格式化器修改。</summary>
public sealed record CrashFileInput(string FileName, string Content, DateTime LastWriteTime = default);

/// <summary>Android 采集的运行状态。格式化器本身不读文件、不调用系统 API，可离线测试。</summary>
public sealed record DiagnosticExportInfo(
    string Version,
    string Page,
    int AccountCount,
    string Device,
    string Memory,
    string LogDirectory,
    DateTime Now,
    string CurrentOperation = "",
    string LastOperation = "",
    long LastOperationMs = 0);

public sealed record DiagnosticReport(
    string Text,
    int CrashGroupCount,
    int RawCrashFileCount,
    int TotalLogLines,
    int SlowOpCount,
    int JankCount,
    bool BudgetTrimmed,
    bool MandatoryExceedsBudget)
{
    public int ByteCount => Encoding.UTF8.GetByteCount(Text);
}

/// <summary>把原始崩溃文件和日志变成分层、去重的支持摘要；纯函数，不修改任何输入或磁盘证据。</summary>
public static class DiagnosticReportFormatter
{
    private static readonly Regex LogLineRx = new(@"^\[(?<time>\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\.\d{3})\] \[T(?<thread>\d+)\] (?<msg>.*)$", RegexOptions.Compiled);
    private static readonly Regex SlowRx = new(@"^\[SlowOp\]\s+(?<op>.+?)\s+耗时\s+(?<ms>\d+)ms(?:\s+页面=(?<page>.*?)\s+账号=(?<acct>\d+))?\s*$", RegexOptions.Compiled);
    private static readonly Regex JankRx = new(@"^\[Jank\].*?主线程阻塞约\s+(?<ms>\d+)ms.*?当前/最近操作=(?<op>.*?)\s+最近操作耗时=(?<last>\d+)ms\s+页面=(?<page>.*?)\s+账号=(?<acct>\d+)\s*$", RegexOptions.Compiled);
    private static readonly Regex PerfRx = new(@"^\[Perf\]\s+UpdateOverview\s+changed=(?<changed>\S+)\s+elapsed=(?<ms>\d+)ms\s*$", RegexOptions.Compiled);

    private sealed class ParsedCrash
    {
        public string FileName = "";
        public string Kind = "";
        public DateTime? Time;
        public string Version = "";
        public string Page = "";
        public string AccountCount = "";
        public string Thread = "";
        public string Note = "";
        public string RawException = "";
        public bool Corrupt;
        public int RawLineCount;
        public int NormalizedLineCount;
        public string Normalized = "";
        public string Type = "";
        public string Message = "";
        public string InnermostType = "";
        public string InnermostMessage = "";
        public string InnermostStack = "";
        public bool IsNested;
        public string GroupKey = "";
    }

    private sealed class CrashGroup
    {
        public int Id;
        public string Key = "";
        public bool Corrupt;
        public bool IsNested;
        public string Type = "";
        public string Message = "";
        public string InnermostType = "";
        public string InnermostMessage = "";
        public string InnermostStack = "";
        public string Normalized = "";
        public int RawLineCount;
        public int NormalizedLineCount;
        public string RawCorrupt = "";
        public List<ParsedCrash> Occurrences = new();
    }

    private sealed record LogEntry(DateTime? Time, string Thread, string Message, int LineIndex);
    private sealed record SlowItem(DateTime? Time, string Operation, long Ms, string Page, string Account, string Raw);
    private sealed record JankItem(DateTime? Time, long Ms, string Operation, long LastMs, string Page, string Account, string Raw);
    private sealed record PerfItem(DateTime? Time, string Changed, long Ms, string Raw);
    private sealed record TimelineItem(DateTime? Time, int Sequence, string Text);

    public static DiagnosticReport Build(
        IEnumerable<CrashFileInput>? crashFiles,
        string? diagnosticLog,
        DiagnosticExportInfo info,
        int maxChars = 48_000)
    {
        info ??= new DiagnosticExportInfo("", "", 0, "", "", "", DateTime.Now);
        var rawFiles = crashFiles?.ToList() ?? new List<CrashFileInput>();
        var rawLog = diagnosticLog ?? string.Empty;
        var budget = Math.Max(4096, maxChars);
        var crashes = rawFiles.Select(ParseCrash).ToList();
        var groups = GroupCrashes(crashes);
        var logs = ParseLog(rawLog, out var malformedLines);

        var slow = new List<SlowItem>();
        var jank = new List<JankItem>();
        var perf = new List<PerfItem>();
        foreach (var e in logs)
        {
            if (e.Message.StartsWith("[SlowOp]", StringComparison.Ordinal))
            {
                var m = SlowRx.Match(e.Message);
                if (m.Success && long.TryParse(m.Groups["ms"].Value, out var ms))
                    slow.Add(new SlowItem(e.Time, m.Groups["op"].Value, ms, m.Groups["page"].Value, m.Groups["acct"].Value, e.Message));
            }
            else if (e.Message.StartsWith("[Jank]", StringComparison.Ordinal))
            {
                var m = JankRx.Match(e.Message);
                if (m.Success && long.TryParse(m.Groups["ms"].Value, out var ms) && long.TryParse(m.Groups["last"].Value, out var last))
                    jank.Add(new JankItem(e.Time, ms, m.Groups["op"].Value, last, m.Groups["page"].Value, m.Groups["acct"].Value, e.Message));
            }
            else if (e.Message.StartsWith("[Perf]", StringComparison.Ordinal))
            {
                var m = PerfRx.Match(e.Message);
                if (m.Success && long.TryParse(m.Groups["ms"].Value, out var ms))
                    perf.Add(new PerfItem(e.Time, m.Groups["changed"].Value, ms, e.Message));
            }
        }

        var sb = new StringBuilder(Math.Min(budget, 65536));
        var nl = Environment.NewLine;
        void Line(string text = "") => sb.Append(text).Append(nl);
        string Stamp(DateTime? value) => value.HasValue ? value.Value.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) : "未知时间";
        string VersionText(string? value) => string.IsNullOrWhiteSpace(value) || value.Trim() == "?" ? "未知（该记录未写入真实版本）" : (value.StartsWith("v", StringComparison.OrdinalIgnoreCase) ? value : "v" + value);
        Line("== CheckinHub 精简诊断报告 ==");
        Line($"导出时间: {info.Now:yyyy-MM-dd HH:mm:ss}");
        Line();
        Line("## 1. 元信息");
        Line($"- 版本: {VersionText(info.Version)}");
        var pageText = OneLine(info.Page);
        Line($"- 当前页面: {(pageText.Length > 0 && pageText != "?" ? pageText : "未知")} · 账号数: {info.AccountCount}");
        Line($"- 设备: {OneLine(info.Device)}");
        Line($"- 内存: {OneLine(info.Memory)}");
        Line($"- 日志目录: {OneLine(info.LogDirectory)}");
        Line();

        Line("## 2. 证据总览");
        Line($"- 原始崩溃文件: {rawFiles.Count} 份（crash-*.txt）；可解析 {crashes.Count(c => !c.Corrupt)} 份，无法解析 {crashes.Count(c => c.Corrupt)} 份。");
        Line($"- 唯一异常组: {groups.Count} 组；原始记录 {crashes.Count} 条，同组多次上报合并 {crashes.Count - groups.Count} 条。");
        Line("- 合并规则: 仅规范化换行并合并相邻完全相同栈帧后，完整异常文本相同的记录归为一组；入口类型不同不视为不同根因。");
        Line($"- diagnostic.log: {rawLog.Length} 字符，时间戳行 {logs.Count(e => e.Time.HasValue)} 条，无法解析的时间戳/续行 {malformedLines} 行；SlowOp {slow.Count} 次，Jank {jank.Count} 次。原始日志保留原样。");
        Line();

        Line("## 3. 唯一异常（按首次时间排序；完整栈不截断）");
        if (groups.Count == 0)
        {
            Line("(未发现崩溃/异常记录)");
            Line();
        }
        var displayId = 1;
        foreach (var g in groups.OrderBy(g => g.Occurrences.Min(o => o.Time) ?? DateTime.MaxValue).ToList())
        {
            g.Id = displayId++;
            FormatGroup(sb, g, Stamp, VersionText);
        }

        Line("## 4. 操作与性能摘要");
        Line($"- 导出时当前操作: {(string.IsNullOrWhiteSpace(info.CurrentOperation) ? "(空闲/未记录)" : info.CurrentOperation)}");
        Line(info.LastOperation.Length > 0
            ? $"- 最近完成操作: {info.LastOperation} · 耗时 {info.LastOperationMs}ms"
            : "- 最近完成操作: (尚无记录)");
        FormatPerformance(sb, slow, jank, Stamp);
        Line();

        var footer = new StringBuilder();
        footer.AppendLine("## 6. 导出范围与折叠说明");
        footer.AppendLine("- 崩溃组保留完整类型、消息、规范化的因果栈，不按预算截断；如完整栈已超过预算，仍全部输出并明确标记。");
        footer.AppendLine("- 每条崩溃文件附带的最近 6000 字符日志副本不重复展开；原始 diagnostic.log 与崩溃文件未被本格式化器改写，完整证据仍在设备日志目录。");
        footer.AppendLine("- SlowOp/Jank/Perf 已汇总为上式；时间线只选摘关键节点和代表性慢记录，不代表原始日志总行数。格式损坏的崩溃文件逐份保留原文摘录供人工核对。");
        var footerText = footer.ToString();

        // 预算只裁剪可选的时间线选摘，不裁剪唯一异常或它们的栈。
        var timelineTitle = "## 5. 相关时间线（最早→最近；选摘）" + nl;
        var fixedLength = sb.Length + timelineTitle.Length + footerText.Length + 128;
        var timelineBudget = budget - fixedLength;
        var candidates = BuildTimelineCandidates(groups, logs, slow, jank, perf);
        var selected = new List<TimelineItem>();
        var used = 0;
        var timelineBudgetPositive = timelineBudget > 0;
        if (timelineBudgetPositive)
        {
            foreach (var c in candidates)
            {
                var len = c.Text.Length + nl.Length;
                if (used + len <= timelineBudget)
                {
                    selected.Add(c);
                    used += len;
                }
            }
        }
        var omitted = candidates.Count - selected.Count;
        Line(timelineTitle.TrimEnd());
        if (selected.Count == 0)
            Line(omitted > 0 ? $"(时间线选摘已折叠 {omitted} 条：遵循 {budget} 字符预算)" : "(无相关日志节点)");
        else
        {
            foreach (var item in selected.OrderBy(s => s.Time ?? DateTime.MaxValue).ThenBy(s => s.Sequence))
                Line(item.Text);
            if (omitted > 0)
                Line($"(另有 {omitted} 条时间线候选已因 {budget} 字符预算折叠；上方 SlowOp/Jank 汇总与异常组仍完整)");
        }
        Line();
        sb.Append(footerText);

        var reportText = sb.ToString();
        var exceeds = reportText.Length > budget;
        if (exceeds)
        {
            // 仍不裁剪唯一异常。将预算事实放在头部元信息之后的显眼位置。
            var marker = "## 2. 证据总览" + nl;
            var note = $"- 预算: 请求 {budget} 字符；唯一异常与完整栈为强制保留项，本报告 {reportText.Length} 字符，超出部分来自不可截断的原始证据。" + nl;
            var at = reportText.IndexOf(marker, StringComparison.Ordinal);
            if (at >= 0)
            {
                at += marker.Length;
                reportText = reportText.Insert(at, note);
            }
        }
        return new DiagnosticReport(reportText, groups.Count, rawFiles.Count, logs.Count, slow.Count, jank.Count,
            omitted > 0 || !timelineBudgetPositive, exceeds);
    }

    private static ParsedCrash ParseCrash(CrashFileInput file)
    {
        var name = file?.FileName ?? "(未命名)";
        var raw = (file?.Content ?? string.Empty).TrimStart('\uFEFF').Replace("\r\n", "\n").Replace('\r', '\n');
        var p = new ParsedCrash { FileName = name };
        try
        {
            var lines = raw.Split('\n');
            var excMarker = Array.FindIndex(lines, l => l.Trim() == "---- 异常 ----");
            var tailMarker = Array.FindIndex(lines, l => l.Trim() == "---- 最近日志 / 卡顿记录 ----");
            var endExc = tailMarker > excMarker && excMarker >= 0 ? tailMarker : lines.Length;
            if (excMarker < 0 || endExc <= excMarker + 1)
            {
                p.Corrupt = true;
                p.RawException = raw.Trim();
                p.GroupKey = "corrupt:" + name + ":" + raw.Length;
                return p;
            }
            for (var i = 0; i < excMarker; i++)
            {
                var colon = lines[i].IndexOf(':');
                if (colon <= 0)
                    continue;
                var key = lines[i][..colon].Trim();
                var value = lines[i][(colon + 1)..].Trim();
                switch (key)
                {
                    case "类型": p.Kind = value; break;
                    case "时间":
                        if (DateTime.TryParseExact(value, "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var exact))
                            p.Time = exact;
                        else if (DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var parsed))
                            p.Time = parsed;
                        break;
                    case "版本": p.Version = value; break;
                    case "页面": p.Page = value; break;
                    case "账号数量": p.AccountCount = value; break;
                    case "线程": p.Thread = value; break;
                    case "备注": p.Note = value; break;
                }
            }
            if (!p.Time.HasValue && file!.LastWriteTime != default)
                p.Time = file.LastWriteTime;
            var exceptionLines = lines[excMarker..endExc].Skip(1).ToList();
            while (exceptionLines.Count > 0 && string.IsNullOrWhiteSpace(exceptionLines[0]))
                exceptionLines.RemoveAt(0);
            while (exceptionLines.Count > 0 && string.IsNullOrWhiteSpace(exceptionLines[^1]))
                exceptionLines.RemoveAt(exceptionLines.Count - 1);
            if (exceptionLines.Count == 0)
            {
                p.Corrupt = true;
                p.RawException = raw.Trim();
                p.GroupKey = "corrupt:" + name + ":" + raw.Length;
                return p;
            }
            p.RawException = string.Join("\n", exceptionLines);
            var normalized = NormalizeException(p.RawException, out var rawCount, out var normalizedCount);
            if (normalized.Length == 0)
            {
                p.Corrupt = true;
                p.GroupKey = "corrupt:" + name;
                return p;
            }
            p.Normalized = normalized;
            p.RawLineCount = rawCount;
            p.NormalizedLineCount = normalizedCount;
            ParseCausal(p, normalized);
            p.GroupKey = "ex:" + normalized;
            return p;
        }
        catch
        {
            p.Corrupt = true;
            p.RawException = raw.Trim();
            p.GroupKey = "corrupt:" + name + ":" + raw.Length;
            return p;
        }
    }

    /// <summary>统一换行/行尾空白，仅折叠连续的完全相同栈帧；所有不同帧保持原顺序。</summary>
    private static string NormalizeException(string raw, out int rawLineCount, out int normalizedLineCount)
    {
        var rawLines = (raw ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var output = new List<string>();
        string? previousFrame = null;
        var framesSeen = 0;
        foreach (var sourceLine in rawLines)
        {
            var line = sourceLine.TrimEnd();
            if (line.Length == 0 && output.Count == 0)
                continue;
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("at ", StringComparison.Ordinal))
            {
                framesSeen++;
                if (previousFrame != null && string.Equals(previousFrame, trimmed, StringComparison.Ordinal))
                    continue;
                previousFrame = trimmed;
                output.Add("   " + CollapseSpaces(trimmed));
            }
            else
            {
                previousFrame = null;
                output.Add(CollapseSpaces(line));
            }
        }
        while (output.Count > 0 && string.IsNullOrWhiteSpace(output[^1]))
            output.RemoveAt(output.Count - 1);
        rawLineCount = framesSeen + rawLines.Count(l => l.TrimStart().StartsWith("at ", StringComparison.Ordinal) is false && !string.IsNullOrWhiteSpace(l));
        // 只统计原始异常块的帧数（排除头部空行），用于告知重复帧折叠情况。
        rawLineCount = rawLines.Count(l => l.TrimStart().StartsWith("at ", StringComparison.Ordinal));
        normalizedLineCount = output.Count(l => l.TrimStart().StartsWith("at ", StringComparison.Ordinal));
        return string.Join("\n", output);
    }

    private static string CollapseSpaces(string line) => Regex.Replace(line, @"[ \t]+", " ");

    private static string OneLine(string? value) => (value ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();

    private static void ParseCausal(ParsedCrash p, string normalized)
    {
        var lines = normalized.Split('\n');
        var header = lines.FirstOrDefault(l => !string.IsNullOrWhiteSpace(l)) ?? "";
        SplitHeader(header, out p.Type, out p.Message);
        p.InnermostType = p.Type;
        p.InnermostMessage = p.Message;
        var markerIndex = -1;
        for (var i = 0; i < lines.Length; i++)
            if (lines[i].Contains("--->", StringComparison.Ordinal))
                markerIndex = i;
        p.IsNested = markerIndex >= 0;
        if (!p.IsNested)
        {
            p.InnermostStack = string.Join("\n", lines.Where(l => l.TrimStart().StartsWith("at ", StringComparison.Ordinal)));
            return;
        }
        var marker = lines[markerIndex];
        var arrow = marker.IndexOf("--->", StringComparison.Ordinal) + 4;
        var innerHeader = marker[arrow..].Trim();
        SplitHeader(innerHeader, out var innerType, out var innerMessage);
        // 极少数嵌套异常格式把内层类型/消息放在标记后的下一行。
        if (innerHeader.Length == 0 && markerIndex + 1 < lines.Length)
        {
            SplitHeader(lines[markerIndex + 1].Trim(), out innerType, out innerMessage);
        }
        p.InnermostType = string.IsNullOrWhiteSpace(innerType) ? p.Type : innerType;
        p.InnermostMessage = innerMessage;
        var frames = new List<string>();
        for (var i = markerIndex + 1; i < lines.Length; i++)
        {
            var trimmed = lines[i].TrimStart();
            if (trimmed.Contains("--- End of inner exception stack trace ---", StringComparison.Ordinal))
                break;
            if (trimmed.StartsWith("at ", StringComparison.Ordinal))
            {
                var frame = CollapseSpaces(trimmed);
                if (frames.Count == 0 || frames[^1] != frame) frames.Add(frame);
            }
            else if (!string.IsNullOrWhiteSpace(trimmed) && trimmed.Contains(':') &&
                     !trimmed.StartsWith("at ", StringComparison.Ordinal) && frames.Count > 0)
                break;
        }
        if (frames.Count == 0)
        {
            // 某些 Mono 栈不含 “--->” 标记，或内层无帧；完整栈仍保留在下面。
            p.InnermostStack = string.Join("\n", lines.Where(l => l.TrimStart().StartsWith("at ", StringComparison.Ordinal)).Select(l => l.TrimStart()));
        }
        else
            p.InnermostStack = string.Join("\n", frames);
    }

    private static void SplitHeader(string header, out string type, out string message)
    {
        header = (header ?? string.Empty).Trim();
        var colon = header.IndexOf(':');
        if (colon < 0)
        {
            type = header;
            message = "";
        }
        else
        {
            type = header[..colon].Trim();
            message = header[(colon + 1)..].Trim();
        }
    }

    private static List<CrashGroup> GroupCrashes(List<ParsedCrash> crashes)
    {
        var groups = new List<CrashGroup>();
        foreach (var c in crashes)
        {
            var group = groups.FirstOrDefault(g => !g.Corrupt && !c.Corrupt && g.Key == c.GroupKey);
            if (group == null)
            {
                group = new CrashGroup
                {
                    Key = c.GroupKey, Corrupt = c.Corrupt, Type = c.Type, Message = c.Message,
                    InnermostType = c.InnermostType, InnermostMessage = c.InnermostMessage,
                    InnermostStack = c.InnermostStack, Normalized = c.Normalized, IsNested = c.IsNested,
                    RawLineCount = c.RawLineCount, NormalizedLineCount = c.NormalizedLineCount,
                    RawCorrupt = c.Corrupt ? c.RawException : "",
                };
                groups.Add(group);
            }
            group.Occurrences.Add(c);
        }
        return groups;
    }

    private static void FormatGroup(StringBuilder sb, CrashGroup g, Func<DateTime?, string> stamp, Func<string?, string> version)
    {
        sb.AppendLine();
        if (g.Corrupt)
        {
            var first = g.Occurrences.OrderBy(o => o.Time ?? DateTime.MaxValue).First();
            sb.AppendLine($"### 异常 G{g.Id:00} · 无法解析的崩溃文件");
            sb.AppendLine($"- 首次/最近: {stamp(first.Time)}");
            sb.AppendLine($"- 原始文件: {first.FileName}");
            sb.AppendLine("- 说明: 文件为空、缺少异常分隔符或异常块不可读；无法可靠提取栈。以下保留原文摘录，不与其他文件合并。");
            var raw = g.RawCorrupt;
            var capped = raw.Length > 6000 ? raw[..6000] + "\n...(损坏原文过长，仅摘录前 6000 字符；完整原始文件仍在设备)" : raw;
            sb.AppendLine("原始内容摘录:");
            sb.AppendLine("<<<RAW");
            sb.AppendLine(capped);
            sb.AppendLine("RAW>>>");
            sb.AppendLine();
            return;
        }
        var ordered = g.Occurrences.OrderBy(o => o.Time ?? DateTime.MaxValue).ToList();
        var firstTime = ordered.First().Time;
        var latestTime = ordered.Last().Time;
        sb.AppendLine($"### 异常 G{g.Id:00} · {g.Type} · {g.Occurrences.Count} 次上报");
        sb.AppendLine($"- 消息: {(string.IsNullOrWhiteSpace(g.Message) ? "(无消息)" : g.Message)}");
        sb.AppendLine($"- 首次: {stamp(firstTime)} · 最近: {stamp(latestTime)}");
        sb.AppendLine($"- 去重: {g.Occurrences.Count} 条原始记录合并为 1 组根因；页面/版本各取实际记录值，不把不同处理器入口误计为多次根因。");
        var terminating = ordered.Any(o => o.Note.Contains("IsTerminating=True", StringComparison.OrdinalIgnoreCase));
        var handledFalse = ordered.Any(o => o.Note.Contains("Handled=False", StringComparison.OrdinalIgnoreCase));
        sb.AppendLine($"- 终止/处理标志: {(terminating ? "IsTerminating=True" : "未见 IsTerminating=True")} · {(handledFalse ? "Handled=False" : "未见 Handled=False")}；入口差异见下，均指向同一异常栈。");
        foreach (var o in ordered)
        {
            var detail = new List<string>();
            if (!string.IsNullOrWhiteSpace(o.Page)) detail.Add("页面=" + OneLine(o.Page));
            if (!string.IsNullOrWhiteSpace(o.Version)) detail.Add("版本=" + version(o.Version));
            if (!string.IsNullOrWhiteSpace(o.Thread)) detail.Add("线程=" + OneLine(o.Thread));
            if (!string.IsNullOrWhiteSpace(o.Kind)) detail.Add("入口=" + OneLine(o.Kind));
            if (!string.IsNullOrWhiteSpace(o.Note)) detail.Add("备注=" + OneLine(o.Note));
            detail.Add("文件=" + o.FileName);
            sb.AppendLine($"  - {stamp(o.Time)} · {string.Join(" · ", detail)}");
        }
        if (g.IsNested)
        {
            sb.AppendLine("- 最内层因果异常:");
            sb.AppendLine($"  {g.InnermostType}: {g.InnermostMessage}");
            if (!string.IsNullOrWhiteSpace(g.InnermostStack))
            {
                sb.AppendLine("  最内层因果栈:");
                foreach (var frame in g.InnermostStack.Split('\n'))
                    sb.AppendLine("    " + frame.Trim());
            }
        }
        var dedupNote = g.RawLineCount > g.NormalizedLineCount
            ? $"原 {g.RawLineCount} 个栈帧，合并相邻完全相同的 {g.RawLineCount - g.NormalizedLineCount} 个重复帧"
            : $"{g.RawLineCount} 个栈帧，无相邻完全重复";
        sb.AppendLine($"- 完整异常（类型、消息与因果栈；{dedupNote}，未截断）:");
        sb.AppendLine("<<<EXCEPTION");
        sb.AppendLine(g.Normalized);
        sb.AppendLine("EXCEPTION>>>");
        sb.AppendLine();
    }

    private static List<LogEntry> ParseLog(string rawLog, out int malformed)
    {
        var entries = new List<LogEntry>();
        malformed = 0;
        if (string.IsNullOrEmpty(rawLog)) return entries;
        var lines = rawLog.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].TrimStart('\uFEFF');
            if (line.Length == 0) continue;
            var m = LogLineRx.Match(line);
            if (m.Success && DateTime.TryParseExact(m.Groups["time"].Value, "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var time))
            {
                entries.Add(new LogEntry(time, m.Groups["thread"].Value, m.Groups["msg"].Value, i));
                continue;
            }
            if (entries.Count > 0 && char.IsWhiteSpace(line[0]))
            {
                // 堆栈/换行的续行并入上一条，保留时间上下文；仍计作损坏格式续行。
                var last = entries[^1];
                entries[^1] = last with { Message = last.Message + "\n" + line };
                malformed++;
            }
            else
            {
                malformed++;
            }
        }
        return entries;
    }

    private static void FormatPerformance(StringBuilder sb, List<SlowItem> slow, List<JankItem> jank, Func<DateTime?, string> stamp)
    {
        sb.AppendLine("- SlowOp（单次耗时达到应用记录阈值）按操作汇总:");
        if (slow.Count == 0) sb.AppendLine("  (无)");
        foreach (var group in slow.GroupBy(s => s.Operation).OrderByDescending(g => g.Max(s => s.Ms)))
        {
            var items = group.ToList();
            var last = items.Last();
            var page = string.IsNullOrEmpty(last.Page) ? "" : $" · 最近页面={last.Page} · 账号={last.Account}";
            sb.AppendLine($"  - {last.Operation}: {items.Count} 次 · 最大 {items.Max(s => s.Ms)}ms · 平均 {items.Average(s => s.Ms):0.#}ms · 最近 {stamp(last.Time)} {last.Ms}ms{page}");
            if (items.Count >= 3)
                sb.AppendLine($"    上下文: 首次 {stamp(items.First().Time)} {items.First().Ms}ms · 最近原始记录: {OneLine(last.Raw)}");
        }
        sb.AppendLine("- Jank（主线程心跳阻塞估算，阈值由采集端固定配置）:");
        if (jank.Count == 0) sb.AppendLine("  (无)");
        else
        {
            var last = jank.Last();
            sb.AppendLine($"  - 共 {jank.Count} 次 · 最大阻塞约 {jank.Max(j => j.Ms)}ms · 最近 {stamp(last.Time)} {last.Ms}ms · 当前/最近操作={last.Operation} · 最近操作耗时={last.LastMs}ms · 页面={last.Page} · 账号={last.Account}");
            sb.AppendLine($"  - 最近原始记录: {OneLine(last.Raw)}");
        }
    }

    private static List<TimelineItem> BuildTimelineCandidates(List<CrashGroup> groups, List<LogEntry> logs, List<SlowItem> slow, List<JankItem> jank, List<PerfItem> perf)
    {
        var candidates = new List<TimelineItem>();
        var seq = 0;
        var stamp = new Func<DateTime?, string>(v => v.HasValue ? v.Value.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) : "未知时间");
        foreach (var g in groups)
        {
            var first = g.Occurrences.Min(o => o.Time);
            var latest = g.Occurrences.Max(o => o.Time);
            var label = g.Corrupt ? "无法解析文件" : g.Type;
            candidates.Add(new TimelineItem(first, seq++, $"{stamp(first)} · [异常首次] G{g.Id:00} {label} · {g.Occurrences.Count} 条原始上报（{string.Join(", ", g.Occurrences.Select(o => o.Kind).Where(k => k.Length > 0).Distinct())}）"));
            if (latest.HasValue && latest != first)
                candidates.Add(new TimelineItem(latest, seq++, $"{stamp(latest)} · [同组最近] G{g.Id:00} {label}（仍是同一根因，不另计新异常）"));
        }
        // 最新慢记录优先，避免启动早期大量内存日志把最后异常操作挤出预算。
        foreach (var s in slow.AsEnumerable().Reverse().Take(8).Reverse())
            candidates.Add(new TimelineItem(s.Time, seq++, $"{stamp(s.Time)} · [SlowOp] {s.Operation} {s.Ms}ms · 页面={s.Page} · 账号={s.Account}"));
        foreach (var j in jank.AsEnumerable().Reverse().Take(6).Reverse())
            candidates.Add(new TimelineItem(j.Time, seq++, $"{stamp(j.Time)} · [Jank] 阻塞约 {j.Ms}ms · 当前/最近操作={j.Operation} · 最近操作={j.LastMs}ms · 页面={j.Page} · 账号={j.Account}"));
        foreach (var p in perf.Where(p => p.Ms >= 100).Reverse().Take(6).Reverse())
            candidates.Add(new TimelineItem(p.Time, seq++, $"{stamp(p.Time)} · [Perf] {p.Changed} · {p.Ms}ms"));

        var key = logs.Where(e => IsKeyNode(e.Message)).ToList();
        // 时间线关键节点从最近向前挑选，保持起始节点若预算允许。排序后在预算内均衡保留。
        foreach (var e in key.AsEnumerable().Reverse())
        {
            var firstLine = e.Message.Split('\n')[0];
            candidates.Add(new TimelineItem(e.Time, seq++, $"{stamp(e.Time)} · {firstLine}"));
        }
        var failures = logs.Where(e => e.Message.StartsWith("[diag]", StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var e in failures.AsEnumerable().Reverse().Take(8).Reverse())
        {
            var firstLine = e.Message.Split('\n')[0];
            candidates.Add(new TimelineItem(e.Time, seq++, $"{stamp(e.Time)} · {firstLine}"));
        }
        // 最新的优先进入预算；最终输出重新按时间排序。
        return candidates.OrderBy(c => c.Sequence).ToList();
    }

    private static bool IsKeyNode(string message)
        => message.StartsWith("[start]", StringComparison.Ordinal)
           || message.StartsWith("[boot]", StringComparison.Ordinal)
           || message.StartsWith("[memory]", StringComparison.Ordinal);
}
