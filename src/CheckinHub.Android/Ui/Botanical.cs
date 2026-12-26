using Android.Content;
using Android.Graphics;
using Android.Views;
using Path = Android.Graphics.Path;

namespace CheckinHub.Android.Ui;

/// <summary>
/// 青笺的静态水彩晕染、纸纤维颗粒与叶枝线稿。全部是 OnDraw 的确定性几何绘制：
/// 没有动画、位图、外部资源或网络依赖；深色用同一构图降低透明度，保留夜间对比度。
/// </summary>
public static class BotanicalArt
{
    public static void DrawPaper(Canvas canvas, int width, int height)
    {
        if (width <= 0 || height <= 0) return;
        var light = Palette.IsLight;
        using var paint = new Paint(PaintFlags.AntiAlias) { Dither = true };
        paint.SetStyle(Paint.Style.Fill);
        paint.Color = Color.ParseColor(light ? "#F4EFE4" : "#0C1816");
        canvas.DrawRect(0, 0, width, height, paint);

        float w = width;
        float h = height;
        using (var shader = new RadialGradient(w * 0.94f, h * 0.08f, Math.Max(1f, w * 0.76f),
                   new[] { Color.Argb(light ? 72 : 36, 183, 218, 195).ToArgb(), Color.Argb(light ? 34 : 16, 204, 228, 207).ToArgb(), Color.Argb(0, 204, 228, 207).ToArgb() },
                   new[] { 0f, 0.5f, 1f }, Shader.TileMode.Clamp!))
        {
            paint.SetShader(shader);
            canvas.DrawCircle(w * 0.94f, h * 0.08f, w * 0.76f, paint);
        }
        using (var shader = new RadialGradient(w * 0.02f, h * 0.40f, Math.Max(1f, w * 0.72f),
                   new[] { Color.Argb(light ? 65 : 21, 241, 211, 155).ToArgb(), Color.Argb(light ? 28 : 10, 242, 220, 177).ToArgb(), Color.Argb(0, 242, 220, 177).ToArgb() },
                   new[] { 0f, 0.52f, 1f }, Shader.TileMode.Clamp!))
        {
            paint.SetShader(shader);
            canvas.DrawCircle(w * 0.02f, h * 0.40f, w * 0.72f, paint);
        }
        using (var shader = new RadialGradient(w * 0.98f, h * 0.86f, Math.Max(1f, w * 0.68f),
                   new[] { Color.Argb(light ? 48 : 20, 232, 181, 183).ToArgb(), Color.Argb(light ? 20 : 8, 235, 195, 190).ToArgb(), Color.Argb(0, 235, 195, 190).ToArgb() },
                   new[] { 0f, 0.55f, 1f }, Shader.TileMode.Clamp!))
        {
            paint.SetShader(shader);
            canvas.DrawCircle(w * 0.98f, h * 0.86f, w * 0.68f, paint);
        }
        paint.SetShader(null);

        // 细纸纤维：固定种子的稀疏短划，不逐帧变化，不干扰文字对比度。
        paint.Color = Color.Argb(light ? 18 : 12, light ? 111 : 209, light ? 95 : 227, light ? 68 : 190);
        paint.StrokeWidth = 1f;
        uint seed = 0x51A7u;
        var count = Math.Min(78, Math.Max(32, width / 12));
        for (var i = 0; i < count; i++)
        {
            seed = seed * 1664525u + 1013904223u;
            var x = (seed & 0xffff) / 65535f * w;
            seed = seed * 1664525u + 1013904223u;
            var y = (seed & 0xffff) / 65535f * h;
            seed = seed * 1664525u + 1013904223u;
            var len = (light ? 1.8f : 1.2f) + (seed & 7) * 0.23f;
            canvas.DrawLine(x, y, x + len, y - len * 0.32f, paint);
        }

        // 页边植物线稿：同一条枝干贯穿右缘，水彩叶面只做底层暗示，不盖住面板文字。
        DrawSprig(canvas, w + UiKit.Dpf(4), h * 0.885f, w * 0.78f, h * 0.735f, w * 0.10f, light, 0.84f, flip: false);
        if (h > w * 1.15f)
            DrawSprig(canvas, w * 0.81f, h * 0.962f, w * 0.963f, h * 0.898f, w * 0.05f, light, 0.72f, flip: true);
        DrawSprig(canvas, -UiKit.Dpf(3), h * 0.155f, w * 0.155f, h * 0.187f, w * 0.058f, light, 0.57f, flip: true);
    }

