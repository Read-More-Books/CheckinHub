using System.Buffers;
using System.Net;
using System.Net.Http.Headers;

namespace CheckinHub.Core.Updates;

/// <summary>一次可恢复下载的进度；Notice 非空时表示正在等待续传，界面应直接显示这条状态。</summary>
public sealed record ResumableDownloadProgress(long Received, long Total, string Notice = "");

/// <summary>弱网重试参数。每次真正收到新字节都会重新计算连续失败次数，避免大包多点丢包时被总次数误杀。</summary>
public sealed record ResumableDownloadPolicy
{
    public int MaxConsecutiveFailures { get; init; } = 8;
    public TimeSpan HeaderTimeout { get; init; } = TimeSpan.FromSeconds(20);
    public TimeSpan ReadTimeout { get; init; } = TimeSpan.FromSeconds(30);
    public TimeSpan InitialRetryDelay { get; init; } = TimeSpan.FromSeconds(1);
    public TimeSpan MaxRetryDelay { get; init; } = TimeSpan.FromSeconds(12);

    public TimeSpan DelayFor(int consecutiveFailures, TimeSpan? retryAfter = null)
    {
        var failures = Math.Max(1, consecutiveFailures);
        var cap = Math.Max(0, MaxRetryDelay.TotalMilliseconds);
        var initial = Math.Max(0, InitialRetryDelay.TotalMilliseconds);
        var exponent = Math.Min(failures - 1, 20);
        var delay = Math.Min(cap, initial * Math.Pow(2, exponent));
        if (retryAfter is { } hinted)
            delay = Math.Max(delay, Math.Min(cap, Math.Max(0, hinted.TotalMilliseconds)));
        return TimeSpan.FromMilliseconds(delay);
    }

    internal void EnsureValid()
    {
        if (MaxConsecutiveFailures < 1)
            throw new ArgumentOutOfRangeException(nameof(MaxConsecutiveFailures), "至少允许一次下载尝试");
        if (HeaderTimeout <= TimeSpan.Zero || ReadTimeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(HeaderTimeout), "连接与读取超时必须大于零");
        if (InitialRetryDelay < TimeSpan.Zero || MaxRetryDelay < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(InitialRetryDelay), "重试等待不能为负数");
    }
}

/// <summary>连续弱网失败后保留断点；区别于协议/校验失败，调用方不得删除 .part。</summary>
public sealed class ResumableDownloadInterruptedException : Exception
{
    public long Received { get; }
    public long Total { get; }

    public ResumableDownloadInterruptedException(string message, long received, long total, Exception? innerException = null)
        : base(message, innerException)
    {
        Received = received;
        Total = total;
    }
}

/// <summary>
/// v3.15.01: 可恢复下载。已落盘的 .part 与官方清单大小一起决定 Range 起点；连接被切换网络切断、
/// 读取超时、服务端 5xx/429 或提前 EOF 时保留已写字节并自动从断点重试。服务端忽略 Range 返回 200 时
/// 如实从头写；最终字节数与 SHA-256 仍由调用方强制核对，不信任服务器标注。
/// </summary>
public static class ResumableDownloader
{
    private const int BufferSize = 64 * 1024;

