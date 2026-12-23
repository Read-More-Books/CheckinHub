using Android.Animation;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Path = Android.Graphics.Path;

namespace CheckinHub.Android.Ui;

/// <summary>启动首屏：极光铺开 · 日签落格（S1）与同构骨架（S2）。</summary>
public sealed class LaunchView : View
{
    private static readonly int[] DayPattern = { 1, 1, 0, 1, 1, 1, 1 };

    private readonly Paint _fill = new(PaintFlags.AntiAlias);
    private readonly Paint _stroke = new(PaintFlags.AntiAlias);
    private readonly Paint _text = new(PaintFlags.AntiAlias);
    private readonly Bitmap? _logo;
    private ValueAnimator? _brandAnim;
    private ValueAnimator? _shimmerAnim;
    private float _t;
    private float _shimmer;
    private bool _skeleton;
    private bool _motionEnabled = true;
    private string _caption = "正在整理今日日签";

    public LaunchView(Context context) : base(context)
    {
        _logo = BitmapFactory.DecodeResource(context.Resources, Resource.Drawable.app_icon);
        _stroke.SetStyle(Paint.Style.Stroke);
        _stroke.StrokeJoin = Paint.Join.Round;
        _stroke.StrokeCap = Paint.Cap.Round;
        Clickable = true;
        Focusable = false;
        SetBackgroundColor(Palette.Bg);
    }

    public void SetMotion(bool enabled)
    {
        _motionEnabled = enabled;
        if (!enabled)
        {
            StopAnimators();
            _t = 1f;
            _shimmer = 0.5f;
        }
        Invalidate();
    }

    public void SetCaption(string text)
    {
        _caption = text;
        Invalidate();
    }

    /// <summary>S1 极光铺开 + 品牌帧；动效关闭时静态显示 160ms 后进入下一步。</summary>
    public void ShowBrand()
    {
        _skeleton = false;
        Alpha = 1f;
        Visibility = ViewStates.Visible;
        StopAnimators();
        if (!_motionEnabled)
        {
            _t = 1f;
            Invalidate();
            return;
        }

        _t = 0f;
        _brandAnim = ValueAnimator.OfFloat(0f, 1f);
        _brandAnim.SetDuration(420);
        _brandAnim.SetInterpolator(new global::Android.Views.Animations.DecelerateInterpolator(1.8f));
        _brandAnim.Update += (_, e) =>
        {
            _t = (float)(e.Animation?.AnimatedValue ?? 1f);
            Invalidate();
        };
        _brandAnim.Start();
    }

    /// <summary>S2 本地读取超过品牌帧仍未就绪时的同构骨架。</summary>
    public void ShowSkeleton()
    {
        _skeleton = true;
        _t = 1f;
        StopAnimators();
        if (_motionEnabled)
        {
            _shimmer = 0f;
            _shimmerAnim = ValueAnimator.OfFloat(0f, 1f);
            _shimmerAnim.SetDuration(1250);
            _shimmerAnim.RepeatCount = ValueAnimator.Infinite;
            _shimmerAnim.SetInterpolator(new global::Android.Views.Animations.LinearInterpolator());
            _shimmerAnim.Update += (_, e) =>
            {
                _shimmer = (float)(e.Animation?.AnimatedValue ?? 0f);
                Invalidate();
            };
            _shimmerAnim.Start();
        }
        else
        {
            _shimmer = 0.5f;
        }

        Invalidate();
    }

    public void StopAnimators()
    {
        _brandAnim?.Cancel();
        _brandAnim?.Dispose();
        _brandAnim = null;
        _shimmerAnim?.Cancel();
        _shimmerAnim?.Dispose();
        _shimmerAnim = null;
    }

    protected override void OnDetachedFromWindow()
    {
        StopAnimators();
        base.OnDetachedFromWindow();
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        if (Width <= 0 || Height <= 0)
            return;
        canvas.DrawColor(Palette.Bg);
        if (_skeleton)
            DrawSkeleton(canvas);
        else
            DrawBrand(canvas);
    }

    // ---------------- S1 品牌帧 ----------------

