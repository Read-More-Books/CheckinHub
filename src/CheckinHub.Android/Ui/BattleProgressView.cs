using Android.Content;
using Android.Graphics;
using Android.Views;

namespace CheckinHub.Android.Ui;

/// <summary>
/// 深渊与终局战绩专用「玉釉」成绩条。
/// 语境是完成度与成就：温润的实玉色、由深到亮的横向渐变、上半部一层釉光，完整达成用翡翠绿，进行中用青玉色。
/// 只绘制调用方给出的真实比例；不添加星点、刻度或奖励标记，也不用于资源、抽卡、签到或下载。
/// </summary>
public sealed class BattleProgressView : View
{
    private readonly Color _tint;
    private readonly Color _start;
    private readonly Color _end;
    private readonly Color _trackColor;
    private readonly Paint _track = new(PaintFlags.AntiAlias);
    private readonly Paint _edge = new(PaintFlags.AntiAlias) { StrokeJoin = Paint.Join.Round };
    private readonly Paint _fill = new(PaintFlags.AntiAlias);
    private readonly Paint _gloss = new(PaintFlags.AntiAlias);
    private readonly RectF _rect = new();
    private readonly RectF _fillRect = new();
    private Shader? _fillShader;
    private Shader? _glossShader;
    private int _shaderWidth = -1;
    private int _shaderHeight = -1;
    private int _max = 1;
    private int _progress;

    public BattleProgressView(Context context, Color tint) : base(context)
    {
        _tint = tint;
        _start = Mix(tint, Color.Black, Palette.IsLight ? 0.10f : 0.05f);
        _end = Mix(tint, Color.White, Palette.IsLight ? 0.34f : 0.32f);
        _trackColor = Palette.Alpha(tint, Palette.IsLight ? 0.13f : 0.17f);
        _edge.SetStyle(Paint.Style.Stroke);
        _fill.SetStyle(Paint.Style.Fill);
        _gloss.SetStyle(Paint.Style.Fill);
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
        _fillShader?.Dispose();
        _glossShader?.Dispose();
        _fillShader = null;
        _glossShader = null;
        _shaderWidth = -1;
        _shaderHeight = -1;
        base.OnDetachedFromWindow();
    }

    private void EnsureShaders(float w, float h)
    {
        var width = (int)Math.Ceiling(w);
        var height = (int)Math.Ceiling(h);
        if (_fillShader != null && _shaderWidth == width && _shaderHeight == height) return;
        _fillShader?.Dispose();
        _glossShader?.Dispose();
        // 明亮中段像玉石内光，亮端指向进度前进方向；不是透明叠加造成的假进度。
        var mid = Mix(Mix(_start, _end, 0.5f), Color.White, Palette.IsLight ? 0.16f : 0.12f);
        _fillShader = new LinearGradient(0f, 0f, w, 0f, new[] { _start.ToArgb(), mid.ToArgb(), _end.ToArgb() }, new[] { 0f, 0.52f, 1f }, Shader.TileMode.Clamp!);
        _glossShader = new LinearGradient(0f, 0f, 0f, h,
            new[] { Color.Argb(78, 255, 255, 255).ToArgb(), Color.Argb(24, 255, 255, 255).ToArgb(), Color.Argb(0, 255, 255, 255).ToArgb() },
            new[] { 0f, 0.46f, 1f }, Shader.TileMode.Clamp!);
        _shaderWidth = width;
        _shaderHeight = height;
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        float w = Width, h = Height;
        if (w <= 0f || h <= 0f) return;
        EnsureShaders(w, h);
        var radius = h / 2f;
        _rect.Set(0f, 0f, w, h);
        // 柔染玉色凹槽，内缩半像素细边，让剩余空间也有材质而非灰色空白。
        _track.SetShader(null);
        _track.Color = _trackColor;
        canvas.DrawRoundRect(_rect, radius, radius, _track);
        var edgeWidth = Math.Max(1f, UiKit.Dpf(0.8f));
        var inset = edgeWidth / 2f;
        _edge.StrokeWidth = edgeWidth;
        _edge.Color = Palette.Alpha(_tint, Palette.IsLight ? 0.24f : 0.22f);
        canvas.DrawRoundRect(inset, inset, w - inset, h - inset, Math.Max(0f, radius - inset), Math.Max(0f, radius - inset), _edge);
        if (_progress <= 0) return;
        var fraction = Math.Clamp(_progress / (float)_max, 0f, 1f);
        var fillWidth = Math.Max(w * fraction, Math.Min(UiKit.Dpf(1.5f), w));
        _fillRect.Set(0f, 0f, Math.Min(w, fillWidth), h);
        var fillRadius = Math.Min(radius, _fillRect.Width() / 2f);
        _fill.SetShader(_fillShader);
        _fill.Alpha = 255;
        canvas.DrawRoundRect(_fillRect, fillRadius, fillRadius, _fill);
        _gloss.SetShader(_glossShader);
        canvas.DrawRoundRect(_fillRect, fillRadius, fillRadius, _gloss);
        _gloss.SetShader(null);
        _fill.SetShader(null);
    }
}
