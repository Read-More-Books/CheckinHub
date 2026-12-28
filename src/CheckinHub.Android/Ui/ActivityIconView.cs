using System.Security.Cryptography;
using System.Text;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using CheckinHub.Core.Net;

namespace CheckinHub.Android.Ui;

/// <summary>活动条目图标：圆角遮罩、CenterCrop；只有真实解码成功才显示并占位，无地址/加载失败时 Gone，不画占位色块。</summary>
public sealed class ActivityIconView : View
{
    // 低端机保护：内存缓存按条数与近似字节双重上限淘汰；解码按目标尺寸降采样；同时最多 3 路下载/解码。
    private const int MaxMemoryEntries = 48;
    private const long MaxMemoryBytes = 12 * 1024 * 1024;
    private const int DecodeTargetPx = 384;
    // 官方角色/光锥原始立绘可为 4–6 MiB；仍按目标尺寸降采样解码，内存有独立上限，磁盘/下载只放宽原始字节门槛。
    private const int MaxArtworkPayloadBytes = 8 * 1024 * 1024;
    private static readonly TimeSpan DiskDecodeBudget = TimeSpan.FromSeconds(12);
    private static readonly SemaphoreSlim LoadGate = new(3, 3);
    private static readonly object Sync = new();
    private static readonly Dictionary<string, (Bitmap Bitmap, LinkedListNode<string> Node)> Memory = new(StringComparer.Ordinal);
    private static readonly LinkedList<string> MemoryLru = new();
    private static long _memoryBytes;
    private static readonly Dictionary<string, Task<Bitmap?>> Inflight = new(StringComparer.Ordinal);
    private static readonly Dictionary<int, Bitmap> LocalIcons = new();
    private static string? _cacheRoot;

    private readonly Paint _paint = new(PaintFlags.AntiAlias | PaintFlags.FilterBitmap);
    private readonly Paint _borderPaint = new(PaintFlags.AntiAlias)
    {
        Color = Color.Argb(40, 255, 255, 255),
    };
    private readonly global::Android.Graphics.Path _clipPath = new();
    private readonly RectF _rect = new();
    private readonly Rect _src = new();
    private readonly Rect _dst = new();
    private Bitmap? _bitmap;
    private string _url = string.Empty;
    private int _generation;

    /// <summary>卡池大图可铺满给定的宽幅矩形；活动小图仍保持正方形等比。</summary>
    public bool FillBounds { get; set; }

    /// <summary>
    /// 当前是否已有真实可绘制的位图（内存/磁盘缓存或本地资源）。
    /// 卡池用它决定是否还要绘制底层游戏图标：透明 PNG 立绘不能透出游戏图标水印。
    /// </summary>
    public bool HasBitmap => _bitmap != null;

    /// <summary>真实图片加载成功/失败（在主线程通知）；失败时调用方可显示独立的兜底图标。</summary>
    public event Action<bool>? LoadStateChanged;

    public ActivityIconView(Context context, string? iconUrl, float sizeDp, int? localIconRes = null) : base(context)
    {
        LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(sizeDp), UiKit.Dp(sizeDp));
        Visibility = ViewStates.Gone;
        _borderPaint.StrokeWidth = Math.Max(1f, UiKit.Dpf(1.1f));
        if (_cacheRoot == null)
        {
            try
            {
                _cacheRoot = context.CacheDir?.AbsolutePath;
            }
            catch
            {
                _cacheRoot = null;
            }
        }