    private void DrawBrand(Canvas canvas)
    {
        float w = Width;
        float h = Height;
        float cx = w / 2f;
        float cy = h * 0.46f;
        float t = _motionEnabled ? Math.Clamp(_t, 0f, 1f) : 1f;

        DrawBlob(canvas, cx - w * 0.26f, cy - h * 0.12f, w * 0.62f, Palette.Alpha(Palette.AuroraBlobTeal, 0.16f * t));
        DrawBlob(canvas, cx + w * 0.32f, cy + h * 0.03f, w * 0.56f, Palette.Alpha(Palette.AuroraBlobSky, 0.11f * t));
        DrawBlob(canvas, cx - w * 0.06f, cy + h * 0.24f, w * 0.6f, Palette.Alpha(Palette.AuroraBlobAmber, 0.08f * t));

        canvas.Save();
        canvas.Rotate(-14f, cx, cy);
        float bandHalf = w * (0.12f + 0.42f * t);
        var band = new RectF(cx - bandHalf, cy - UiKit.Dpf(30), cx + bandHalf, cy + UiKit.Dpf(30));
        using (var bandPaint = new Paint(PaintFlags.AntiAlias))
        {
            bandPaint.SetShader(new LinearGradient(band.Left, 0, band.Right, 0,
                new[]
                {
                    Color.Transparent.ToArgb(),
                    Palette.Alpha(Palette.AuroraBlobTeal, 0.20f * t).ToArgb(),
                    Palette.Alpha(Palette.AuroraBlobSky, 0.14f * t).ToArgb(),
                    Color.Transparent.ToArgb(),
                },
                new[] { 0f, 0.35f, 0.68f, 1f }, Shader.TileMode.Clamp!));
            bandPaint.SetMaskFilter(new BlurMaskFilter(UiKit.Dpf(22), BlurMaskFilter.Blur.Normal));
            canvas.DrawRoundRect(band, UiKit.Dpf(30), UiKit.Dpf(30), bandPaint);
        }

        canvas.Restore();

        float logoTop = cy - UiKit.Dpf(98);
        float logoSize = UiKit.Dpf(56);
        if (_logo != null)
        {
            var logoRect = new RectF(cx - logoSize / 2f, logoTop, cx + logoSize / 2f, logoTop + logoSize);
            using var logoPaint = new Paint(PaintFlags.AntiAlias | PaintFlags.FilterBitmap);
            canvas.DrawBitmap(_logo, null, logoRect, logoPaint);
        }

        int textAlpha = (int)(255 * Math.Clamp(t * 2.2f, 0f, 1f));
        float wordBaseline = logoTop + logoSize + UiKit.Dpf(28);
        DrawWordmark(canvas, cx, wordBaseline, textAlpha);

        _text.Alpha = (int)(255 * Math.Clamp((t - 0.12f) * 2.4f, 0f, 1f));
        _text.SetTypeface(UiKit.Mono(false));
        _text.TextSize = UiKit.Dpf(11f);
        _text.Color = Palette.Text3;
        _text.TextAlign = Paint.Align.Center;
        var now = DateTimeOffset.Now;
        canvas.DrawText($"{now.Month}月{now.Day}日 {WeekName(now.DayOfWeek)}", cx, wordBaseline + UiKit.Dpf(22), _text);

        _text.SetTypeface(UiKit.Sans(false));
        _text.TextSize = UiKit.Dpf(11.5f);
        _text.Color = Palette.Text2;
        float captionBaseline = wordBaseline + UiKit.Dpf(62);
        canvas.DrawText(_caption, cx, captionBaseline, _text);
        _text.Alpha = 255;

        // 七格日签逐格落定
        float cellW = UiKit.Dpf(18);
        float cellH = UiKit.Dpf(24);
        float gap = UiKit.Dpf(6);
        float totalW = 7 * cellW + 6 * gap;
        float startX = cx - totalW / 2f;
        float top = captionBaseline + UiKit.Dpf(18);
        for (var i = 0; i < 7; i++)
        {
            float localT = _motionEnabled ? Math.Clamp((t - (0.18f + i * 0.08f)) / 0.24f, 0f, 1f) : 1f;
            if (localT <= 0f)
                continue;
            float x = startX + i * (cellW + gap);
            float y = top + (1f - localT) * UiKit.Dpf(5);
            var rect = new RectF(x, y, x + cellW, y + cellH);
            var isToday = i == 6;
            var on = DayPattern[i] == 1;
            int alpha = (int)(255 * localT);
            Color fill;
            Color stroke;
            Color checkColor;
            if (isToday)
            {
                fill = Palette.Alpha(Palette.Accent, localT);
                stroke = fill;
                checkColor = Palette.Alpha(Palette.AccentInk, localT);
            }
            else if (on)
            {
                fill = Palette.Alpha(Palette.AccentSoft, localT);
                stroke = Palette.Alpha(Palette.Accent, localT);
                checkColor = Palette.Alpha(Palette.Accent, localT);
            }
            else
            {
                fill = Palette.Alpha(Palette.Surface, localT);
                stroke = Palette.Alpha(Palette.LineStrong, localT);
                checkColor = Color.Transparent;
            }

            DrawRoundedRect(canvas, rect, UiKit.Dpf(4.5f), fill, stroke, UiKit.Dpf(1));
            if (on)
            {
                using var check = new Paint(PaintFlags.AntiAlias);
                check.Color = checkColor;
                check.SetStyle(Paint.Style.Stroke);
                check.StrokeWidth = UiKit.Dpf(1.8f);
                check.StrokeCap = Paint.Cap.Round;
                check.StrokeJoin = Paint.Join.Round;
                using var path = new Path();
                float mx = rect.Left + cellW * 0.26f;
                float my = rect.Top + cellH * 0.54f;
                path.MoveTo(mx, my);
                path.LineTo(rect.Left + cellW * 0.44f, my + cellH * 0.16f);
                path.LineTo(rect.Left + cellW * 0.76f, rect.Top + cellH * 0.34f);
                canvas.DrawPath(path, check);
            }

            if (alpha < 255)
            {
                // alpha already applied per color; nothing else required
            }
        }
    }

