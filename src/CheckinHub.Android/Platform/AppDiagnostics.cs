using System.Text;
using Android.App;
using Android.Content;
using Android.OS;
using Android.Runtime;
using CheckinHub.Android.Ui;
using CheckinHub.Core.Diagnostics;
using Path = System.IO.Path;
using File = System.IO.File;
using Directory = System.IO.Directory;

namespace CheckinHub.Android.Platform;

/// <summary>
/// 本机诊断取证：
///   · 全局异常（AndroidEnvironment / AppDomain / 未观察 Task）落盘到 FilesDir/logs/crash-&lt;时间&gt;.txt；
///   · 主线程心跳检测：心跳间隔 500ms，实际延迟超过阈值判定为主线程卡顿，记录当时操作名与耗时；
///   · 关键 UI 操作可用 <see cref="Measure"/> 包裹，超过阈值的慢操作同样写入日志；
///   · 设置页可复制/导出全部诊断日志。
/// </summary>
public static class AppDiagnostics
{
    private const string Tag = "CheckinHubDiag";
    private const int MaxLogBytes = 320 * 1024;
    private const int HeartbeatIntervalMs = 500;
    private const int JankThresholdMs = 180;
    private const int SlowOperationThresholdMs = 150;
    private const int DefaultExportChars = 60_000;

    private static readonly object Sync = new();
    private static readonly HeartbeatRunnable Heartbeat = new();

    private static Context? _context;
    private static string _logDir = string.Empty;
    private static Handler? _handler;
    private static bool _initialized;
    private static bool _foreground;
    private static long _lastHeartbeatAt;
    private static long _lastJankLogAt;

    private static volatile string _version = "?";
    private static volatile string _page = "?";
    private static volatile int _accounts;
    private static volatile string _currentOperation = string.Empty;
    private static volatile string _lastOperation = string.Empty;
    private static long _lastOperationMs;
    private static long _lastOperationAt;

    public static bool IsInitialized => _initialized;

    public static string LogDirectory => _logDir;

    public static void Init(Context context)
    {
        if (_initialized)
            return;
        try
        {
            _context = context.ApplicationContext ?? context;
            var filesDir = _context.FilesDir?.AbsolutePath ?? context.FilesDir?.AbsolutePath ?? context.CacheDir?.AbsolutePath;
            if (string.IsNullOrEmpty(filesDir))
                return;
            _logDir = Path.Combine(filesDir, "logs");
            Directory.CreateDirectory(_logDir);
            _handler = new Handler(Looper.MainLooper!);

            // 版本必须早于 [start]/首个崩溃写入；此前版本只在首次 RenderPage 才更新，导致早期日志出现 v?。
            try
            {
#pragma warning disable CA1422
                var package = _context.PackageManager?.GetPackageInfo(_context.PackageName!, 0);
#pragma warning restore CA1422
                var actualVersion = package?.VersionName;
                if (!string.IsNullOrWhiteSpace(actualVersion))
                    _version = actualVersion!;
            }
            catch
            {
                // 包信息不可用时保留 UpdateState 写入的值，导出时明确标记未知。
            }

            AndroidEnvironment.UnhandledExceptionRaiser += OnUnhandledExceptionRaiser;
            AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandled;
            TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

            _initialized = true;
            var lowRam = IsLowRamDevice();
            Log($"[start] 应用启动 · 版本=v{_version} · 页面={_page} · 账号={_accounts} · lowRam={lowRam} · memoryClass={MemoryClassMb()}MB");
            global::Android.Util.Log.Info(Tag, $"diagnostics ready dir={_logDir} lowRam={lowRam}");
            if (_foreground)
                ScheduleHeartbeat();
        }
        catch
        {
            // 诊断设施初始化失败不能影响正常启动
        }
    }

    public static void UpdateState(string page, int accountCount, string version)
    {
        _page = page ?? string.Empty;
        _accounts = accountCount;
        if (!string.IsNullOrWhiteSpace(version))
            _version = version;
    }

