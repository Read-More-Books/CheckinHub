using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;

namespace CheckinHub.Android.Ui;

/// <summary>
/// 抽卡记录物品的官方美术：资产随 APK 离线打包。
/// 命中内存缓存时同步首帧；未命中时在后台线程解码（最多 4 个并发）并立即绘制类别占位图标，解码完成后只重绘本视图，
/// 不阻塞列表渲染。缺失资产或解码失败时保留占位图标，由调用方/本视图共同保证不出现空白。
/// </summary>
public sealed class OfficialItemIconView : View
{
    private const int MaxEntries = 192;
    private const int MaxParallelDecodes = 4;
    private static readonly object Sync = new();
    private static readonly Dictionary<string, Bitmap> Cache = new(StringComparer.Ordinal);
    private static readonly LinkedList<string> Lru = new();
    private static readonly Dictionary<string, Task<Bitmap?>> Inflight = new(StringComparer.Ordinal);
    private static readonly SemaphoreSlim DecodeGate = new(MaxParallelDecodes, MaxParallelDecodes);

    private readonly Paint _paint = new(PaintFlags.AntiAlias | PaintFlags.FilterBitmap);
    private readonly Paint _border = new(PaintFlags.AntiAlias) { Color = Color.Argb(56, 255, 255, 255) };
    private readonly Paint _fallbackBackground = new(PaintFlags.AntiAlias);
    private readonly Paint _fallbackBorder = new(PaintFlags.AntiAlias);
    private readonly Drawable? _fallbackIcon;
    private readonly Color _fallbackTint;
    private readonly global::Android.Graphics.Path _clip = new();
    private readonly RectF _rect = new();
    private readonly Paint _zoomPlate = new(PaintFlags.AntiAlias) { Color = Color.Argb(178, 20, 25, 34) };
    private readonly Paint _zoomStroke = new(PaintFlags.AntiAlias) { Color = Color.Argb(245, 255, 255, 255), StrokeWidth = UiKit.Dpf(1.35f) };
    private volatile Bitmap? _bitmap;
    private bool _zoomAffordance;

    /// <summary>当前是否已有可绘制的官方位图（缓存命中或后台解码完成）。</summary>
    public bool HasBitmap => _bitmap != null;

    /// <summary>高星抽卡美术右下角绘制放大镜提示，表示点按可查看立绘大图。</summary>
    public bool ZoomAffordance
    {
        get => _zoomAffordance;
        set
        {
            if (_zoomAffordance == value) return;
            _zoomAffordance = value;
            Invalidate();
        }
    }