    private void DrawWordmark(Canvas canvas, float cx, float baseline, int alpha)
    {
        _text.SetTypeface(UiKit.Sans(true));
        _text.TextSize = UiKit.Dpf(22f);
        _text.TextAlign = Paint.Align.Left;
        const string left = "Checkin";
        const string right = "Hub";
        float lw = _text.MeasureText(left);
        float rw = _text.MeasureText(right);
        float start = cx - (lw + rw) / 2f;
        _text.Alpha = alpha;
        _text.Color = Palette.Text;
        canvas.DrawText(left, start, baseline, _text);
        _text.Color = Palette.Accent;
        canvas.DrawText(right, start + lw, baseline, _text);
        _text.Alpha = 255;
        _text.TextAlign = Paint.Align.Center;
    }

    // ---------------- S2 同构骨架 ----------------

    private void DrawSkeleton(Canvas canvas)
    {
        float w = Width;
        float left = UiKit.Dpf(16);
        float cardW = Math.Max(UiKit.Dpf(200), w - UiKit.Dpf(32));
        float top = UiKit.Dpf(16);
        float phase = _motionEnabled ? _shimmer : 0.5f;

        // 顶部栏骨架
        FillCircle(canvas, left + UiKit.Dpf(16), top + UiKit.Dpf(18), UiKit.Dpf(15), SkeletonColor(0, phase));
        DrawBar(canvas, left + UiKit.Dpf(42), top + UiKit.Dpf(12), UiKit.Dpf(112), UiKit.Dpf(9), 1, phase);
        DrawBar(canvas, w - left - UiKit.Dpf(46), top + UiKit.Dpf(12), UiKit.Dpf(46), UiKit.Dpf(9), 2, phase);

        // 日签卡骨架
        float dayTop = top + UiKit.Dpf(52);
        float dayH = UiKit.Dpf(128);
        var dayRect = new RectF(left, dayTop, left + cardW, dayTop + dayH);
        DrawRoundedRect(canvas, dayRect, UiKit.Dpf(16), Palette.Surface, Palette.Line, UiKit.Dpf(1));
        FillCircle(canvas, left + UiKit.Dpf(14) + UiKit.Dpf(28), dayTop + UiKit.Dpf(14) + UiKit.Dpf(28), UiKit.Dpf(27), SkeletonColor(3, phase));
        DrawBar(canvas, left + UiKit.Dpf(82), dayTop + UiKit.Dpf(18), cardW * 0.38f, UiKit.Dpf(10), 4, phase);
        DrawBar(canvas, left + UiKit.Dpf(82), dayTop + UiKit.Dpf(36), cardW * 0.26f, UiKit.Dpf(8), 5, phase);
        float cellW = UiKit.Dpf(12);
        float gap = UiKit.Dpf(3);
        float cellsStart = left + cardW - UiKit.Dpf(16) - (7 * cellW + 6 * gap);
        for (var i = 0; i < 7; i++)
        {
            float settle = _motionEnabled ? Math.Clamp((phase * 2.2f) - i * 0.08f, 0.2f, 1f) : 1f;
            var cell = new RectF(cellsStart + i * (cellW + gap), dayTop + UiKit.Dpf(18) + (1f - settle) * UiKit.Dpf(4),
                cellsStart + i * (cellW + gap) + cellW, dayTop + UiKit.Dpf(18) + (1f - settle) * UiKit.Dpf(4) + UiKit.Dpf(18));
            DrawRoundedRect(canvas, cell, UiKit.Dpf(4.5f), SkeletonColor(i + 6, phase), null, 0);
        }

        DrawBar(canvas, left + UiKit.Dpf(16), dayTop + UiKit.Dpf(88), cardW * 0.58f, UiKit.Dpf(7), 7, phase);
        for (var i = 0; i < 4; i++)
        {
            float sx = left + UiKit.Dpf(16) + i * (cardW - UiKit.Dpf(32)) / 4f;
            FillCircle(canvas, sx + UiKit.Dpf(3), dayTop + UiKit.Dpf(110), UiKit.Dpf(3), SkeletonColor(i + 8, phase));
            DrawBar(canvas, sx + UiKit.Dpf(11), dayTop + UiKit.Dpf(106), UiKit.Dpf(30), UiKit.Dpf(7), i + 10, phase);
        }

        // 账号面板骨架
        float panelTop = dayTop + dayH + UiKit.Dpf(12);
        float panelH = UiKit.Dpf(190);
        var panelRect = new RectF(left, panelTop, left + cardW, panelTop + panelH);
        DrawRoundedRect(canvas, panelRect, UiKit.Dpf(16), Palette.Surface, Palette.Line, UiKit.Dpf(1));
        for (var i = 0; i < 3; i++)
        {
            float rowTop = panelTop + UiKit.Dpf(22) + i * UiKit.Dpf(56);
            DrawRoundedRect(canvas, new RectF(left + UiKit.Dpf(14), rowTop, left + UiKit.Dpf(14) + UiKit.Dpf(24), rowTop + UiKit.Dpf(24)),
                UiKit.Dpf(7), SkeletonColor(12 + i, phase), null, 0);
            DrawBar(canvas, left + UiKit.Dpf(48), rowTop + UiKit.Dpf(2), cardW * 0.42f, UiKit.Dpf(9), 14 + i, phase);
            DrawBar(canvas, left + UiKit.Dpf(48), rowTop + UiKit.Dpf(16), cardW * 0.56f, UiKit.Dpf(7), 17 + i, phase);
            DrawRoundedRect(canvas, new RectF(left + cardW - UiKit.Dpf(16) - UiKit.Dpf(48), rowTop + UiKit.Dpf(4),
                    left + cardW - UiKit.Dpf(16), rowTop + UiKit.Dpf(4) + UiKit.Dpf(18)),
                UiKit.Dpf(9), SkeletonColor(20 + i, phase), null, 0);
        }

        _text.SetTypeface(UiKit.Sans(false));
        _text.TextSize = UiKit.Dpf(10.5f);
        _text.Color = Palette.Text3;
        _text.TextAlign = Paint.Align.Center;
        _text.Alpha = 255;
        canvas.DrawText("正在载入本地数据…", w / 2f, panelTop + panelH + UiKit.Dpf(26), _text);
    }