        if (localIconRes.HasValue)
        {
            _bitmap = LoadLocalIcon(context, localIconRes.Value);
            if (_bitmap != null)
                Visibility = ViewStates.Visible;
            Invalidate();
        }
        else
        {
            SetIcon(iconUrl);
        }
    }

    private void NotifyLoadState(bool loaded)
    {
        try { LoadStateChanged?.Invoke(loaded); }
        catch { /* 回调属于展示层，不能让图标缓存加载失败 */ }
    }

    private static Bitmap? LoadLocalIcon(Context context, int resId)
    {
        lock (Sync)
        {
            if (LocalIcons.TryGetValue(resId, out var cached))
                return cached;
        }

        try
        {
            var bitmap = BitmapFactory.DecodeResource(context.Resources, resId);
            if (bitmap != null)
            {
                lock (Sync)
                    LocalIcons[resId] = bitmap;
            }

            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    public void SetIcon(string? iconUrl)
    {
        _url = (iconUrl ?? string.Empty).Trim();
        _generation++;
        _bitmap = null;
        Visibility = ViewStates.Gone;
        if (_url.Length == 0)
        {
            NotifyLoadState(false);
            Invalidate();
            return;
        }

        var cacheKey = CacheKey(_url);
        lock (Sync)
        {
            if (Memory.TryGetValue(cacheKey, out var cached))
            {
                TouchLocked(cacheKey, cached.Node);
                _bitmap = cached.Bitmap;
                Visibility = ViewStates.Visible;
                NotifyLoadState(true);
                Invalidate();
                return;
            }
        }

        // 先尝试磁盘缓存，再异步走网络；不阻塞列表绘制。
        var generation = _generation;
        var url = _url;
        Invalidate();
        _ = LoadAsync(url, cacheKey, generation);
    }

    private async Task LoadAsync(string url, string cacheKey, int generation)
    {
        try
        {
            Task<Bitmap?> task;
            lock (Sync)
            {
                if (!Inflight.TryGetValue(cacheKey, out task!))
                {
                    task = LoadAndCacheAsync(url, cacheKey);
                    Inflight[cacheKey] = task;
                }
            }

            var bitmap = await task.ConfigureAwait(false);
            if (generation != _generation || !string.Equals(_url, url, StringComparison.Ordinal))
                return;
            if (bitmap != null)
                _bitmap = bitmap;
            Post(() =>
            {
                if (generation != _generation || !string.Equals(_url, url, StringComparison.Ordinal))
                    return;
                if (bitmap != null)
                {
                    Visibility = ViewStates.Visible;
                    Invalidate();
                    NotifyLoadState(true);
                }
                else
                {
                    // 加载失败保持 Gone，由调用方显示自己的兜底色块/图标。
                    NotifyLoadState(false);
                }
            });
        }
        catch
        {
            // 网络/解码失败：保持 Gone 并在主线程通知展示层回退，不抛到 UI 线程。
            Post(() =>
            {
                if (generation == _generation && string.Equals(_url, url, StringComparison.Ordinal))
                    NotifyLoadState(false);
            });
        }
    }

    private static async Task<Bitmap?> LoadAndCacheAsync(string url, string cacheKey)
    {
        try
        {
            var bitmap = await LoadOrFetchAsync(url, cacheKey).ConfigureAwait(false);
            if (bitmap != null)
                PutMemory(cacheKey, bitmap);
            return bitmap;
        }
        finally
        {
            lock (Sync)
                Inflight.Remove(cacheKey);
        }
    }

    private static async Task<Bitmap?> LoadOrFetchAsync(string url, string cacheKey)
    {
        // 磁盘读取、网络下载与解码全部放到后台线程，避免切回总览/刷新后卡在主线程。
        var bytes = await Task.Run(() => TryReadDisk(cacheKey)).ConfigureAwait(false);
        if (bytes == null || bytes.Length == 0)
        {
            await LoadGate.WaitAsync().ConfigureAwait(false);
            try
            {
                using var timeout = new CancellationTokenSource(DiskDecodeBudget);
                bytes = await HttpUtil.Client.GetByteArrayAsync(url, timeout.Token).ConfigureAwait(false);
                if (bytes != null && bytes.Length > 0 && bytes.Length <= MaxArtworkPayloadBytes)
                    await Task.Run(() => TryWriteDisk(cacheKey, bytes)).ConfigureAwait(false);
            }
            catch
            {
                bytes = null;
            }
            finally
            {
                LoadGate.Release();
            }
        }

        if (bytes == null || bytes.Length == 0)
            return null;
        return await Task.Run(() => DecodeBounded(bytes)).ConfigureAwait(false);
    }

    /// <summary>按目标显示尺寸降采样解码，避免低端机为 20dp 图标解码整张 4MB 原图导致内存峰值。</summary>
    private static Bitmap? DecodeBounded(byte[] bytes)
    {
        try
        {
            var bounds = new BitmapFactory.Options { InJustDecodeBounds = true };
            BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length, bounds);
            var sample = 1;
            if (bounds.OutWidth > 0 && bounds.OutHeight > 0)
            {
                while (bounds.OutWidth / (sample * 2) >= DecodeTargetPx
                       || bounds.OutHeight / (sample * 2) >= DecodeTargetPx)
                    sample *= 2;
            }

            var options = new BitmapFactory.Options { InSampleSize = sample };
            if (UiKit.LowEndDevice)
                options.InPreferredConfig = Bitmap.Config.Rgb565!;
            var bitmap = BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length, options);
            if (bitmap != null && bitmap.Width > DecodeTargetPx * 2 && bitmap.Height > DecodeTargetPx * 2)
            {
                // 极端超宽/超长图再兜底缩到目标尺寸，防止个别海报图内存过大。
                var scale = Math.Min((float)DecodeTargetPx / bitmap.Width, (float)DecodeTargetPx / bitmap.Height);
                var w = Math.Max(1, (int)(bitmap.Width * scale));
                var h = Math.Max(1, (int)(bitmap.Height * scale));
                var scaled = Bitmap.CreateScaledBitmap(bitmap, w, h, true);
                if (scaled != null && !ReferenceEquals(scaled, bitmap))
                {
                    bitmap.Recycle();
                    bitmap = scaled;
                }
            }

            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    private static void PutMemory(string cacheKey, Bitmap bitmap)
    {
        lock (Sync)
        {
            if (Memory.TryGetValue(cacheKey, out var existing))
            {
                _memoryBytes -= existing.Bitmap.ByteCount;
                MemoryLru.Remove(existing.Node);
                Memory.Remove(cacheKey);
            }

            Memory[cacheKey] = (bitmap, MemoryLru.AddLast(cacheKey));
            _memoryBytes += bitmap.ByteCount;
            TrimLocked(MaxMemoryEntries, MaxMemoryBytes);
        }
    }

    private static void TouchLocked(string cacheKey, LinkedListNode<string> node)
    {
        try
        {
            if (node.List == MemoryLru)
            {
                MemoryLru.Remove(node);
                MemoryLru.AddLast(node);
            }
        }
        catch
        {
            // 忽略
        }
    }

    private static void TrimLocked(int maxEntries, long maxBytes)
    {
        while (MemoryLru.First != null && (Memory.Count > maxEntries || _memoryBytes > maxBytes))
        {
            var oldest = MemoryLru.First;
            if (oldest == null)
                break;
            MemoryLru.RemoveFirst();
            if (Memory.TryGetValue(oldest.Value, out var entry))
            {
                _memoryBytes -= entry.Bitmap.ByteCount;
                Memory.Remove(oldest.Value);
            }
        }

        if (_memoryBytes < 0)
            _memoryBytes = 0;
    }

    /// <summary>系统内存压力回调：低压力淘汰一半缓存，高压力清空内存缓存（不再持有旧位图，让 GC 回收）。</summary>
    public static void TrimMemory(bool aggressive)
    {
        lock (Sync)
        {
            if (aggressive)
            {
                Memory.Clear();
                MemoryLru.Clear();
                _memoryBytes = 0;
                LocalIcons.Clear();
            }
            else
            {
                TrimLocked(MaxMemoryEntries / 2, MaxMemoryBytes / 2);
            }
        }
    }

    private static string CacheKey(string url)
    {
        var hash = SHA1.HashData(Encoding.UTF8.GetBytes(url));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static string? CacheFilePath(string cacheKey)
    {
        var root = _cacheRoot;
        if (string.IsNullOrEmpty(root))
            return null;
        try
        {
            var folder = System.IO.Path.Combine(root, "activity-icons");
            Directory.CreateDirectory(folder);
            return System.IO.Path.Combine(folder, cacheKey + ".img");
        }
        catch
        {
            return null;
        }
    }

    private static byte[]? TryReadDisk(string cacheKey)
    {
        var path = CacheFilePath(cacheKey);
        if (path == null || !File.Exists(path))
            return null;
        try
        {
            var info = new FileInfo(path);
            if (info.Length <= 0 || info.Length > MaxArtworkPayloadBytes)
                return null;
            return File.ReadAllBytes(path);
        }
        catch
        {
            return null;
        }
    }

    private static void TryWriteDisk(string cacheKey, byte[] bytes)
    {
        var path = CacheFilePath(cacheKey);
        if (path == null)
            return;
        try
        {
            File.WriteAllBytes(path, bytes);
        }
        catch
        {
            // 缓存写入失败不影响显示
        }
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        float s = Math.Min(Width, Height);
        float left = FillBounds ? 0f : (Width - s) / 2f;
        float top = FillBounds ? 0f : (Height - s) / 2f;
        float w = FillBounds ? Width : s;
        float h = FillBounds ? Height : s;
        float inset = s * 3f / 64f;
        float radius = s * 15f / 64f;
        _rect.Set(left + inset, top + inset, left + w - inset, top + h - inset);

        _clipPath.Reset();
        _clipPath.AddRoundRect(_rect, radius, radius, global::Android.Graphics.Path.Direction.Cw!);
        canvas.Save();
        canvas.ClipPath(_clipPath);

        var bitmap = _bitmap;
        if (bitmap == null)
        {
            canvas.Restore();
            return;
        }
        if (bitmap != null)
        {
            // CenterCrop：按比例居中裁切，不拉伸。
            var scale = Math.Max(_rect.Width() / bitmap.Width, _rect.Height() / bitmap.Height);
            var visibleW = _rect.Width() / scale;
            var visibleH = _rect.Height() / scale;
            var srcLeft = (int)((bitmap.Width - visibleW) / 2f);
            var srcTop = (int)((bitmap.Height - visibleH) / 2f);
            _src.Set(srcLeft, srcTop, srcLeft + (int)visibleW, srcTop + (int)visibleH);
            _dst.Set((int)_rect.Left, (int)_rect.Top, (int)_rect.Right, (int)_rect.Bottom);
            canvas.DrawBitmap(bitmap, _src, _dst, _paint);
        }
        canvas.Restore();
        canvas.DrawRoundRect(_rect, radius, radius, _borderPaint);
    }
}