    public OfficialItemIconView(Context context, string assetPath, float sizeDp, int fallbackIconRes = 0, Color? fallbackTint = null) : base(context)
    {
        LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(sizeDp), UiKit.Dp(sizeDp));
        _border.StrokeWidth = Math.Max(1f, UiKit.Dpf(1f));
        _fallbackBorder.StrokeWidth = Math.Max(1f, UiKit.Dpf(1f));
        _fallbackTint = fallbackTint ?? Color.Argb(255, 238, 232, 220);
        _fallbackBackground.Color = Color.Argb(31, _fallbackTint.R, _fallbackTint.G, _fallbackTint.B);
        _fallbackBorder.Color = Color.Argb(61, _fallbackTint.R, _fallbackTint.G, _fallbackTint.B);
        if (fallbackIconRes != 0)
        {
            try
            {
                _fallbackIcon = context.GetDrawable(fallbackIconRes);
                _fallbackIcon?.SetColorFilter(new PorterDuffColorFilter(_fallbackTint, PorterDuff.Mode.SrcIn!));
            }
            catch
            {
                _fallbackIcon = null;
            }
        }
        var cached = TryGetCached(assetPath);
        if (cached != null)
        {
            _bitmap = cached;
            return;
        }
        // 关键：构造期间不做任何 AssetManager.Open / BitmapFactory.Decode 同步 IO。
        BeginLoad(context, assetPath);
    }

    private async void BeginLoad(Context context, string assetPath)
    {
        try
        {
            var loaded = await LoadAsync(context, assetPath).ConfigureAwait(true);
            if (loaded == null) return;
            Post(() =>
            {
                if (loaded.IsRecycled) return;
                _bitmap = loaded;
                Invalidate();
            });
        }
        catch
        {
            // 单个资产失败保持占位图标，不影响列表和其它记录。
        }
    }

    private static Bitmap? TryGetCached(string key)
    {
        lock (Sync)
        {
            if (!Cache.TryGetValue(key, out var cached)) return null;
            if (cached.IsRecycled)
            {
                Cache.Remove(key);
                Lru.Remove(key);
                return null;
            }
            TouchLocked(key);
            return cached;
        }
    }

    private static Task<Bitmap?> LoadAsync(Context context, string assetPath)
    {
        lock (Sync)
        {
            if (Cache.TryGetValue(assetPath, out var cached))
            {
                if (!cached.IsRecycled)
                {
                    TouchLocked(assetPath);
                    return Task.FromResult<Bitmap?>(cached);
                }
                Cache.Remove(assetPath);
                Lru.Remove(assetPath);
            }
            if (Inflight.TryGetValue(assetPath, out var running)) return running;
            var appContext = context.ApplicationContext ?? context;
            var task = Task.Run(() => DecodeGated(appContext, assetPath));
            Inflight[assetPath] = task;
            _ = task.ContinueWith(_ =>
            {
                lock (Sync) { Inflight.Remove(assetPath); }
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return task;
        }
    }

    private static Bitmap? DecodeGated(Context context, string assetPath)
    {
        var entered = false;
        try
        {
            DecodeGate.Wait();
            entered = true;
            return Decode(context, assetPath);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (entered) DecodeGate.Release();
        }
    }

    private static Bitmap? Decode(Context context, string assetPath)
    {
        try
        {
            using var stream = context.Assets?.Open(assetPath);
            if (stream == null) return null;
            var decoded = BitmapFactory.DecodeStream(stream);
            if (decoded == null || decoded.Width <= 0 || decoded.Height <= 0) return null;
            lock (Sync)
            {
                if (Cache.TryGetValue(assetPath, out var race))
                {
                    if (!race.IsRecycled) { decoded.Recycle(); return race; }
                    Cache.Remove(assetPath);
                    Lru.Remove(assetPath);
                }
                Cache[assetPath] = decoded;
                Lru.AddLast(assetPath);
                while (Lru.First != null && Cache.Count > MaxEntries)
                {
                    var old = Lru.First.Value;
                    Lru.RemoveFirst();
                    Cache.Remove(old); // 已挂在界面上的视图可能仍持有位图，交给 GC，不主动回收。
                }
            }
            return decoded;
        }
        catch
        {
            return null;
        }
    }

    private static void TouchLocked(string key)
    {
        var node = Lru.Find(key);
        if (node?.List != null)
        {
            Lru.Remove(node);
            Lru.AddLast(node);
        }
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        var size = Math.Min(Width, Height);
        if (size <= 0) return;
        var left = (Width - size) / 2f;
        var top = (Height - size) / 2f;
        var inset = size * 2f / 64f;
        var radius = size * 14f / 64f;
        _rect.Set(left + inset, top + inset, left + size - inset, top + size - inset);
        var bitmap = _bitmap;
        if (bitmap == null || bitmap.IsRecycled)
        {
            // 未命中缓存时首帧即为类别占位符，避免空白；后台解码完成后替换为官方图。
            canvas.DrawRoundRect(_rect, radius, radius, _fallbackBackground);
            if (_fallbackIcon != null)
            {
                var iconSize = size * 0.5f;
                var iconLeft = (Width - iconSize) / 2f;
                var iconTop = (Height - iconSize) / 2f;
                _fallbackIcon.SetBounds((int)iconLeft, (int)iconTop, (int)(iconLeft + iconSize), (int)(iconTop + iconSize));
                _fallbackIcon.Draw(canvas);
            }
            canvas.DrawRoundRect(_rect, radius, radius, _fallbackBorder);
            DrawZoomAffordance(canvas, size);
            return;
        }
        _clip.Reset();
        _clip.AddRoundRect(_rect, radius, radius, global::Android.Graphics.Path.Direction.Cw!);
        canvas.Save();
        canvas.ClipPath(_clip);
        canvas.DrawBitmap(bitmap, null, _rect, _paint);
        canvas.Restore();
        canvas.DrawRoundRect(_rect, radius, radius, _border);
        DrawZoomAffordance(canvas, size);
    }

    private void DrawZoomAffordance(Canvas canvas, float size)
    {
        if (!_zoomAffordance || size < UiKit.Dpf(18)) return;
        var radius = Math.Max(UiKit.Dpf(6.5f), size * 0.135f);
        var cx = _rect.Right - radius * 0.72f;
        var cy = _rect.Bottom - radius * 0.72f;
        canvas.DrawCircle(cx, cy, radius, _zoomPlate);
        // 不用字体或外部位图绘制：圆环加手柄的放大镜在任意 DPI 下都清晰。
        _zoomStroke.StrokeWidth = Math.Max(UiKit.Dpf(1.1f), radius * 0.13f);
        var lensR = radius * 0.34f;
        var lx = cx - radius * 0.10f;
        var ly = cy - radius * 0.10f;
        canvas.DrawCircle(lx, ly, lensR, _zoomStroke);
        var ux = 0.7071f;
        canvas.DrawLine(lx + lensR * ux, ly + lensR * ux, cx + radius * 0.44f, cy + radius * 0.44f, _zoomStroke);
    }
}
