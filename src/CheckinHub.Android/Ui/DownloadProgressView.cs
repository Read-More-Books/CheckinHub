using Android.Animation;
using Android.Content;
using Android.Graphics;
using Android.Views;

namespace CheckinHub.Android.Ui;

/// <summary>
/// 安装包下载专用「数据流」进度条。语境是文件传输，和游戏数据卡区分：
/// 冷色青蓝渐变像数据通道，内部是斜向的细光栅，圆弧端点保持干净；大小已知只画真实百分比，
/// 服务器未给总大小时才显示单向循环、无百分比含义的光带。低端/关闭动效时静止在确定位置。
/// </summary>
public sealed class DownloadProgressView : View
{
    private readonly Paint _track = new(PaintFlags.AntiAlias);
    private readonly Paint _edge = new(PaintFlags.AntiAlias) { StrokeJoin = Paint.Join.Round };
    private readonly Paint _fill = new(PaintFlags.AntiAlias);
    private readonly Paint _stripe = new(PaintFlags.AntiAlias) { StrokeCap = Paint.Cap.Round };
    private readonly RectF _rect = new();
    private readonly RectF _band = new();
    private readonly global::Android.Graphics.Path _clip = new();
    private int _max = 100;
    private int _progress;
    private bool _indeterminate;
    private float _phase;
    private ValueAnimator? _marquee;

    public DownloadProgressView(Context context) : base(context)
    {
        _edge.SetStyle(Paint.Style.Stroke);
        _fill.SetStyle(Paint.Style.Fill);
        _stripe.SetStyle(Paint.Style.Stroke);
        _stripe.StrokeWidth = Math.Max(1f, UiKit.Dpf(1.7f));
        ImportantForAccessibility = ImportantForAccessibility.No;
    }

    public int Max
    {
        get => _max;
        set
        {
            var next = Math.Max(1, value);
            if (_max == next) return;
            _max = next;
            if (_progress > _max) _progress = _max;
            Invalidate();
        }
    }

    public int Progress
    {
        get => _progress;
        set
        {
            var next = Math.Clamp(value, 0, _max);
            if (_progress == next) return;
            _progress = next;
            Invalidate();
        }
    }

    public bool Indeterminate
    {
        get => _indeterminate;
        set
        {
            if (_indeterminate == value) return;
            _indeterminate = value;
            _phase = 0f;
            if (value) StartMarquee(); else StopMarquee();
            Invalidate();
        }
    }

    protected override void OnAttachedToWindow()
    {
        base.OnAttachedToWindow();
        if (_indeterminate) StartMarquee();
    }

    protected override void OnDetachedFromWindow()
    {
        StopMarquee();
        base.OnDetachedFromWindow();
    }

    private void StartMarquee()
    {
        if (!IsAttachedToWindow) return;
        if (_marquee != null) return;
        if (!UiKit.MotionEnabled || UiKit.LowEndDevice)
        {
            _phase = 0.42f;
            Invalidate();
            return;
        }
        var animator = ValueAnimator.OfFloat(0f, 1f) ?? throw new InvalidOperationException("系统未能创建不确定下载进度动画");
        animator.SetDuration(1250);
        animator.RepeatCount = ValueAnimator.Infinite;
        animator.SetInterpolator(new global::Android.Views.Animations.LinearInterpolator());
        animator.Update += (_, e) =>
        {
            if (!ReferenceEquals(_marquee, animator) || !_indeterminate) return;
            _phase = (float)(e.Animation?.AnimatedValue ?? 0f);
            Invalidate();
        };
        _marquee = animator;
        AnimatorUtil.Start(animator);
    }

    private void StopMarquee() => AnimatorUtil.CancelAndDispose(ref _marquee);

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        float w = Width, h = Height;
        if (w <= 0f || h <= 0f) return;
        var radius = h / 2f;
        _rect.Set(0f, 0f, w, h);
        _track.SetShader(null);
        _track.Color = Palette.InkAlpha(20);
        canvas.DrawRoundRect(_rect, radius, radius, _track);
        var edgeWidth = Math.Max(1f, UiKit.Dpf(0.8f));
        _edge.StrokeWidth = edgeWidth;
        _edge.Color = Palette.InfoSoft;
        canvas.DrawRoundRect(edgeWidth / 2f, edgeWidth / 2f, w - edgeWidth / 2f, h - edgeWidth / 2f, Math.Max(0f, radius - edgeWidth / 2f), Math.Max(0f, radius - edgeWidth / 2f), _edge);
        if (_indeterminate)
        {
            // 光带只表示“还在传输、总大小未知”。它没有百分比，也不把轨道填满冒充接近完成。
            var band = Math.Min(w, Math.Max(h * 3.2f, w * 0.34f));
            var left = -band + (w + band) * Math.Clamp(_phase, 0f, 1f);
            _band.Set(left, 0f, left + band, h);
            DrawStream(canvas, w, h, _band, Math.Min(radius, band / 2f), _phase * UiKit.Dpf(11f));
            return;
        }
        if (_progress <= 0) return;
        var fraction = Math.Clamp(_progress / (float)_max, 0f, 1f);
        var right = Math.Max(w * fraction, Math.Min(UiKit.Dpf(1.8f), w));
        _band.Set(0f, 0f, Math.Min(w, right), h);
        DrawStream(canvas, w, h, _band, Math.Min(radius, _band.Width() / 2f), 0f);
    }

    private void DrawStream(Canvas canvas, float viewWidth, float h, RectF band, float bandRadius, float stripePhase)
    {
        if (band.Width() <= 0f) return;
        using var channel = new LinearGradient(0f, 0f, viewWidth, 0f,
            new[] { Palette.Accent.ToArgb(), Palette.Accent2.ToArgb(), Palette.Info.ToArgb() }, new[] { 0f, 0.48f, 1f }, Shader.TileMode.Clamp!);
        _fill.SetShader(channel);
        _fill.Alpha = 255;
        // 数据流在圆角轨道内运行；移动光带超出视图的部分也被完整裁切，边缘不会出现方形截断。
        canvas.DrawRoundRect(band, bandRadius, bandRadius, _fill);
        _fill.SetShader(null);
        _clip.Reset();
        _clip.AddRoundRect(band, bandRadius, bandRadius, global::Android.Graphics.Path.Direction.Cw!);
        canvas.Save();
        canvas.ClipPath(_clip);
        _stripe.Color = Color.Argb(Palette.IsLight ? 42 : 34, 255, 255, 255);
        var spacing = UiKit.Dpf(11f);
        var slope = Math.Max(UiKit.Dpf(9f), h * 1.25f);
        for (var x = band.Left - slope + stripePhase; x < band.Right + spacing; x += spacing)
            canvas.DrawLine(x, band.Bottom + UiKit.Dpf(1f), x + slope, band.Top - UiKit.Dpf(1f), _stripe);
        canvas.Restore();
    }
}