    private static void DrawSprig(Canvas canvas, float sx, float sy, float ex, float ey, float leafSize, bool light, float strength, bool flip)
    {
        using var paint = new Paint(PaintFlags.AntiAlias) { Dither = true };
        float mx = sx + (ex - sx) * 0.46f + (flip ? -leafSize * 0.64f : leafSize * 0.55f);
        float my = sy + (ey - sy) * 0.54f - leafSize * 0.72f;
        var stem = new Path();
        stem.MoveTo(sx, sy);
        stem.QuadTo(mx, my, ex, ey);
        using var stemPaint = new Paint(paint) { Color = Palette.Alpha(Palette.Accent, (light ? 68f : 48f) * strength) };
        stemPaint.SetStyle(Paint.Style.Stroke);
        stemPaint.StrokeCap = Paint.Cap.Round;
        stemPaint.StrokeWidth = Math.Max(1f, UiKit.Dpf(1.2f));
        canvas.DrawPath(stem, stemPaint);

        // 沿主干取点，交错长出五片椭圆尖叶；角度与长度由二次贝塞尔切线决定。
        var leafTintA = Palette.Alpha(Palette.Accent, (light ? 34f : 24f) * strength);
        var leafTintB = Palette.Alpha(Palette.WarmLeaf, (light ? 42f : 25f) * strength);
        var outline = Palette.Alpha(Palette.Accent, (light ? 76f : 52f) * strength);
        for (var i = 0; i < 6; i++)
        {
            var t = 0.12f + i * 0.145f;
            var inv = 1f - t;
            var px = inv * inv * sx + 2 * inv * t * mx + t * t * ex;
            var py = inv * inv * sy + 2 * inv * t * my + t * t * ey;
            var tx = 2 * inv * (mx - sx) + 2 * t * (ex - mx);
            var ty = 2 * inv * (my - sy) + 2 * t * (ey - my);
            var len = Math.Max(tx * tx + ty * ty, 0.001f);
            tx /= MathF.Sqrt(len);
            ty /= MathF.Sqrt(len);
            var side = (i % 2 == 0 ? 1f : -1f) * (i < 4 ? 1f : 0.7f);
            // 叶尖 = 基点 + 切线分量 + 垂直分量
            var nx = -ty * side;
            var ny = tx * side;
            var size = leafSize * (0.72f + 0.12f * (i % 3));
            var tipX = px + (tx * 0.64f + nx * 0.76f) * size;
            var tipY = py + (ty * 0.64f + ny * 0.76f) * size;
            DrawLeaf(canvas, paint, stemPaint, px, py, tipX, tipY, size * 0.24f, i % 3 == 1 ? leafTintB : leafTintA, outline);
        }
    }

    public static void DrawLeaf(Canvas canvas, Paint fillPaint, Paint linePaint, float bx, float by, float tx, float ty, float width, Color fill, Color outline)
    {
        var dx = tx - bx;
        var dy = ty - by;
        var length = MathF.Sqrt(dx * dx + dy * dy);
        if (length < 0.01f) return;
        var ux = dx / length;
        var uy = dy / length;
        var nx = -uy;
        var ny = ux;
        var midX = bx + dx * 0.48f;
        var midY = by + dy * 0.48f;
        var leaf = new Path();
        leaf.MoveTo(bx, by);
        leaf.QuadTo(midX + nx * width, midY + ny * width, tx, ty);
        leaf.QuadTo(midX - nx * width, midY - ny * width, bx, by);
        leaf.Close();
        fillPaint.SetStyle(Paint.Style.Fill);
        fillPaint.Color = fill;
        canvas.DrawPath(leaf, fillPaint);
        linePaint.Color = outline;
        linePaint.SetStyle(Paint.Style.Stroke);
        canvas.DrawPath(leaf, linePaint);
        canvas.DrawLine(bx, by, bx + dx * 0.84f, by + dy * 0.84f, linePaint);
    }
}

/// <summary>标题旁的嫩叶小印：纯装饰，向无障碍服务隐藏。</summary>
public sealed class SprigView : View
{
    private readonly Color _tint;
    private readonly Paint _paint = new(PaintFlags.AntiAlias);
    public SprigView(Context context, float widthDp = 22f, float heightDp = 14f, Color? tint = null) : base(context)
    {
        _tint = tint ?? Palette.Accent;
        LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(widthDp), UiKit.Dp(heightDp));
        ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants;
        Focusable = false;
        Clickable = false;
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        float w = Width, h = Height;
        if (w <= 0 || h <= 0) return;
        float bx = w * 0.08f, by = h * 0.87f, ex = w * 0.94f, ey = h * 0.16f;
        float mx = w * 0.44f, my = h * 0.48f;
        var stem = new Path();
        stem.MoveTo(bx, by);
        stem.QuadTo(mx, my, ex, ey);
        _paint.SetStyle(Paint.Style.Stroke);
        _paint.StrokeCap = Paint.Cap.Round;
        _paint.StrokeJoin = Paint.Join.Round;
        _paint.StrokeWidth = Math.Max(1f, UiKit.Dpf(1.25f));
        _paint.Color = Palette.Alpha(_tint, 0.9f);
        canvas.DrawPath(stem, _paint);
        _paint.SetStyle(Paint.Style.Fill);
        _paint.Color = Palette.Alpha(_tint, 0.30f);
        DrawOne(canvas, w * 0.35f, h * 0.53f, w * 0.13f, h * 0.12f, w * 0.13f, h * 0.36f);
        DrawOne(canvas, w * 0.52f, h * 0.41f, w * 0.66f, h * 0.06f, w * 0.16f, h * 0.14f);
        DrawOne(canvas, w * 0.60f, h * 0.34f, w * 0.39f, h * 0.09f, w * 0.14f, h * 0.10f);
    }

    private void DrawOne(Canvas canvas, float bx, float by, float tx, float ty, float width, float length)
    {
        var dx = tx - bx; var dy = ty - by;
        var d = MathF.Sqrt(dx * dx + dy * dy);
        if (d < 0.01f) return;
        var nx = -dy / d; var ny = dx / d;
        var mx = bx + dx * 0.47f; var my = by + dy * 0.47f;
        var leaf = new Path();
        leaf.MoveTo(bx, by);
        leaf.QuadTo(mx + nx * width, my + ny * width, tx, ty);
        leaf.QuadTo(mx - nx * width, my - ny * width, bx, by);
        leaf.Close();
        _paint.SetStyle(Paint.Style.Fill);
        _paint.Color = Palette.Alpha(_tint, 0.30f);
        canvas.DrawPath(leaf, _paint);
    }
}