    public static void SetForeground(bool foreground)
    {
        _foreground = foreground;
        if (foreground)
        {
            lock (Sync)
                _lastHeartbeatAt = 0;
            ScheduleHeartbeat();
        }
    }

    // ---------------- 全局异常落盘 ----------------

    private static void OnUnhandledExceptionRaiser(object? sender, RaiseThrowableEventArgs e)
    {
        WriteCrash("AndroidEnvironment.UnhandledException", e.Exception, $"Handled={e.Handled}");
        // 不吞掉异常：保留系统默认崩溃流程，只负责先把现场写盘。
    }

    private static void OnAppDomainUnhandled(object? sender, UnhandledExceptionEventArgs e)
    {
        WriteCrash("AppDomain.UnhandledException", e.ExceptionObject as Exception,
            $"IsTerminating={e.IsTerminating} ExceptionObject={e.ExceptionObject?.GetType().Name ?? "null"}");
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        WriteCrash("TaskScheduler.UnobservedTaskException", e.Exception, "未观察的异步任务异常");
        try
        {
            e.SetObserved();
        }
        catch
        {
            // 忽略
        }
    }

    /// <summary>写一份独立的崩溃/异常文件：FilesDir/logs/crash-&lt;时间&gt;.txt，并追加到 diagnostic.log。</summary>
    public static string? WriteCrash(string kind, Exception? ex, string? note = null)
    {
        try
        {
            var dir = EnsureLogDir();
            if (dir.Length == 0)
                return null;
            var now = DateTime.Now;
            var path = Path.Combine(dir, $"crash-{now:yyyyMMdd-HHmmss-fff}.txt");
            var sb = new StringBuilder(4096);
            sb.AppendLine("CheckinHub 崩溃 / 异常记录");
            sb.AppendLine($"类型: {kind}");
            sb.AppendLine($"时间: {now:yyyy-MM-dd HH:mm:ss.fff}");
            sb.AppendLine($"版本: v{_version}");
            sb.AppendLine($"页面: {_page}");
            sb.AppendLine($"账号数量: {_accounts}");
            sb.AppendLine($"设备: {DeviceSummary()}");
            sb.AppendLine($"进程内存: usedHeap={UsedHeapMb()}MB / memoryClass={MemoryClassMb()}MB");
            sb.AppendLine($"线程: {Thread.CurrentThread.Name ?? "(unnamed)"} #{Thread.CurrentThread.ManagedThreadId}");
            if (!string.IsNullOrWhiteSpace(note))
                sb.AppendLine($"备注: {note}");
            sb.AppendLine("---- 异常 ----");
            sb.AppendLine(ex?.ToString() ?? "(无托管异常对象)");
            sb.AppendLine("---- 最近日志 / 卡顿记录 ----");
            sb.AppendLine(TailOfDiagnosticLog(6000));
            File.WriteAllText(path, sb.ToString(), Encoding.UTF8);

            Log($"[CRASH] kind={kind} file={Path.GetFileName(path)} ex={ex?.GetType().Name ?? "null"} msg={ex?.Message}");
            global::Android.Util.Log.Error(Tag, $"crash written: {path} · {kind} · {ex?.Message}");
            return path;
        }
        catch
        {
            return null;
        }
    }

    // ---------------- 日志 ----------------

    public static void Log(string message)
    {
        if (!_initialized || string.IsNullOrWhiteSpace(message))
            return;
        try
        {
            var dir = EnsureLogDir();
            if (dir.Length == 0)
                return;
            var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [T{System.Environment.CurrentManagedThreadId}] {message}";
            lock (Sync)
            {
                var file = Path.Combine(dir, "diagnostic.log");
                File.AppendAllText(file, line + System.Environment.NewLine, Encoding.UTF8);
                var info = new FileInfo(file);
                if (info.Length > MaxLogBytes)
                    TrimLogFile(file);
            }
        }
        catch
        {
            // 日志失败不影响业务
        }
    }

    private static void TrimLogFile(string file)
    {
        try
        {
            var text = File.ReadAllText(file, Encoding.UTF8);
            var keep = Math.Max(8 * 1024, MaxLogBytes / 2);
            if (text.Length > keep)
                File.WriteAllText(file, text[^keep..], Encoding.UTF8);
        }
        catch
        {
            // 忽略
        }
    }

