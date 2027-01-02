using CheckinHub.Core.Updates;

namespace CheckinHub.Tests;

/// <summary>v3.15.01: 下载遥测的实时速率、衰减、格式与界面接线回归；不依赖 Android 运行时。</summary>
internal static class Round82DownloadTelemetryTests
{
    private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
    private static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what}: expected [{expected}], got [{actual}]");
    }
    private static void Near(double expected, double actual, double tolerance, string what)
        => Check(Math.Abs(expected - actual) <= tolerance, $"{what}: expected ~{expected}, got {actual}");
    private static void Contains(string haystack, string needle, string what)
        => Check(haystack.Contains(needle, StringComparison.Ordinal), what + " (missing: " + needle + ")");
    private static void HasNot(string haystack, string needle, string what)
        => Check(!haystack.Contains(needle, StringComparison.Ordinal), what + " (unexpected: " + needle + ")");
    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "src", "CheckinHub.Core"))) return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("找不到仓库根目录");
    }

    public static void Run(Action<string, Action> run)
    {
        run("R82 telemetry speed: first bytes establish a baseline, then instantaneous throughput is exponentially smoothed", () =>
        {
            long now = 10_000;
            var meter = new DownloadRateMeter(() => now);
            var baseline = meter.Observe(0);
            Check(!baseline.HasRate, "no speed is invented before two samples with bytes");
            Check(!baseline.Stalled, "initial connection is not yet stalled");

            now += 250;
            var first = meter.Observe(262_144);
            Check(first.HasRate, "second sample derives a real rate from persisted bytes");
            Near(1_048_576d, first.BytesPerSecond, 0.01d, "256 KiB in 250ms = 1 MiB/s");
            Check(!first.Stalled, "fresh bytes are active");

            // 下一窗口更快：250ms 写入 512 KiB，瞬时 2 MiB/s。平滑值应上升但不会瞬间跳到 2。
            now += 250;
            var faster = meter.Observe(262_144 + 524_288);
            var alpha = 1d - Math.Exp(-0.25d / 0.8d);
            var expected = 1_048_576d + alpha * (2_097_152d - 1_048_576d);
            Near(expected, faster.BytesPerSecond, 0.5d, "EWMA follows increased throughput without jittering to the instant spike");
            Check(faster.BytesPerSecond > first.BytesPerSecond && faster.BytesPerSecond < 2_097_152d, "smoothed speed is between old and new instantaneous rates");

            // 重复同一个字节数不是新采样，不应刷新最后活动时间。
            var repeated = meter.Snapshot(now + 500);
            var decayed = meter.Snapshot(now + 900);
            Check(repeated.BytesPerSecond > decayed.BytesPerSecond, "idle time decays the displayed rate");
            Check(decayed.BytesPerSecond > 0d && !decayed.Stalled, "short idle gap still shows a decaying live rate");
            var stalled = meter.Snapshot(now + 1_600);
            Check(stalled.Stalled, "no new bytes for 1.6s marks the transfer as waiting for data");
            var silent = meter.Snapshot(now + 60_000);
            Near(0d, silent.BytesPerSecond, 0d, "long silence decays displayed speed to zero rather than leaving a stale number");
        });

        run("R82 telemetry speed: reconnect pauses the meter, restart clears baseline, same-millisecond chunks are not lost", () =>
        {
            long now = 50_000;
            var meter = new DownloadRateMeter(() => now);
            meter.Observe(100_000);
            now += 100;
            var moving = meter.Observe(200_000);
            Near(1_000_000d, moving.BytesPerSecond, 0.5d, "100 KB in 100ms = 1 MB/s decimal bytes");

            meter.Pause();
            var paused = meter.Snapshot(now);
            Check(!paused.HasRate && paused.BytesPerSecond == 0d && !paused.Stalled, "connection/retry/verification has no live rate to show");
            var afterReconnect = meter.Observe(200_000);
            Check(!afterReconnect.HasRate, "first bytes after reconnect establish a new baseline, old speed is not reused");
            now += 250;
            var resumed = meter.Observe(300_000);
            Near(400_000d, resumed.BytesPerSecond, 0.5d, "resumed speed is measured from new bytes only");

            // 从头重下时字节数变小：必须清掉旧基线，不能把负增量当速度。
            now += 250;
            var restart = meter.Observe(1_000);
            Check(!restart.HasRate && restart.BytesPerSecond == 0d, "restart from zero resets rate without negative values");
            now += 100;
            var accumulated = meter.Observe(50_000);
            Near(490_000d, accumulated.BytesPerSecond, 1d, "new transfer samples on its own timeline");

            // 同一毫秒多个 Progress 回调时先累计字节，等时钟前进后再按真实总增量计算。
            now += 100;
            var sameTickA = meter.Observe(120_000);
            var sameTickB = meter.Observe(190_000);
            Check(sameTickA.HasRate && sameTickB.HasRate, "same-tick samples keep the previous valid rate instead of dividing by zero");
            Check(!double.IsNaN(sameTickB.BytesPerSecond) && !double.IsInfinity(sameTickB.BytesPerSecond), "rate stays finite when callbacks share a timestamp");
            now += 100;
            var merged = meter.Observe(260_000);
            Check(merged.BytesPerSecond > 0d && !double.IsNaN(merged.BytesPerSecond), "merged bytes contribute to the next real interval");
        });

        run("R82 telemetry text: binary units and adaptive precision stay readable from B/s through MB/s", () =>
        {
            Equal("0 B/s", DownloadTelemetryText.Speed(0), "zero speed");
            Equal("0 B/s", DownloadTelemetryText.Speed(-5), "negative is never displayed");
            Equal("0 B/s", DownloadTelemetryText.Speed(double.NaN), "NaN is never displayed");
            Equal("0 B/s", DownloadTelemetryText.Speed(double.PositiveInfinity), "infinity is never displayed");
            Equal("512 B/s", DownloadTelemetryText.Speed(512), "sub-KiB uses whole bytes");
            Equal("1.5 KB/s", DownloadTelemetryText.Speed(1536), "small KB/s keeps one decimal");
            Equal("15 KB/s", DownloadTelemetryText.Speed(15 * 1024), "double-digit KB/s rounds cleanly");
            Equal("1.50 MB/s", DownloadTelemetryText.Speed(1.5 * 1024 * 1024), "MB/s keeps two decimals for live fluctuation");
            Equal("99.99 MB/s", DownloadTelemetryText.Speed(99.99 * 1024 * 1024), "near-hundred still shows decimals");
            Equal("150 MB/s", DownloadTelemetryText.Speed(150 * 1024 * 1024), "large speeds drop decimals to prevent layout jitter");
            Equal("0 B", DownloadTelemetryText.Size(0), "zero size");
            Equal("512 B", DownloadTelemetryText.Size(512), "byte size");
            Equal("512 KB", DownloadTelemetryText.Size(512 * 1024), "kilobyte size");
            Equal("37.2 MB", DownloadTelemetryText.Size((long)(37.2 * 1024 * 1024)), "megabyte size uses one decimal");
            Equal("1.00 GB", DownloadTelemetryText.Size(1024L * 1024 * 1024), "gigabyte size");
        });

        run("R82 telemetry ETA: derived only from remaining bytes and current smoothed rate with truthful unknown states", () =>
        {
            Equal("总大小待确认", DownloadTelemetryText.Eta(100, 0, 1_000_000), "unknown total has no fabricated ETA");
            Equal("即将完成", DownloadTelemetryText.Eta(100, 100, 0), "complete transfer needs no speed");
            Equal("计算中…", DownloadTelemetryText.Eta(100, 1000, 0), "no rate yet shows calculating");
            Equal("约 30 秒", DownloadTelemetryText.Eta(41_943_040, 104_857_600, 2 * 1024 * 1024), "60 MiB left at 2 MiB/s is 30 seconds");
            Equal("约 1 分 30 秒", DownloadTelemetryText.Eta(0, 90 * 1024 * 1024, 1024 * 1024), "minute boundary formats both parts");
            Equal("约 1 分 00 秒", DownloadTelemetryText.Eta(0, 60 * 1024 * 1024, 1024 * 1024), "exact minute formats cleanly");
            Equal("约 1 小时 1 分", DownloadTelemetryText.Eta(0, 3660L * 1024 * 1024, 1024 * 1024), "very slow transfers use hours and minutes");
            Equal("约 1 秒", DownloadTelemetryText.Eta(9, 10, 2), "sub-second remaining rounds up, never shows zero");
            Equal("超过 99 小时", DownloadTelemetryText.Eta(0, 100L * 1024 * 1024 * 1024, 1), "absurd ETA is capped instead of overflowing layout");
        });

        run("R82 telemetry UI: refreshed hierarchy surfaces live speed, ETA and phase without hiding weak-network notices", () =>
        {
            var root = FindRoot();
            var telemetry = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "Ui", "DownloadTelemetryView.cs"));
            var update = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "MainActivity.Update.cs"));
            var meter = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Core", "Updates", "DownloadTelemetry.cs"));
            Contains(telemetry, "public sealed class DownloadTelemetryView : LinearLayout", "dedicated telemetry card");
            Contains(telemetry, "TickIntervalMs = 250", "real-time telemetry refreshes at 4 Hz");
            Contains(telemetry, "UiKit.Gradient(Palette.Surface2, Palette.Surface3, 18f", "warm layered card surface in both themes");
            Contains(telemetry, "UiKit.Text(Context, \"0%\", 35f", "large percentage is the primary visual anchor");
            Contains(telemetry, "_percent.Typeface = UiKit.Serif(true);", "brand serif for the hero number");
            Contains(telemetry, "\"实时网速\", 10.5f", "explicit real-time speed label");
            Contains(telemetry, "DownloadTelemetryText.Speed(_lastSnapshot.BytesPerSecond)", "speed value comes from smoothed actual bytes");
            Contains(telemetry, "DownloadTelemetryText.Eta(_received, _total, _lastSnapshot.BytesPerSecond)", "ETA uses received/total and current real speed");
            Contains(telemetry, "\"预计剩余\"", "ETA is a first-class metric");
            Contains(telemetry, "BuildFactRow(\"已下载\"", "transferred bytes get a full-width readout row");
            Contains(telemetry, "BuildFactRow(\"预计剩余\"", "ETA gets the same aligned readout pattern");
            Contains(telemetry, "return got[..gotSpace] + \" / \" + all;", "same-unit progress is compact for narrow screens");
            Contains(telemetry, "_status.SetMinLines(2);", "two-line notice reserve prevents modal jumping during weak-network hints");
            Contains(telemetry, "_lastSnapshot = _meter.Observe(_received);", "progress callbacks feed the real-byte meter");
            Contains(telemetry, "_lastSnapshot = _meter.Snapshot(now);", "UI ticker decays speed when callbacks stop");
            Contains(telemetry, "_meter.Pause();", "reconnect and verification do not show stale speed");
            Contains(telemetry, "(_lastSnapshot.Stalled ? \"0 B/s\"", "stalled connection shows zero instead of a misleading residual rate");
            Contains(telemetry, "\"等待续传\", Palette.Warning", "automatic retry has its own warm status pill");
            Contains(telemetry, "下载完成（{DownloadTelemetryText.Size(_received)} / {DownloadTelemetryText.Size(_total)}），正在校验安装包…", "verification copy uses real sizes");
            Contains(telemetry, "if (!string.IsNullOrWhiteSpace(_notice))\n            statusText = _notice;", "engine notices remain verbatim");
            Contains(telemetry, "RemoveCallbacks(_tick);", "ticker is removed when the modal detaches");
            Contains(update, "telemetry = new DownloadTelemetryView(this);", "download modal uses telemetry card");
            Contains(update, "telemetry?.Update(p.Received, p.Total, p.Notice);", "modal passes only actual progress and notice");
            Contains(update, "断网或切换网络会自动续传", "reassurance copy remains visible");
            Contains(update, "iconRes: Resource.Drawable.ic_download", "download header uses the transfer icon");
            Contains(meter, "public sealed class DownloadRateMeter", "rate meter is pure and unit-testable");
            HasNot(telemetry, "UpdateDownloadAverage", "does not show whole-download average as real-time speed");
        });
    }
}
