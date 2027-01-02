using System.Globalization;

namespace CheckinHub.Core.Updates;

/// <summary>一次实时网速采样。BytesPerSecond 是随空闲时间衰减的平滑值，不是整次下载的平均速度。</summary>
public readonly record struct DownloadRateSnapshot(double BytesPerSecond, bool HasRate, bool Stalled, double IdleSeconds);

/// <summary>
/// 更新下载的实时速率仪。只吃“已经落盘的字节数”，时钟可注入以便离线验证；
/// 速度取相邻采样间的瞬时速率再做指数平滑，超过 750ms 无新字节时逐步衰减，1.6 秒无进展标为等待数据。
/// 它不参与完整性、超时或重试判断，只负责把真实吞吐量转成可读的实时遥测。
/// </summary>
public sealed class DownloadRateMeter
{
    private const double SmoothingSeconds = 0.8d;
    private const double DecaySeconds = 0.75d;
    private const double StallSeconds = 1.6d;

    private readonly Func<long> _clockMs;
    private long _lastBytes;
    private long _lastSampleMs;
    private long _lastByteMs;
    private bool _hasSample;
    private bool _hasRate;
    private double _smoothedBps;

    public DownloadRateMeter(Func<long>? clockMs = null)
    {
        _clockMs = clockMs ?? (() => Environment.TickCount64);
    }

    /// <summary>进入连接、等待重连或校验阶段：没有字节在传输，不能沿用上一段速度。</summary>
    public void Pause()
    {
        _lastBytes = 0;
        _lastSampleMs = 0;
        _lastByteMs = 0;
        _hasSample = false;
        _hasRate = false;
        _smoothedBps = 0d;
    }

    /// <summary>收到一次真实进度时调用；同一字节数重复上报不推进采样窗口。</summary>
    public DownloadRateSnapshot Observe(long receivedBytes)
    {
        var now = _clockMs();
        var received = Math.Max(0, receivedBytes);
        if (!_hasSample || received < _lastBytes || now < _lastSampleMs)
        {
            _hasSample = true;
            _hasRate = false;
            _lastBytes = received;
            _lastSampleMs = now;
            _lastByteMs = now;
            _smoothedBps = 0d;
            return SnapshotAt(now);
        }
        if (received == _lastBytes)
            return SnapshotAt(now);

        var deltaSeconds = (now - _lastSampleMs) / 1000d;
        if (deltaSeconds <= 0d)
        {
            // 同一毫秒内到达多个块：先累计字节，下一 tick 用合并后的真实增量算速率。
            _lastBytes = received;
            return SnapshotAt(now);
        }

        var instantBps = (received - _lastBytes) / deltaSeconds;
        if (!_hasRate)
        {
            _smoothedBps = instantBps;
            _hasRate = true;
        }
        else
        {
            var alpha = 1d - Math.Exp(-deltaSeconds / SmoothingSeconds);
            _smoothedBps += alpha * (instantBps - _smoothedBps);
        }
        _lastBytes = received;
        _lastSampleMs = now;
        _lastByteMs = now;
        return SnapshotAt(now);
    }

    /// <summary>界面定时刷新用：不推进采样窗口，只按距离最后一次收到字节的时间衰减显示速度。</summary>
    public DownloadRateSnapshot Snapshot(long nowMs) => SnapshotAt(nowMs);

    private DownloadRateSnapshot SnapshotAt(long nowMs)
    {
        if (!_hasRate)
            return new DownloadRateSnapshot(0d, false, false, 0d);
        var idleSeconds = Math.Max(0d, (nowMs - _lastByteMs) / 1000d);
        var bps = _smoothedBps * Math.Exp(-idleSeconds / DecaySeconds);
        if (bps < 1d)
            bps = 0d;
        return new DownloadRateSnapshot(bps, true, idleSeconds >= StallSeconds, idleSeconds);
    }
}

/// <summary>下载遥测的统一文本格式，固定小数点并使用二进制单位，和更新包大小口径一致。</summary>
public static class DownloadTelemetryText
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string Speed(double bytesPerSecond)
    {
        if (double.IsNaN(bytesPerSecond) || double.IsInfinity(bytesPerSecond) || bytesPerSecond <= 0d)
            return "0 B/s";
        if (bytesPerSecond >= 1024d * 1024d)
        {
            var mb = bytesPerSecond / (1024d * 1024d);
            return mb.ToString(mb >= 100d ? "0" : "0.00", Inv) + " MB/s";
        }
        if (bytesPerSecond >= 1024d)
        {
            var kb = bytesPerSecond / 1024d;
            return kb.ToString(kb >= 10d ? "0" : "0.0", Inv) + " KB/s";
        }
        return Math.Max(1d, Math.Floor(bytesPerSecond)).ToString("0", Inv) + " B/s";
    }

    public static string Size(long bytes)
    {
        var value = Math.Max(0L, bytes);
        if (value < 1024L)
            return value.ToString(Inv) + " B";
        if (value < 1024L * 1024L)
            return (value / 1024d).ToString("0", Inv) + " KB";
        if (value < 1024L * 1024L * 1024L)
            return (value / (1024d * 1024d)).ToString("0.0", Inv) + " MB";
        return (value / (1024d * 1024d * 1024d)).ToString("0.00", Inv) + " GB";
    }

    public static string Eta(long receivedBytes, long totalBytes, double bytesPerSecond)
    {
        if (totalBytes <= 0)
            return "总大小待确认";
        if (receivedBytes >= totalBytes)
            return "即将完成";
        if (double.IsNaN(bytesPerSecond) || double.IsInfinity(bytesPerSecond) || bytesPerSecond <= 0d)
            return "计算中…";
        var seconds = (totalBytes - Math.Max(0L, receivedBytes)) / bytesPerSecond;
        if (double.IsInfinity(seconds) || seconds >= 100d * 3600d)
            return "超过 99 小时";
        var rounded = Math.Max(1L, (long)Math.Ceiling(seconds));
        if (rounded < 60L)
            return "约 " + rounded.ToString(Inv) + " 秒";
        if (rounded < 3600L)
        {
            var minutes = rounded / 60L;
            var secs = rounded % 60L;
            return "约 " + minutes.ToString(Inv) + " 分 " + secs.ToString("00", Inv) + " 秒";
        }
        var hours = rounded / 3600L;
        var mins = (rounded % 3600L) / 60L;
        return "约 " + hours.ToString(Inv) + " 小时 " + mins.ToString(Inv) + " 分";
    }
}
