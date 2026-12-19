using System.Text.Json;
using System.Text.RegularExpressions;
using CheckinHub.Core.Adapters;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace CheckinHub.App;

/// <summary>
/// 森空岛设备指纹（dId）提供器：在 WebView2 中打开 https://www.skland.com/，调用页面里的
/// window.SMSdk.getDeviceId() 获取真实设备指纹（形如 B 开头的字符串）。
/// 结果缓存在 data/skland-device.json，有效期 6 天；接口提示「设备信息无效」时会刷新重试。
/// </summary>
internal sealed class SklandDeviceIdProvider : IDeviceIdSource
{
    private static readonly TimeSpan Ttl = TimeSpan.FromDays(6);
    private static readonly Regex DeviceIdPattern = new(@"^B\S{20,}$", RegexOptions.Compiled);
    private const string Script =
        "(function(){try{if(window.SMSdk&&typeof window.SMSdk.getDeviceId==='function'){return String(window.SMSdk.getDeviceId()||'');}return '';}catch(e){return '';}})()";

    private readonly Control _owner;
    private readonly string _dataDirectory;
    private readonly string _cacheFile;
    private string? _cached;
    private DateTimeOffset _cachedAt;

    public SklandDeviceIdProvider(Control owner, string dataDirectory)
    {
        _owner = owner;
        _dataDirectory = dataDirectory;
        _cacheFile = Path.Combine(dataDirectory, "skland-device.json");
        LoadCache();
    }

    public void Invalidate()
    {
        _cached = null;
        _cachedAt = DateTimeOffset.MinValue;
        try
        {
            if (File.Exists(_cacheFile))
                File.Delete(_cacheFile);
        }
        catch
        {
            // 缓存删除失败不影响后续获取
        }
    }

    public async Task<string?> GetAsync(CancellationToken cancellationToken)
    {
        if (_cached != null && DateTimeOffset.UtcNow - _cachedAt < Ttl)
            return _cached;

        if (_owner.IsDisposed || !_owner.IsHandleCreated)
            return null;

        var id = await RunOnUiThreadAsync(cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrEmpty(id))
        {
            _cached = id;
            _cachedAt = DateTimeOffset.UtcNow;
            SaveCache();
        }

        return id;
    }

    private void LoadCache()
    {
        try
        {
            if (!File.Exists(_cacheFile))
                return;
            using var doc = JsonDocument.Parse(File.ReadAllText(_cacheFile));
            var id = doc.RootElement.TryGetProperty("id", out var idNode) ? idNode.GetString() : null;
            var at = doc.RootElement.TryGetProperty("at", out var atNode) && atNode.TryGetInt64(out var ms)
                ? DateTimeOffset.FromUnixTimeMilliseconds(ms)
                : DateTimeOffset.MinValue;
            if (!string.IsNullOrEmpty(id) && DeviceIdPattern.IsMatch(id) && DateTimeOffset.UtcNow - at < Ttl)
            {
                _cached = id;
                _cachedAt = at;
            }
        }
        catch
        {
            // 缓存损坏时忽略，重新获取
        }
    }

    private void SaveCache()
    {
        try
        {
            Directory.CreateDirectory(_dataDirectory);
            File.WriteAllText(_cacheFile, JsonSerializer.Serialize(new
            {
                id = _cached,
                at = _cachedAt.ToUnixTimeMilliseconds(),
            }));
        }
        catch
        {
            // 缓存写入失败不影响登录
        }
    }

    private Task<string?> RunOnUiThreadAsync(CancellationToken cancellationToken)
    {
        var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = cancellationToken.Register(() => tcs.TrySetCanceled(cancellationToken));
        try
        {
            _owner.BeginInvoke(new Action(async () =>
            {
                try
                {
                    var id = await FetchAsync(cancellationToken);
                    tcs.TrySetResult(id);
                }
                catch (OperationCanceledException)
                {
                    tcs.TrySetCanceled(cancellationToken);
                }
                catch (Exception ex)
                {
                    tcs.TrySetException(ex);
                }
            }));
        }
        catch (Exception ex)
        {
            tcs.TrySetException(ex);
        }

        return tcs.Task;
    }

    /// <summary>必须在 UI 线程执行：在屏幕外显示一个隐藏窗口承载 WebView2。</summary>
    private async Task<string?> FetchAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_dataDirectory);
        var userDataFolder = Path.Combine(_dataDirectory, "WebView2");
        Directory.CreateDirectory(userDataFolder);

        using var form = new HiddenHostForm
        {
            Text = "CheckinHub · 获取森空岛设备指纹",
            StartPosition = FormStartPosition.Manual,
            Location = new Point(-32000, -32000),
            Size = new Size(480, 360),
            ShowInTaskbar = false,
            FormBorderStyle = FormBorderStyle.None,
            MinimizeBox = false,
            MaximizeBox = false,
            ControlBox = false,
        };
        var web = new WebView2 { Dock = DockStyle.Fill };
        form.Controls.Add(web);
        form.Show();

        try
        {
            var env = await CoreWebView2Environment.CreateAsync(null, userDataFolder);
            await web.EnsureCoreWebView2Async(env);
            web.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            web.CoreWebView2.Settings.IsStatusBarEnabled = false;
            web.CoreWebView2.Navigate("https://www.skland.com/");

            var deadline = DateTime.UtcNow.AddSeconds(45);
            while (DateTime.UtcNow < deadline)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var raw = await web.CoreWebView2.ExecuteScriptAsync(Script);
                var id = Unquote(raw);
                if (DeviceIdPattern.IsMatch(id))
                    return id;
                await Task.Delay(500, cancellationToken);
            }

            return null;
        }
        finally
        {
            try
            {
                form.Close();
            }
            catch
            {
                // 关闭隐藏窗口失败忽略
            }
        }
    }

    private static string Unquote(string raw)
    {
        try
        {
            if (string.IsNullOrEmpty(raw) || raw == "null")
                return string.Empty;
            using var doc = JsonDocument.Parse(raw);
            return doc.RootElement.ValueKind == JsonValueKind.String
                ? doc.RootElement.GetString() ?? string.Empty
                : string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private sealed class HiddenHostForm : Form
    {
        protected override bool ShowWithoutActivation => true;
    }
}
