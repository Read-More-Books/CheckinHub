using System.Security.Cryptography;
using System.Text;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using CheckinHub.Core.Net;

namespace CheckinHub.Android.Ui;

/// <summary>活动条目图标：固定尺寸、圆角遮罩、CenterCrop；官方图优先，加载失败/无地址用统一占位。</summary>
public sealed class ActivityIconView : View
{
    private static readonly Dictionary<string, Bitmap?> Memory = new(StringComparer.Ordinal);
    private static readonly HashSet<string> Loading = new(StringComparer.Ordinal);
    private static readonly object Sync = new();

    private readonly Paint _paint = new(PaintFlags.AntiAlias | PaintFlags.FilterBitmap);
    private readonly Paint _placeholderBg = new(PaintFlags.AntiAlias);
    private readonly Drawable? _placeholderIcon;
    private Bitmap? _bitmap;
    private string _url = string.Empty;
    private int _generation;

    public ActivityIconView(Context context, string? iconUrl, float sizeDp) : base(context)
    {
        LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(sizeDp), UiKit.Dp(sizeDp));
        _placeholderBg.Color = Palette.InkAlpha(10);
        _placeholderIcon = context.GetDrawable(Resource.Drawable.ic_calendar_check);
        _placeholderIcon?.SetTint(Palette.Text3);
        SetIcon(iconUrl);
    }

    public void SetIcon(string? iconUrl)
    {
        _url = (iconUrl ?? string.Empty).Trim();
        _generation++;
        _bitmap = null;
        if (_url.Length == 0)
        {
            Invalidate();
            return;
        }

        var cacheKey = CacheKey(_url);
        lock (Sync)
        {
            if (Memory.TryGetValue(cacheKey, out var cached))
            {
                _bitmap = cached;
                Invalidate();
                return;
            }
        }

        // 先尝试磁盘缓存，再异步走网络；不阻塞列表绘制。
        var generation = _generation;
        Invalidate();
        _ = LoadAsync(_url, cacheKey, generation);
    }

    private async Task LoadAsync(string url, string cacheKey, int generation)
    {
        try
        {
            // 磁盘读取与解码都放到后台线程，避免切回总览时在 UI 线程读文件/解码图片。
            var bytes = await Task.Run(() => TryReadDisk(cacheKey)).ConfigureAwait(false);
            if (bytes == null)
            {
                lock (Sync)
                {
                    if (!Loading.Add(cacheKey))
                        return;
                }

                try
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
                    bytes = await HttpUtil.Client.GetByteArrayAsync(url, timeout.Token).ConfigureAwait(false);
                    if (bytes != null && bytes.Length > 0 && bytes.Length <= 4 * 1024 * 1024)
                        TryWriteDisk(cacheKey, bytes);
                }
                finally
                {
                    lock (Sync)
                        Loading.Remove(cacheKey);
                }
            }

            if (bytes == null || bytes.Length == 0)
                return;
            var bitmap = BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length);
            lock (Sync)
                Memory[cacheKey] = bitmap;
            if (bitmap == null)
                return;

            if (generation != _generation || !string.Equals(_url, url, StringComparison.Ordinal))
                return;
            _bitmap = bitmap;
            PostInvalidate();
        }
        catch
        {
            // 网络失败保持占位图，不抛到 UI 线程
        }
    }

    private static string CacheKey(string url)
    {
        var hash = SHA1.HashData(Encoding.UTF8.GetBytes(url));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private string? CacheFilePath(string cacheKey)
    {
        var dir = Context.CacheDir?.AbsolutePath;
        if (string.IsNullOrEmpty(dir))
            return null;
        try
        {
            var folder = System.IO.Path.Combine(dir, "activity-icons");
            Directory.CreateDirectory(folder);
            return System.IO.Path.Combine(folder, cacheKey + ".img");
        }
        catch
        {
            return null;
        }
    }

    private byte[]? TryReadDisk(string cacheKey)
    {
        var path = CacheFilePath(cacheKey);
        if (path == null || !File.Exists(path))
            return null;
        try
        {
            var info = new FileInfo(path);
            if (info.Length <= 0 || info.Length > 4 * 1024 * 1024)
                return null;
            return File.ReadAllBytes(path);
        }
        catch
        {
            return null;
        }
    }

    private void TryWriteDisk(string cacheKey, byte[] bytes)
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
        float left = (Width - s) / 2f;
        float top = (Height - s) / 2f;
        float inset = s * 3f / 64f;
        float radius = s * 15f / 64f;
        var rect = new RectF(left + inset, top + inset, left + s - inset, top + s - inset);

        using var path = new global::Android.Graphics.Path();
        path.AddRoundRect(rect, radius, radius, global::Android.Graphics.Path.Direction.Cw!);
        canvas.Save();
        canvas.ClipPath(path);

        var bitmap = _bitmap;
        if (bitmap != null)
        {
            // CenterCrop：按比例居中裁切，不拉伸。
            var scale = Math.Max(rect.Width() / bitmap.Width, rect.Height() / bitmap.Height);
            var visibleW = rect.Width() / scale;
            var visibleH = rect.Height() / scale;
            var srcLeft = (int)((bitmap.Width - visibleW) / 2f);
            var srcTop = (int)((bitmap.Height - visibleH) / 2f);
            var src = new Rect(srcLeft, srcTop, srcLeft + (int)visibleW, srcTop + (int)visibleH);
            var dst = new Rect((int)rect.Left, (int)rect.Top, (int)rect.Right, (int)rect.Bottom);
            canvas.DrawBitmap(bitmap, src, dst, _paint);
        }
        else
        {
            canvas.DrawRect(rect, _placeholderBg);
            if (_placeholderIcon != null)
            {
                var iconSize = rect.Width() * 0.56f;
                var cx = rect.CenterX();
                var cy = rect.CenterY();
                _placeholderIcon.SetBounds(
                    (int)(cx - iconSize / 2f), (int)(cy - iconSize / 2f),
                    (int)(cx + iconSize / 2f), (int)(cy + iconSize / 2f));
                _placeholderIcon.Draw(canvas);
            }
        }

        canvas.Restore();

        using var border = new Paint(PaintFlags.AntiAlias);
        border.SetStyle(Paint.Style.Stroke);
        border.StrokeWidth = Math.Max(1f, UiKit.Dpf(1.1f));
        border.Color = Color.Argb(40, 255, 255, 255);
        canvas.DrawRoundRect(rect, radius, radius, border);
    }
}