    private static string TailOfDiagnosticLog(int maxChars)
    {
        try
        {
            var dir = EnsureLogDir();
            if (dir.Length == 0)
                return string.Empty;
            var file = Path.Combine(dir, "diagnostic.log");
            if (!File.Exists(file))
                return string.Empty;
            var text = File.ReadAllText(file, Encoding.UTF8);
            return text.Length <= maxChars ? text : text[^maxChars..];
        }
        catch
        {
            return string.Empty;
        }
    }

    // ---------------- 主线程心跳 / 卡顿检测 ----------------

    private sealed class HeartbeatRunnable : Java.Lang.Object, Java.Lang.IRunnable
    {
        public void Run() => HeartbeatTick();
    }

    private static void ScheduleHeartbeat()
    {
        try
        {
            _handler?.RemoveCallbacks(Heartbeat);
            if (_handler != null && _foreground)
                _handler.PostDelayed(Heartbeat, HeartbeatIntervalMs);
        }
        catch
        {
            // 忽略
        }
    }

    private static void HeartbeatTick()
    {
        try
        {
            if (!_foreground)
                return;
            var now = System.Environment.TickCount64;
            var last = _lastHeartbeatAt;
            _lastHeartbeatAt = now;
            if (last > 0)
            {
                var gap = now - last;
                if (gap >= HeartbeatIntervalMs + JankThresholdMs && gap < 60_000 && now - _lastJankLogAt >= 1000)
                {
                    _lastJankLogAt = now;
                    var op = _currentOperation;
                    if (string.IsNullOrEmpty(op))
                        op = _lastOperation;
                    var opMs = _lastOperationMs;
                    var blocked = gap - HeartbeatIntervalMs;
                    Log($"[Jank] 主线程阻塞约 {blocked}ms（心跳间隔 {gap}ms） 当前/最近操作={SafeOp(op)} 最近操作耗时={opMs}ms 页面={_page} 账号={_accounts}");
                }
            }
        }
        catch
        {
            // 忽略
        }
        finally
        {
            try
            {
                _handler?.PostDelayed(Heartbeat, HeartbeatIntervalMs);
            }
            catch
            {
                // 忽略
            }
        }
    }

    /// <summary>包裹一段主线程同步操作：记录操作名与耗时，超过阈值写入慢操作日志，供卡顿心跳引用。</summary>
    public static IDisposable Measure(string operation)
    {
        var previous = _currentOperation;
        _currentOperation = operation;
        var sw = new System.Diagnostics.Stopwatch();
        sw.Start();
        return new MeasureScope(operation, previous, sw);
    }

    private sealed class MeasureScope : IDisposable
    {
        private readonly string _operation;
        private readonly string _previous;
        private readonly System.Diagnostics.Stopwatch _sw;
        private bool _disposed;

        public MeasureScope(string operation, string previous, System.Diagnostics.Stopwatch sw)
        {
            _operation = operation;
            _previous = previous;
            _sw = sw;
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            _sw.Stop();
            var ms = _sw.ElapsedMilliseconds;
            _lastOperation = _operation;
            _lastOperationMs = ms;
            _lastOperationAt = System.Environment.TickCount64;
            _currentOperation = _previous;
            if (ms >= SlowOperationThresholdMs)
                Log($"[SlowOp] {_operation} 耗时 {ms}ms 页面={_page} 账号={_accounts}");
        }
    }

    private static string SafeOp(string op)
        => string.IsNullOrWhiteSpace(op) ? "(空闲)" : op;

    // ---------------- 导出 / 复制 ----------------

