using System.Net;
using System.Net.Http.Headers;
using CheckinHub.Core.Updates;

namespace CheckinHub.Tests;

/// <summary>v3.15.01: 弱网/切网更新续传回归，使用离线脚本化 HTTP 响应模拟断流、忽略 Range、5xx 与坏断点。</summary>
internal static class Round81UpdateResumeTests
{
    private const string UpdateUrl = "https://updates.example.invalid/CheckinHub-3.15.01.apk";

    private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
    private static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what}: expected [{expected}], got [{actual}]");
    }
    private static void Contains(string haystack, string needle, string what)
        => Check(haystack.Contains(needle, StringComparison.Ordinal), what + " (missing: " + needle + ")");

    public static void Run(Action<string, Action> run)
    {
        run("R81 updater resume: mid-stream failure keeps bytes and continues with HTTP Range", () =>
        {
            var payload = Payload(200_000);
            var path = TempPart();
            try
            {
                var server = new ScriptedServer((request, _) =>
                {
                    var from = (int)(request.Headers.Range?.Ranges.FirstOrDefault()?.From ?? 0);
                    if (from == 0)
                        return Full(payload, served: 100_000, throwAfterServed: true);
                    return Partial(payload, from, payload.Length - 1, served: payload.Length - from);
                });
                using var client = new HttpClient(server);
                var progress = new List<ResumableDownloadProgress>();
                var delays = new List<TimeSpan>();
                var policy = FastPolicy() with { MaxConsecutiveFailures = 4 };
                var got = ResumableDownloader.DownloadToFileAsync(client, UpdateUrl, path, payload.Length,
                    p => progress.Add(p), CancellationToken.None, policy, (d, _) => { delays.Add(d); return Task.CompletedTask; })
                    .GetAwaiter().GetResult();

                Equal((long)payload.Length, got, "returned size");
                Check(File.ReadAllBytes(path).SequenceEqual(payload), "resumed bytes equal original payload");
                Equal(2, server.Requests.Count, "initial request plus one resume request");
                Equal<string?>(null, server.Requests[0].Range, "initial request has no Range");
                Equal("bytes=100000-", server.Requests[1].Range, "resume starts at exact persisted byte offset");
                Check(server.Requests.All(r => r.ConnectionClose), "each attempt asks for a fresh connection");
                Equal(1, delays.Count, "one retry delay");
                Check(progress.Any(p => p.Received == 100_000 && p.Notice.Contains("已保留", StringComparison.Ordinal) && p.Notice.Contains("自动续传", StringComparison.Ordinal)),
                    "partial progress announces automatic resume");
                Check(progress.Any(p => p.Received == payload.Length && p.Total == payload.Length && p.Notice.Contains("校验", StringComparison.Ordinal)),
                    "completed download reports verification stage");
            }
            finally { Cleanup(path); }
        });

        run("R81 updater resume: progress resets consecutive failures so repeated drops eventually finish", () =>
        {
            var payload = Payload(320_000);
            var path = TempPart();
            try
            {
                const int perAttempt = 70_000;
                var server = new ScriptedServer((request, _) =>
                {
                    var from = (int)(request.Headers.Range?.Ranges.FirstOrDefault()?.From ?? 0);
                    var served = Math.Min(perAttempt, payload.Length - from);
                    return from == 0
                        ? Full(payload, served: served, throwAfterServed: false)
                        : Partial(payload, from, payload.Length - 1, served: served);
                });
                using var client = new HttpClient(server);
                var delays = new List<TimeSpan>();
                var policy = FastPolicy() with { MaxConsecutiveFailures = 2 };
                var got = ResumableDownloader.DownloadToFileAsync(client, UpdateUrl, path, payload.Length,
                    null, CancellationToken.None, policy, (d, _) => { delays.Add(d); return Task.CompletedTask; })
                    .GetAwaiter().GetResult();

                Equal((long)payload.Length, got, "all data received");
                Check(File.ReadAllBytes(path).SequenceEqual(payload), "payload intact after repeated interruptions");
                Equal(5, server.Requests.Count, "five positive-progress attempts exceed two consecutive failures");
                Equal<string?>("bytes=70000-", server.Requests[1].Range, "second attempt resumes after first chunk");
                Equal<string?>("bytes=140000-", server.Requests[2].Range, "third attempt continues from last byte");
                Equal(4, delays.Count, "an interruption after progress still waits before retrying");
            }
            finally { Cleanup(path); }
        });

        run("R81 updater resume: server ignoring Range with 200 restarts cleanly instead of appending", () =>
        {
            var payload = Payload(150_000);
            var path = TempPart();
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, payload.AsSpan(0, 50_000).ToArray());
                var server = new ScriptedServer((_, _) => Full(payload));
                using var client = new HttpClient(server);
                var progress = new List<ResumableDownloadProgress>();
                var got = ResumableDownloader.DownloadToFileAsync(client, UpdateUrl, path, payload.Length,
                    p => progress.Add(p), CancellationToken.None, FastPolicy()).GetAwaiter().GetResult();

                Equal((long)payload.Length, got, "full response accepted from zero");
                Check(File.ReadAllBytes(path).SequenceEqual(payload), "server-ignored Range did not duplicate prefix bytes");
                Equal<string?>("bytes=50000-", server.Requests[0].Range, "existing partial was offered first");
                Check(progress.Any(p => p.Notice.Contains("不支持断点续传", StringComparison.Ordinal)),
                    "user is told restart is due to missing server Range support");
            }
            finally { Cleanup(path); }
        });

        run("R81 updater resume: transient 503 and Retry-After keep partial then resume with 206", () =>
        {
            var payload = Payload(150_000);
            var path = TempPart();
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, payload.AsSpan(0, 50_000).ToArray());
                var server = new ScriptedServer((request, count) =>
                {
                    if (count == 1)
                    {
                        var busy = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                        busy.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(2));
                        return busy;
                    }
                    var from = (int)(request.Headers.Range?.Ranges.FirstOrDefault()?.From ?? 0);
                    return Partial(payload, from, payload.Length - 1, served: payload.Length - from);
                });
                using var client = new HttpClient(server);
                var delays = new List<TimeSpan>();
                var progress = new List<ResumableDownloadProgress>();
                var policy = FastPolicy() with { InitialRetryDelay = TimeSpan.FromMilliseconds(100), MaxRetryDelay = TimeSpan.FromSeconds(5) };
                var got = ResumableDownloader.DownloadToFileAsync(client, UpdateUrl, path, payload.Length,
                    p => progress.Add(p), CancellationToken.None, policy, (d, _) => { delays.Add(d); return Task.CompletedTask; })
                    .GetAwaiter().GetResult();

                Equal((long)payload.Length, got, "download completed after transient server error");
                Check(File.ReadAllBytes(path).SequenceEqual(payload), "payload intact");
                Equal(1, delays.Count, "retried once after 503");
                Equal(TimeSpan.FromSeconds(2), delays[0], "Retry-After honored over shorter exponential delay");
                Equal<string?>("bytes=50000-", server.Requests[1].Range, "retry kept prior Range offset");
                Check(progress.Any(p => p.Notice.Contains("HTTP 503", StringComparison.Ordinal)), "503 reason is visible");
            }
            finally { Cleanup(path); }
        });

        run("R81 updater resume: exhausted retries throw resumable error, preserve exact partial bytes, cap attempts", () =>
        {
            var payload = Payload(150_000);
            var path = TempPart();
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var prefix = payload.AsSpan(0, 50_000).ToArray();
                File.WriteAllBytes(path, prefix);
                var server = new ScriptedServer((_, _) => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
                using var client = new HttpClient(server);
                var delays = new List<TimeSpan>();
                var policy = FastPolicy() with { MaxConsecutiveFailures = 3 };
                ResumableDownloadInterruptedException? interrupted = null;
                try
                {
                    ResumableDownloader.DownloadToFileAsync(client, UpdateUrl, path, payload.Length,
                        null, CancellationToken.None, policy, (d, _) => { delays.Add(d); return Task.CompletedTask; })
                        .GetAwaiter().GetResult();
                }
                catch (ResumableDownloadInterruptedException ex) { interrupted = ex; }

                Check(interrupted != null, "typed resumable interruption lets caller preserve partial");
                Equal(50_000L, interrupted!.Received, "reported retained bytes");
                Equal(150_000L, interrupted.Total, "reported official total");
                Check(interrupted.Message.Contains("已保留", StringComparison.Ordinal), "message explains retained progress");
                Equal(3, server.Requests.Count, "bounded automatic attempts");
                Equal(2, delays.Count, "no delay after final bounded failure");
                Check(File.ReadAllBytes(path).SequenceEqual(prefix), "partial file untouched on exhausted retries");
            }
            finally { Cleanup(path); }
        });

        run("R81 updater resume: 416 and malformed 206 are handled without corrupting bytes", () =>
        {
            var payload = Payload(120_000);
            var path = TempPart();
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, payload.AsSpan(0, 30_000).ToArray());
                var resetServer = new ScriptedServer((request, count) => count == 1
                    ? new HttpResponseMessage(HttpStatusCode.RequestedRangeNotSatisfiable)
                    : Full(payload));
                using (var client = new HttpClient(resetServer))
                {
                    var progress = new List<ResumableDownloadProgress>();
                    var got = ResumableDownloader.DownloadToFileAsync(client, UpdateUrl, path, payload.Length,
                        p => progress.Add(p), CancellationToken.None, FastPolicy()).GetAwaiter().GetResult();
                    Equal((long)payload.Length, got, "416 triggers fresh download");
                    Check(File.ReadAllBytes(path).SequenceEqual(payload), "fresh payload replaces rejected partial");
                    Equal(2, resetServer.Requests.Count, "416 then unconditional GET");
                    Equal<string?>(null, resetServer.Requests[1].Range, "restart does not send stale Range");
                    Check(progress.Any(p => p.Notice.Contains("断点已失效", StringComparison.Ordinal)), "restart explained to user");
                }

                var badPath = TempPart();
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(badPath)!);
                    var prefix = payload.AsSpan(0, 30_000).ToArray();
                    File.WriteAllBytes(badPath, prefix);
                    var badServer = new ScriptedServer((_, _) =>
                    {
                        var wrong = Partial(payload, 0, payload.Length - 1, served: payload.Length);
                        return wrong;
                    });
                    using var badClient = new HttpClient(badServer);
                    ResumableDownloadInterruptedException? rejected = null;
                    try
                    {
                        ResumableDownloader.DownloadToFileAsync(badClient, UpdateUrl, badPath, payload.Length,
                            null, CancellationToken.None, FastPolicy()).GetAwaiter().GetResult();
                    }
                    catch (ResumableDownloadInterruptedException ex) { rejected = ex; }
                    Check(rejected != null && rejected.Message.Contains("续传起点", StringComparison.Ordinal), "206 starting at wrong offset never accepted or written");
                    Equal(30_000L, rejected!.Received, "retained bytes reported for malformed 206");
                    Equal(4, badServer.Requests.Count, "malformed headers are retried as transient proxy faults");
                    Check(File.ReadAllBytes(badPath).SequenceEqual(prefix), "rejected range did not alter old partial; caller may preserve it");
                }
                finally { Cleanup(badPath); }

                var portalPath = TempPart();
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(portalPath)!);
                    var prefix = payload.AsSpan(0, 30_000).ToArray();
                    File.WriteAllBytes(portalPath, prefix);
                    var portalServer = new ScriptedServer((request, count) =>
                    {
                        if (count == 1)
                            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>Wi-Fi sign in</html>") };
                        var from = (int)(request.Headers.Range?.Ranges.FirstOrDefault()?.From ?? 0);
                        return Partial(payload, from, payload.Length - 1, served: payload.Length - from);
                    });
                    using var portalClient = new HttpClient(portalServer);
                    var notices = new List<ResumableDownloadProgress>();
                    var got = ResumableDownloader.DownloadToFileAsync(portalClient, UpdateUrl, portalPath, payload.Length,
                        p => notices.Add(p), CancellationToken.None, FastPolicy()).GetAwaiter().GetResult();
                    Equal((long)payload.Length, got, "download resumes after captive portal response");
                    Check(File.ReadAllBytes(portalPath).SequenceEqual(payload), "captive portal HTML did not overwrite or corrupt partial");
                    Equal(2, portalServer.Requests.Count, "portal page retried then range request succeeded");
                    Equal<string?>("bytes=30000-", portalServer.Requests[1].Range, "original partial offset still used after portal page");
                    Check(notices.Any(p => p.Notice.Contains("与官方清单", StringComparison.Ordinal) && p.Received == 30_000),
                        "portal size mismatch is reported as retryable while progress is retained");
                }
                finally { Cleanup(portalPath); }
            }
            finally { Cleanup(path); }
        });

        run("R81 updater resume: completed cache reuses without network; oversized cache is discarded", () =>
        {
            var payload = Payload(80_000);
            var path = TempPart();
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, payload);
                var server = new ScriptedServer((_, _) => throw new InvalidOperationException("no network expected"));
                using (var client = new HttpClient(server))
                {
                    var progress = new List<ResumableDownloadProgress>();
                    var got = ResumableDownloader.DownloadToFileAsync(client, UpdateUrl, path, payload.Length,
                        p => progress.Add(p), CancellationToken.None, FastPolicy()).GetAwaiter().GetResult();
                    Equal((long)payload.Length, got, "complete partial returned for hash verification");
                    Equal(0, server.Requests.Count, "complete partial did not touch network");
                    Check(progress.Single().Notice.Contains("完整下载缓存", StringComparison.Ordinal), "verification notice");
                }

                var tooBig = payload.Concat(new byte[] { 1, 2, 3, 4, 5 }).ToArray();
                File.WriteAllBytes(path, tooBig);
                var fresh = new ScriptedServer((_, _) => Full(payload));
                using (var client = new HttpClient(fresh))
                {
                    var got = ResumableDownloader.DownloadToFileAsync(client, UpdateUrl, path, payload.Length,
                        null, CancellationToken.None, FastPolicy()).GetAwaiter().GetResult();
                    Equal((long)payload.Length, got, "oversized stale partial discarded");
                    Check(File.ReadAllBytes(path).SequenceEqual(payload), "clean fresh download");
                    Equal<string?>(null, fresh.Requests[0].Range, "oversized partial was not offered as range");
                }
            }
            finally { Cleanup(path); }
        });

        run("R81 updater resume: user cancellation during retry wait propagates and keeps cache intact", () =>
        {
            var payload = Payload(100_000);
            var path = TempPart();
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var prefix = payload.AsSpan(0, 40_000).ToArray();
                File.WriteAllBytes(path, prefix);
                var server = new ScriptedServer((_, _) => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
                using var client = new HttpClient(server);
                using var cts = new CancellationTokenSource();
                var canceled = false;
                try
                {
                    ResumableDownloader.DownloadToFileAsync(client, UpdateUrl, path, payload.Length, null, cts.Token,
                        FastPolicy(), (_, _) => { cts.Cancel(); cts.Token.ThrowIfCancellationRequested(); return Task.CompletedTask; })
                        .GetAwaiter().GetResult();
                }
                catch (OperationCanceledException) { canceled = true; }
                Check(canceled, "explicit cancellation is not converted into an automatic retry");
                Check(File.ReadAllBytes(path).SequenceEqual(prefix), "core leaves partial for owner to decide cleanup");
                Equal(1, server.Requests.Count, "no request after user cancel");
            }
            finally { Cleanup(path); }
        });

        run("R81 updater wiring: root-fixed Android keeps infinite HttpClient timeout, dedicated retry status and partial cache rules", () =>
        {
            var root = FindRoot();
            var core = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Core", "Updates", "ResumableDownload.cs"));
            var updater = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "Platform", "AutoUpdater.cs"));
            var ui = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "MainActivity.Update.cs"));
            var telemetry = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "Ui", "DownloadTelemetryView.cs"));

            Contains(core, "request.Headers.Range = new RangeHeaderValue(offset, null)", "resume requests ask for exact byte offset");
            Contains(core, "request.Headers.ConnectionClose = true", "each retry bypasses stale switched-network pooled sockets");
            Contains(core, "output.SetLength(0)", "200 fallback truncates instead of appending");
            Contains(core, "if (status == 416 && offset > 0)", "stale range gets fresh start");
            Contains(core, "ResumableDownloadInterruptedException", "exhausted weak-network retry is distinguishable from corrupt package");
            Contains(core, "range.HasLength && range.Length != expectedSize", "206 total must match official manifest");
            Contains(core, "if (offset + read > expectedSize)", "oversized response cannot be appended and accepted");
            Contains(core, "consecutiveFailures = madeProgress ? 1 : consecutiveFailures + 1", "new bytes reset consecutive failure budget");

            Contains(updater, "Timeout = Timeout.InfiniteTimeSpan", "no blanket ten-minute transfer cutoff");
            Contains(updater, "PooledConnectionIdleTimeout = TimeSpan.FromSeconds(20)", "idle switched-network sockets dropped");
            Contains(updater, "ResumableDownloader.DownloadToFileAsync(DownloadHttp, asset.DownloadUrl, temp, total", "APK bytes downloaded through resumable engine");
            Contains(updater, "var hadPartial = File.Exists(temp) && new FileInfo(temp).Length > 0", "hash mismatch knows whether partial was reused");
            Contains(updater, "if (hadPartial && freshTry == 0)", "stale/mixed partial retried once from zero, fresh mismatch still rejected");
            Contains(updater, "isThisPartial = string.Equals(name, keepFileName + \".part\", StringComparison.Ordinal)", "cleanup preserves current version partial");
            Contains(updater, "LoadExpectedIntegrityAsync(info, timeout.Token)", "existing integrity test hook retained");
            var preserveCatch = updater.IndexOf("catch (ResumableDownloadInterruptedException ex)", StringComparison.Ordinal);
            var rethrow = updater.IndexOf("throw new InvalidOperationException(ex.Message, ex);", preserveCatch, StringComparison.Ordinal);
            Check(preserveCatch > 0 && rethrow > preserveCatch && !updater[preserveCatch..rethrow].Contains("TryDelete(temp)", StringComparison.Ordinal),
                "exhausted weak-network retry does not delete .part");
            var protocolCatch = updater.IndexOf("catch (InvalidOperationException)", preserveCatch, StringComparison.Ordinal);
            var protocolEnd = updater.IndexOf("catch (IOException ex)", protocolCatch, StringComparison.Ordinal);
            Check(protocolCatch > 0 && protocolEnd > protocolCatch && !updater[protocolCatch..protocolEnd].Contains("TryDelete(temp)", StringComparison.Ordinal),
                "server/proxy protocol anomaly before writing also keeps prior partial for retry");

            Contains(ui, "telemetry?.Update(p.Received, p.Total, p.Notice);", "UI forwards reconnect notices to telemetry");
            Contains(telemetry, "if (!string.IsNullOrWhiteSpace(_notice))\n            statusText = _notice;", "telemetry displays reconnect notices verbatim");
            Contains(ui, "断网或切换网络会自动续传", "download dialog explains automatic resume");
            Contains(ui, "retainedBytes > 0", "failure dialog reports retained progress for manual retry");
            Contains(ui, "var explicitCancel = false;", "cancel intent tracked separately from activity teardown");
            Contains(ui, "if (!modalClosed)", "dismissing an active download dialog is an explicit cancellation");
            Contains(ui, "if (explicitCancel)\n                TryDeleteFile(destination + \".part\");", "only explicit cancel deletes partial");
            Contains(ui, "if (ReferenceEquals(_downloadCts, cts) && !IsDestroyed)", "destroyed activity does not report a live cancellation UI");
            var downloadCall = ui.IndexOf("var verifiedIntegrity = await AutoUpdater.DownloadAsync", StringComparison.Ordinal);
            var cancelCatch = ui.IndexOf("catch (System.OperationCanceledException)", downloadCall, StringComparison.Ordinal);
            var errorCatch = ui.IndexOf("catch (Exception ex)", downloadCall, StringComparison.Ordinal);
            Check(cancelCatch > 0 && errorCatch > cancelCatch, "explicit cancel still separate from recoverable failure");
            var errorSection = ui[errorCatch..];
            Check(!errorSection[..errorSection.IndexOf("ShowMessageDialog", StringComparison.Ordinal)].Contains("TryDeleteFile(destination + \".part\")", StringComparison.Ordinal),
                "manual retry after recoverable failure keeps partial cache");
        });
    }

    private static ResumableDownloadPolicy FastPolicy() => new()
    {
        MaxConsecutiveFailures = 4,
        HeaderTimeout = TimeSpan.FromSeconds(2),
        ReadTimeout = TimeSpan.FromSeconds(2),
        InitialRetryDelay = TimeSpan.FromMilliseconds(10),
        MaxRetryDelay = TimeSpan.FromSeconds(1),
    };

    private static byte[] Payload(int length)
    {
        var data = new byte[length];
        for (var i = 0; i < data.Length; i++)
            data[i] = (byte)((i * 31 + 7) % 251);
        return data;
    }

    private static string TempPart()
    {
        var dir = Path.Combine(Path.GetTempPath(), "checkinhub-r81-" + Guid.NewGuid().ToString("N"));
        return Path.Combine(dir, "CheckinHub-3.15.01.apk.part");
    }

    private static void Cleanup(string path)
    {
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                Directory.Delete(dir, true);
        }
        catch { }
    }

    private static HttpResponseMessage Full(byte[] payload, int? served = null, bool throwAfterServed = false)
    {
        var content = new StreamContent(new FaultingReadStream(payload, 0, served ?? payload.Length, throwAfterServed));
        content.Headers.ContentLength = payload.Length;
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }

    private static HttpResponseMessage Partial(byte[] payload, int from, int to, int served)
    {
        var content = new StreamContent(new FaultingReadStream(payload, from, served, false));
        content.Headers.ContentRange = new ContentRangeHeaderValue(from, to, payload.Length);
        content.Headers.ContentLength = to - from + 1;
        return new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = content };
    }

    private sealed record SeenRequest(string? Range, bool ConnectionClose);

    private sealed class ScriptedServer : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, int, HttpResponseMessage> _responder;
        public List<SeenRequest> Requests { get; } = new();

        public ScriptedServer(Func<HttpRequestMessage, int, HttpResponseMessage> responder) => _responder = responder;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Requests.Add(new SeenRequest(request.Headers.Range?.ToString(), request.Headers.ConnectionClose == true));
            return Task.FromResult(_responder(request, Requests.Count));
        }
    }

    private sealed class FaultingReadStream : Stream
    {
        private readonly byte[] _data;
        private readonly int _start;
        private readonly int _limit;
        private readonly bool _throwAtLimit;
        private int _pos;

        public FaultingReadStream(byte[] data, int start, int serveCount, bool throwAtLimit)
        {
            _data = data;
            _start = start;
            _limit = Math.Min(data.Length, start + serveCount);
            _throwAtLimit = throwAtLimit;
            _pos = start;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => ReadCore(buffer.AsSpan(offset, count));
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(ReadCore(buffer.AsSpan(offset, count)));
        }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(ReadCore(buffer.Span));
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        private int ReadCore(Span<byte> buffer)
        {
            if (_pos >= _limit)
            {
                if (_throwAtLimit)
                    throw new IOException("simulated network switch reset the connection");
                return 0;
            }
            var count = Math.Min(buffer.Length, _limit - _pos);
            if (count <= 0)
                return 0;
            _data.AsSpan(_pos, count).CopyTo(buffer);
            _pos += count;
            return count;
        }
    }

    private static string FindRoot()
    {
        var root = AppContext.BaseDirectory;
        while (root.Length > 0 && !Directory.Exists(Path.Combine(root, "src", "CheckinHub.Core")))
        {
            var parent = Directory.GetParent(root);
            if (parent == null) break;
            root = parent.FullName;
        }
        if (root.Length == 0) throw new InvalidOperationException("repository root not found");
        return root;
    }
}
