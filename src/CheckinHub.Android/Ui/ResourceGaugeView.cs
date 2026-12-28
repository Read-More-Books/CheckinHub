using Android.Content;
using Android.Graphics;
using Android.Views;

namespace CheckinHub.Android.Ui;

/// <summary>
/// 实时资源专用「凝露」液面槽：体力、开拓力、波片等资源像盛在圆角玻璃槽里的有色液体。
/// 与战绩的横向玉釉不同，这里用竖向液面渐变、柔和泛光凹槽和靠近前沿的一枚小高光露珠表达“当前存量”。
/// 游戏语义色仍由调用方传入；不显示回满时间、不自行补液、不虚构刻度，也不用于其他页面。
/// </summary>
public sealed class ResourceGaugeView : View
{
    private readonly Color _tint;
    private readonly Color _trackColor;
    private readonly Paint _track = new(PaintFlags.AntiAlias);
    private readonly Paint _edge = new(PaintFlags.AntiAlias) { StrokeJoin = Paint.Join.Round };
    private readonly Paint _fill = new(PaintFlags.AntiAlias);
    private readonly Paint _dew = new(PaintFlags.AntiAlias);
    private readonly RectF _rect = new();
    private readonly RectF _fillRect = new();
    private readonly RectF _dewRect = new();
    private Shader? _liquid;
    private int _liquidHeight = -1;
    private int _max = 1;
    private int _progress;

    public ResourceGaugeView(Context context, Color tint) : base(context)
    {
        _tint = tint;
        _trackColor = Palette.Alpha(tint, Palette.IsLight ? 0.11f : 0.15f);
        _edge.SetStyle(Paint.Style.Stroke);
        _fill.SetStyle(Paint.Style.Fill);
        _dew.SetStyle(Paint.Style.Fill);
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

    private static Color Mix(Color from, Color to, float amount)
    {
        amount = Math.Clamp(amount, 0f, 1f);
        return Color.Argb(
            (int)Math.Round(from.A + (to.A - from.A) * amount),
            (int)Math.Round(from.R + (to.R - from.R) * amount),
            (int)Math.Round(from.G + (to.G - from.G) * amount),
            (int)Math.Round(from.B + (to.B - from.B) * amount));
    }

    protected override void OnDetachedFromWindow()
    {
        _liquid?.Dispose();
        _liquid = null;
        _liquidHeight = -1;
        base.OnDetachedFromWindow();
    }

    private void EnsureLiquid(float h)
    {
        var height = (int)Math.Ceiling(h);
        if (_liquid != null && _liquidHeight == height) return;
        _liquid?.Dispose();
        // 液面：顶部受光最亮，中段是真实语义色，底部略深，像有体积的露水而不是平涂色块。
        var top = Mix(_tint, Color.White, Palette.IsLight ? 0.44f : 0.38f);
        var middle = Mix(_tint, Color.White, Palette.IsLight ? 0.06f : 0.08f);
        var bottom = Mix(_tint, Color.Black, Palette.IsLight ? 0.14f : 0.08f);
        _liquid = new LinearGradient(0f, 0f, 0f, h, new[] { top.ToArgb(), middle.ToArgb(), bottom.ToArgb() }, new[] { 0f, 0.44f, 1f }, Shader.TileMode.Clamp!);
        _liquidHeight = height;
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        float w = Width, h = Height;
        if (w <= 0f || h <= 0f) return;
        EnsureLiquid(h);
        var radius = h / 2f;
        _rect.Set(0f, 0f, w, h);
        _track.SetShader(null);
        _track.Color = _trackColor;
        canvas.DrawRoundRect(_rect, radius, radius, _track);
        var edgeWidth = Math.Max(1f, UiKit.Dpf(0.8f));
        var inset = edgeWidth / 2f;
        _edge.StrokeWidth = edgeWidth;
        _edge.Color = Palette.Alpha(_tint, Palette.IsLight ? 0.19f : 0.20f);
        canvas.DrawRoundRect(inset, inset, w - inset, h - inset, Math.Max(0f, radius - inset), Math.Max(0f, radius - inset), _edge);
        if (_progress <= 0) return;
        var fraction = Math.Clamp(_progress / (float)_max, 0f, 1f);
        var fillWidth = Math.Max(w * fraction, Math.Min(UiKit.Dpf(1.6f), w));
        _fillRect.Set(0f, 0f, Math.Min(w, fillWidth), h);
        var fillRadius = Math.Min(radius, _fillRect.Width() / 2f);
        _fill.SetShader(_liquid);
        _fill.Alpha = 255;
        canvas.DrawRoundRect(_fillRect, fillRadius, fillRadius, _fill);
        _fill.SetShader(null);
        // 只有液面足够长才点一枚露珠高光；它始终落在填充内部，零进度、极细前沿都不会被误读成节点。
        if (_fillRect.Width() >= h * 1.75f)
        {
            var right = _fillRect.Right;
            _dewRect.Set(right - h * 0.86f, h * 0.17f, right - h * 0.44f, h * 0.47f);
            _dew.Color = Color.Argb(Palette.IsLight ? 92 : 104, 255, 255, 255);
            canvas.DrawOval(_dewRect, _dew);
        }
    }
}