    public static async Task<long> DownloadToFileAsync(
        HttpClient client,
        string url,
        string partPath,
        long expectedSize,
        Action<ResumableDownloadProgress>? progress,
        CancellationToken cancellationToken,
        ResumableDownloadPolicy? policy = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        if (expectedSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(expectedSize), "官方清单大小必须大于零");
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException("下载地址不是受信任的 HTTPS 地址，已停止更新");
        if (string.IsNullOrWhiteSpace(partPath))
            throw new ArgumentException("断点文件路径不能为空", nameof(partPath));
        policy ??= new ResumableDownloadPolicy();
        policy.EnsureValid();
        delay ??= Task.Delay;

        var directory = Path.GetDirectoryName(Path.GetFullPath(partPath));
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        if (Directory.Exists(partPath))
            throw new IOException("下载缓存路径被目录占用");

        long offset = 0;
        if (File.Exists(partPath))
        {
            offset = new FileInfo(partPath).Length;
            if (offset > expectedSize)
            {
                TryDelete(partPath);
                offset = 0;
            }
        }
        if (offset == expectedSize)
        {
            progress?.Invoke(new ResumableDownloadProgress(offset, expectedSize, "已找到完整下载缓存，正在校验安装包…"));
            return expectedSize;
        }

        progress?.Invoke(new ResumableDownloadProgress(offset, expectedSize,
            offset > 0 ? $"发现已下载 {FormatMb(offset)}，将从 {offset * 100 / expectedSize}% 继续下载…" : "正在连接下载服务器…"));

        var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        var consecutiveFailures = 0;
        var lastPercent = -1;
        var lastReportTick = Environment.TickCount64;
        Exception? lastError = null;
        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var madeProgress = false;
                var immediateContinue = false;
                var failureReason = string.Empty;
                Exception? failureCause = null;
                TimeSpan? retryAfter = null;
                HttpResponseMessage? response = null;

                using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                attempt.CancelAfter(policy.HeaderTimeout);
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                // 切网后旧连接可能仍停留在连接池里；每次（含重试）都用新连接，避免反复复用已失效的无线/蜂窝通路。
                request.Headers.ConnectionClose = true;
                if (offset > 0)
                    request.Headers.Range = new RangeHeaderValue(offset, null);
                try
                {
                    response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, attempt.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    failureReason = "连接下载服务器超时";
                }
                catch (HttpRequestException ex)
                {
                    failureReason = "无法连接下载服务器";
                    failureCause = ex;
                }
                catch (IOException ex)
                {
                    failureReason = "连接下载服务器时网络中断";
                    failureCause = ex;
                }

                if (response is not null)
                {
                    using (response)
                    {
                        var status = (int)response.StatusCode;
                        if (status == 416 && offset > 0)
                        {
                            // 旧断点已不被服务器接受（或文件在外部被改写）：丢弃它，下一次从零请求，不把 416 当致命错误。
                            TryDelete(partPath);
                            offset = 0;
                            consecutiveFailures = 0;
                            progress?.Invoke(new ResumableDownloadProgress(0, expectedSize, "原断点已失效，正在从头重新下载…"));
                            immediateContinue = true;
                        }
                        else if (IsTransientStatus(status))
                        {
                            failureReason = $"下载服务器暂时不可用（HTTP {status}）";
                            retryAfter = ReadRetryAfter(response);
                        }
                        else if (status == 404)
                        {
                            throw new InvalidOperationException("下载失败：Release 中的 APK 资产不存在（HTTP 404）");
                        }
                        else if (status != 200 && status != 206)
                        {
                            throw new InvalidOperationException($"下载失败（HTTP {status}）");
                        }
                        else
                        {
                            var declared = response.Content.Headers.ContentLength;
                            long writeOffset = 0;
                            long segmentEnd = expectedSize;
                            string? responseProblem = null;
                            if (status == 206)
                            {
                                var range = response.Content.Headers.ContentRange;
                                if (range is null || !range.HasRange || range.From is not { } from || range.To is not { } to
                                    || !string.Equals(range.Unit, "bytes", StringComparison.OrdinalIgnoreCase))
                                    responseProblem = "下载服务器返回了无效的续传范围";
                                else if (from != offset || to < from || to >= expectedSize)
                                    responseProblem = "下载服务器返回的续传起点与已下载断点不一致";
                                else if (range.HasLength && range.Length != expectedSize)
                                    responseProblem = "下载服务器返回的分段总大小与官方清单不一致";
                                else if (declared is { } chunkLength && chunkLength != to - from + 1)
                                    responseProblem = "下载服务器标注的分段大小与实际范围不一致";
                                else
                                {
                                    writeOffset = offset;
                                    segmentEnd = to + 1;
                                }
                            }
                            else
                            {
                                if (declared is { } fullLength && fullLength != expectedSize)
                                {
                                    // 公共 Wi-Fi 登录门户/透明代理可能以 200 返回自己的网页；先当可重试的服务器异常，保留旧断点。
                                    responseProblem = $"服务器标注的安装包大小（{fullLength} 字节）与官方清单（{expectedSize} 字节）不一致";
                                }
                                else if (offset > 0)
                                {
                                    // 服务器忽略了 Range 而返回整包；不能把整包接在旧断点后面，必须清空后从头写。
                                    offset = 0;
                                    lastPercent = -1;
                                    progress?.Invoke(new ResumableDownloadProgress(0, expectedSize, "下载服务器不支持断点续传，正在从头继续下载…"));
                                }
                            }

                            if (responseProblem is not null)
                            {
                                // 没有写入任何新字节：异常响应不能污染已有断点，按弱网/代理故障进入同一重试与退避流程。
                                failureReason = responseProblem;
                            }
                            else
                            {
                            attempt.CancelAfter(policy.ReadTimeout);
                            Stream? input = null;
                            try
                            {
                                input = await response.Content.ReadAsStreamAsync(attempt.Token).ConfigureAwait(false);
                            }
                            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                            {
                                failureReason = "读取下载数据超时";
                            }
                            catch (HttpRequestException ex)
                            {
                                failureReason = "下载连接中断";
                                failureCause = ex;
                            }
                            catch (IOException ex)
                            {
                                failureReason = "下载连接中断";
                                failureCause = ex;
                            }

                            if (input is not null)
                            {
                                await using (input.ConfigureAwait(false))
                                {
                                    await using var output = new FileStream(partPath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None,
                                        BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
                                    if (writeOffset == 0)
                                    {
                                        output.SetLength(0);
                                    }
                                    else
                                    {
                                        if (output.Length < writeOffset)
                                            throw new IOException("下载断点文件在传输期间被截短，无法继续写入");
                                        output.SetLength(writeOffset);
                                    }
                                    output.Seek(writeOffset, SeekOrigin.Begin);

                                    while (offset < segmentEnd)
                                    {
                                        attempt.CancelAfter(policy.ReadTimeout);
                                        var want = (int)Math.Min(BufferSize, segmentEnd - offset);
                                        int read;
                                        try
                                        {
                                            read = await input.ReadAsync(buffer.AsMemory(0, want), attempt.Token).ConfigureAwait(false);
                                        }
                                        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                                        {
                                            failureReason = "接收下载数据超时";
                                            break;
                                        }
                                        catch (HttpRequestException ex)
                                        {
                                            failureReason = "下载连接中断";
                                            failureCause = ex;
                                            break;
                                        }
                                        catch (IOException ex)
                                        {
                                            failureReason = "下载连接中断";
                                            failureCause = ex;
                                            break;
                                        }
                                        if (read <= 0)
                                        {
                                            failureReason = "下载连接提前结束";
                                            break;
                                        }
                                        if (offset + read > expectedSize)
                                            throw new InvalidOperationException("下载内容超过官方清单大小，安装包可能不是预期的版本，已停止");
                                        await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                                        offset += read;
                                        madeProgress = true;
                                        var percent = (int)Math.Min(100, offset * 100 / expectedSize);
                                        var nowTick = Environment.TickCount64;
                                        if (percent != lastPercent || nowTick - lastReportTick >= 250)
                                        {
                                            lastPercent = percent;
                                            lastReportTick = nowTick;
                                            progress?.Invoke(new ResumableDownloadProgress(offset, expectedSize));
                                        }
                                    }
                                    await output.FlushAsync(cancellationToken).ConfigureAwait(false);
                                }
                            }

                            if (failureReason.Length == 0)
                            {
                                if (offset >= expectedSize)
                                {
                                    progress?.Invoke(new ResumableDownloadProgress(expectedSize, expectedSize, "下载完成，正在校验安装包…"));
                                    return expectedSize;
                                }
                                if (offset >= segmentEnd)
                                {
                                    // 正常的短分段 206（服务器只给当前一段）且已到本段末尾，立即请求下一段，不消耗故障重试次数。
                                    consecutiveFailures = 0;
                                    immediateContinue = true;
                                }
                            }
                            }
                        }
                    }
                }

                if (immediateContinue)
                    continue;
                if (failureReason.Length == 0)
                    failureReason = "下载连接中断";

                lastError = failureCause;
                // 收到新字节说明当前网络仍可前进：把连续失败从头计，不能因总丢包次数超过上限而丢掉几十 MB 的进度。
                consecutiveFailures = madeProgress ? 1 : consecutiveFailures + 1;
                if (consecutiveFailures >= policy.MaxConsecutiveFailures)
                {
                    throw new ResumableDownloadInterruptedException(
                        $"下载多次中断（{failureReason}）。已保留 {FormatMb(offset)} / {FormatMb(expectedSize)}，网络恢复后点击重试将从断点继续。",
                        offset, expectedSize, lastError);
                }

                var wait = policy.DelayFor(consecutiveFailures, retryAfter);
                var countdown = wait.TotalSeconds >= 1
                    ? $"{(int)Math.Ceiling(wait.TotalSeconds)} 秒"
                    : $"{Math.Max(1, (int)Math.Ceiling(wait.TotalMilliseconds))} 毫秒";
                progress?.Invoke(new ResumableDownloadProgress(offset, expectedSize,
                    $"{failureReason}，已保留 {FormatMb(offset)}，{countdown}后自动续传（第 {consecutiveFailures}/{policy.MaxConsecutiveFailures} 次）…"));
                await delay(wait, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static bool IsTransientStatus(int status)
        => status == 408 || status == 425 || status == 429 || (status >= 500 && status <= 599);

    private static TimeSpan? ReadRetryAfter(HttpResponseMessage response)
    {
        var retryAfter = response.Headers.RetryAfter;
        if (retryAfter?.Delta is { } delta && delta > TimeSpan.Zero)
            return delta;
        if (retryAfter?.Date is { } date)
        {
            var until = date - DateTimeOffset.UtcNow;
            if (until > TimeSpan.Zero)
                return until;
        }
        return null;
    }

    private static string FormatMb(long bytes) => $"{bytes / 1024d / 1024d:F1} MB";

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // 服务器要求重下但旧文件暂时删不掉时，后续写入仍会以官方清单大小与最终哈希为安全边界。
        }
    }
}