    /// <summary>采集磁盘与进程状态后交给纯格式化器；不轮转、不改写任何原始文件。</summary>
    public static DiagnosticReport BuildExportReport(int maxChars = DefaultExportChars)
    {
        var inputs = new List<CrashFileInput>();
        var rawLog = string.Empty;
        try
        {
            var dir = EnsureLogDir();
            if (dir.Length > 0 && Directory.Exists(dir))
            {
                // 导出全部崩溃证据（不再只取最近 3 份、40k 截断），唯一异常由格式化器去重。
                foreach (var file in Directory.GetFiles(dir, "crash-*.txt"))
                {
                    try
                    {
                        var lastWrite = File.GetLastWriteTime(file);
                        inputs.Add(new CrashFileInput(Path.GetFileName(file), File.ReadAllText(file, Encoding.UTF8), lastWrite));
                    }
                    catch (Exception readError)
                    {
                        inputs.Add(new CrashFileInput(Path.GetFileName(file), "(读取失败: " + readError.Message + ")", File.GetLastWriteTime(file)));
                    }
                }
                var logFile = Path.Combine(dir, "diagnostic.log");
                if (File.Exists(logFile))
                    rawLog = File.ReadAllText(logFile, Encoding.UTF8);
            }
        }
        catch
        {
            // 单个目录读取失败仍导出已采集的证据及元信息。
        }
        var info = new DiagnosticExportInfo(
            _version, _page, _accounts, DeviceSummary(),
            $"usedHeap={UsedHeapMb()}MB / memoryClass={MemoryClassMb()}MB · lowRam={IsLowRamDevice()}",
            _logDir, DateTime.Now,
            _currentOperation, _lastOperation, _lastOperationMs);
        var report = DiagnosticReportFormatter.Build(inputs, rawLog, info, maxChars);
        try
        {
            // 结构化接口／判定诊断本身已脱敏，独立成段附在末尾，便于一次导出直接定位问题。
            var structured = StructuredDiagnosticsHost.BuildExportSection();
            if (!string.IsNullOrWhiteSpace(structured))
                report = report with { Text = report.Text.TrimEnd() + System.Environment.NewLine + System.Environment.NewLine + structured };
        }
        catch
        {
            // 结构化诊断附加失败不影响原有日志导出
        }
        return report;
    }

    public static string BuildExportText(int maxChars = DefaultExportChars)
        => BuildExportReport(maxChars).Text;

    public static string? WriteExportFile(string text)
    {
        try
        {
            var ctx = _context;
            var dir = ctx?.CacheDir?.AbsolutePath;
            if (string.IsNullOrEmpty(dir))
                return null;
            var folder = Path.Combine(dir, "diagnostics");
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, $"checkinhub-diagnostics-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
            File.WriteAllText(path, text, Encoding.UTF8);
            return path;
        }
        catch
        {
            return null;
        }
    }

    // ---------------- 设备信息 ----------------

    private static string EnsureLogDir()
    {
        if (_logDir.Length == 0)
        {
            try
            {
                _logDir = Path.Combine(_context!.FilesDir!.AbsolutePath, "logs");
            }
            catch
            {
                return string.Empty;
            }
        }

        try
        {
            Directory.CreateDirectory(_logDir);
        }
        catch
        {
            return string.Empty;
        }

        return _logDir;
    }

    private static string DeviceSummary()
    {
        try
        {
            var abi = Build.SupportedAbis?.FirstOrDefault() ?? "?";
            return $"{Build.Manufacturer} {Build.Model} · Android {Build.VERSION.Release} (SDK {(int)Build.VERSION.SdkInt}) · ABI {abi}";
        }
        catch
        {
            return "未知设备";
        }
    }

    public static bool IsLowRamDevice()
    {
        try
        {
            var am = _context?.GetSystemService(Context.ActivityService) as ActivityManager;
            return am?.IsLowRamDevice ?? false;
        }
        catch
        {
            return false;
        }
    }

    private static int MemoryClassMb()
    {
        try
        {
            var am = _context?.GetSystemService(Context.ActivityService) as ActivityManager;
            return am?.MemoryClass ?? 0;
        }
        catch
        {
            return 0;
        }
    }

    private static long UsedHeapMb()
    {
        try
        {
            var runtime = Java.Lang.Runtime.GetRuntime();
            if (runtime == null)
                return 0;
            return (runtime.TotalMemory() - runtime.FreeMemory()) / 1024 / 1024;
        }
        catch
        {
            return 0;
        }
    }
}