    private Color SkeletonColor(int index, float phase)
    {
        if (!_motionEnabled)
            return Palette.Alpha(Palette.Skeleton, 0.82f);
        float wave = 0.5f + 0.5f * (float)Math.Sin(phase * Math.PI * 2f - index * 0.55f);
        return Palette.Alpha(Palette.Skeleton, 0.55f + 0.38f * wave);
    }

    private void DrawBar(Canvas canvas, float left, float top, float width, float height, int index, float phase)
    {
        var rect = new RectF(left, top, left + width, top + height);
        DrawRoundedRect(canvas, rect, height / 2f, SkeletonColor(index, phase), null, 0);
    }

    private void FillCircle(Canvas canvas, float cx, float cy, float radius, Color color)
    {
        _fill.Color = color;
        _fill.SetShader(null);
        _fill.SetStyle(Paint.Style.Fill);
        canvas.DrawCircle(cx, cy, radius, _fill);
    }

    private void DrawRoundedRect(Canvas canvas, RectF rect, float radius, Color fill, Color? stroke, float strokeWidth)
    {
        _fill.Color = fill;
        _fill.SetStyle(Paint.Style.Fill);
        canvas.DrawRoundRect(rect, radius, radius, _fill);
        if (stroke.HasValue && strokeWidth > 0)
        {
            _stroke.Color = stroke.Value;
            _stroke.StrokeWidth = strokeWidth;
            canvas.DrawRoundRect(rect, radius, radius, _stroke);
        }
    }

    private void DrawBlob(Canvas canvas, float cx, float cy, float radius, Color color)
    {
        using var paint = new Paint(PaintFlags.AntiAlias);
        paint.SetShader(new RadialGradient(cx, cy, Math.Max(1f, radius),
            new[] { color.ToArgb(), Palette.Alpha(color, 0f).ToArgb() },
            new[] { 0f, 1f }, Shader.TileMode.Clamp!));
        canvas.DrawCircle(cx, cy, radius, paint);
    }

    private static string WeekName(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => "周一",
        DayOfWeek.Tuesday => "周二",
        DayOfWeek.Wednesday => "周三",
        DayOfWeek.Thursday => "周四",
        DayOfWeek.Friday => "周五",
        DayOfWeek.Saturday => "周六",
        _ => "周日",
    };
}
