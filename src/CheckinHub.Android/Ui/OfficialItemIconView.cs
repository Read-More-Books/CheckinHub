using Android.Content;
using Android.Graphics;
using Android.Views;

namespace CheckinHub.Android.Ui;

/// <summary>抽卡记录物品的官方美术：从 APK 内置资产同步解码，内存 LRU 上限 64 张；缺失时调用方回退通用符号。</summary>
public sealed class OfficialItemIconView : View
{
    private const int MaxEntries = 64;
    private static readonly object Sync = new();
    private static readonly Dictionary<string, Bitmap> Cache = new(StringComparer.Ordinal);
    private static readonly LinkedList<string> Lru = new();
    private readonly Paint _paint = new(PaintFlags.AntiAlias | PaintFlags.FilterBitmap);
    private readonly Paint _border = new(PaintFlags.AntiAlias) { Color = Color.Argb(56, 255, 255, 255) };
    private readonly global::Android.Graphics.Path _clip = new();
    private readonly RectF _rect = new();
    private readonly Bitmap? _bitmap;

    /// <summary>只有真实解码成功才为 true；调用方据此选择官方图标或通用类别符号。</summary>
    public bool HasBitmap => _bitmap != null;

    public OfficialItemIconView(Context context, string assetPath, float sizeDp) : base(context)
    {
        LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(sizeDp), UiKit.Dp(sizeDp));
        _border.StrokeWidth = Math.Max(1f, UiKit.Dpf(1f));
        _bitmap = Load(context, assetPath);
        if (_bitmap == null) Visibility = ViewStates.Gone;
    }

    private static Bitmap? Load(Context context, string assetPath)
    {
        lock (Sync)
        {
            if (Cache.TryGetValue(assetPath, out var cached))
            {
                if (cached.IsRecycled) { Cache.Remove(assetPath); Lru.Remove(assetPath); }
                else { TouchLocked(assetPath); return cached; }
            }
        }

        try
        {
            using var stream = context.Assets?.Open(assetPath);
            if (stream == null) return null;
            var decoded = BitmapFactory.DecodeStream(stream);
            if (decoded == null || decoded.Width <= 0 || decoded.Height <= 0) return null;
            lock (Sync)
            {
                if (Cache.TryGetValue(assetPath, out var race)) { decoded.Recycle(); return race; }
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
        var bitmap = _bitmap;
        if (bitmap == null) return;
        var size = Math.Min(Width, Height);
        var left = (Width - size) / 2f;
        var top = (Height - size) / 2f;
        var inset = size * 2f / 64f;
        var radius = size * 14f / 64f;
        _rect.Set(left + inset, top + inset, left + size - inset, top + size - inset);
        _clip.Reset();
        _clip.AddRoundRect(_rect, radius, radius, global::Android.Graphics.Path.Direction.Cw!);
        canvas.Save();
        canvas.ClipPath(_clip);
        canvas.DrawBitmap(bitmap, null, _rect, _paint);
        canvas.Restore();
        canvas.DrawRoundRect(_rect, radius, radius, _border);
    }
}
