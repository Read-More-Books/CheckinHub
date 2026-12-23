using Android.Content;
using Android.Content.Res;
using Android.Graphics;
using Android.Views;
using CheckinHub.Core.Models;
using Path = Android.Graphics.Path;

namespace CheckinHub.Android.Ui;

/// <summary>社区官方图标目录：米游社 / 库街区 / 森空岛 / 网易大神。</summary>
public static class CommunityCatalog
{
    public static int DrawableId(Community community) => community switch
    {
        Community.MiHoYo => Resource.Drawable.c_mihoyo,
        Community.Kuro => Resource.Drawable.c_kuro,
        Community.Skland => Resource.Drawable.c_skland,
        Community.Netease => Resource.Drawable.c_netease,
        _ => 0,
    };

    public static Bitmap? GetBitmap(Resources? resources, Community community)
    {
        var id = DrawableId(community);
        return resources == null || id == 0 ? null : BitmapFactory.DecodeResource(resources, id);
    }
}

/// <summary>自绘官方社区图标：3/64 安全边 + 15/64 圆角遮罩 + 1.1dp 内描边。</summary>
public sealed class CommunityIconView : View
{
    private static readonly Dictionary<string, Bitmap?> Cache = new();
    private readonly Paint _paint = new(PaintFlags.AntiAlias | PaintFlags.FilterBitmap);
    private Bitmap? _bitmap;

    public CommunityIconView(Context context) : base(context)
    {
        LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(28), UiKit.Dp(28));
    }

    public CommunityIconView(Context context, Community community, float sizeDp) : this(context)
    {
        LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(sizeDp), UiKit.Dp(sizeDp));
        SetCommunity(community);
    }

    public void SetCommunity(Community community)
    {
        var key = community.ToString();
        if (!Cache.TryGetValue(key, out var bitmap))
        {
            bitmap = CommunityCatalog.GetBitmap(Resources, community);
            Cache[key] = bitmap;
        }

        _bitmap = bitmap;
        Invalidate();
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        if (_bitmap == null)
            return;
        float s = Math.Min(Width, Height);
        float left = (Width - s) / 2f;
        float top = (Height - s) / 2f;
        float inset = s * 3f / 64f;
        float radius = s * 15f / 64f;
        var rect = new RectF(left + inset, top + inset, left + s - inset, top + s - inset);
        using var path = new Path();
        path.AddRoundRect(rect, radius, radius, Path.Direction.Cw!);
        canvas.Save();
        canvas.ClipPath(path);
        canvas.DrawBitmap(_bitmap, null, rect, _paint);
        canvas.Restore();

        using var border = new Paint(PaintFlags.AntiAlias);
        border.SetStyle(Paint.Style.Stroke);
        border.StrokeWidth = Math.Max(1f, UiKit.Dpf(1.1f));
        border.Color = Color.Argb(48, 255, 255, 255);
        canvas.DrawRoundRect(rect, radius, radius, border);
    }
}
