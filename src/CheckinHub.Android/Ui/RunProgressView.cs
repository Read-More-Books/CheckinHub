using Android.Content;
using Android.Graphics;
using Android.Views;

namespace CheckinHub.Android.Ui;

/// <summary>
/// 签到执行中的迷你进度。语境是“这次批量任务走到哪一步”，所以不沿用数据卡的胶囊皮肤：
/// 2–6 个账号时画成一串正在依次点亮的露珠；更多步骤时收成一枚带亮点的细玉线，保持 82×8dp 的紧凑占位。
/// Progress 仍表示当前步骤序号，不推断签到成功，也不新增超时/重试含义。
/// </summary>
public sealed class RunProgressView : View
{
    private const int MaxBeads = 6;
    private readonly Paint _fill = new(PaintFlags.AntiAlias);
    private readonly Paint _outline = new(PaintFlags.AntiAlias) { StrokeJoin = Paint.Join.Round };
    private readonly Paint _highlight = new(PaintFlags.AntiAlias) { StrokeCap = Paint.Cap.Round };
    private readonly RectF _slot = new();
    private int _max = 1;
    private int _progress;

    public RunProgressView(Context context) : base(context)
    {
        _fill.SetStyle(Paint.Style.Fill);
        _outline.SetStyle(Paint.Style.Stroke);
        _highlight.SetStyle(Paint.Style.Stroke);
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

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        float w = Width, h = Height;
        if (w <= 0f || h <= 0f) return;
        if (_max >= 2 && _max <= MaxBeads)
            DrawBeads(canvas, w, h);
        else
            DrawThread(canvas, w, h);
    }

    private void DrawBeads(Canvas canvas, float w, float h)
    {
        var gap = UiKit.Dpf(4f);
        var slot = Math.Min((w - gap * (_max - 1)) / _max, h * 3f);
        if (slot <= 0f) return;
        var start = (w - (slot * _max + gap * (_max - 1))) / 2f;
        var radius = h / 2f;
        var edge = Math.Max(1f, UiKit.Dpf(0.9f));
        _outline.StrokeWidth = edge;
        _highlight.StrokeWidth = Math.Max(1f, h * 0.12f);
        for (var i = 0; i < _max; i++)
        {
            var left = start + i * (slot + gap);
            _slot.Set(left, 0f, left + slot, h);
            if (i < _progress)
            {
                var active = i == _progress - 1;
                // 已走过的步骤是较沉稳的玉青，当前这枚更明亮并带一枚星点；这不是成功徽章，只是当前位置。
                var from = active ? Palette.Accent : MeterToneMix(Palette.Accent, Palette.Text3, 0.12f);
                var to = active ? Palette.Accent2 : Palette.Accent;
                using var shader = new LinearGradient(left, 0f, left + slot, h, new[] { from.ToArgb(), to.ToArgb() }, new[] { 0f, 1f }, Shader.TileMode.Clamp!);
                _fill.SetShader(shader);
                _fill.Alpha = 255;
                canvas.DrawRoundRect(_slot, radius, radius, _fill);
                _fill.SetShader(null);
                if (slot > h * 1.35f)
                {
                    _highlight.Color = Color.Argb(active ? 118 : 72, 255, 255, 255);
                    var lineLeft = left + radius + edge;
                    var lineRight = left + slot - radius - edge;
                    if (lineRight > lineLeft + 1f)
                        canvas.DrawLine(lineLeft, h * 0.26f, lineRight, h * 0.26f, _highlight);
                }
                if (active && slot > h * 1.45f)
                {
                    _fill.SetShader(null);
                    _fill.Color = Color.Argb(150, 255, 255, 255);
                    canvas.DrawCircle(left + slot - h * 0.72f, h * 0.58f, Math.Max(1f, h * 0.14f), _fill);
                }
            }
            else
            {
                _fill.SetShader(null);
                _fill.Color = Palette.Alpha(Palette.Accent, Palette.IsLight ? 0.09f : 0.13f);
                canvas.DrawRoundRect(_slot, radius, radius, _fill);
                _outline.Color = Palette.Alpha(Palette.Accent, Palette.IsLight ? 0.34f : 0.32f);
                canvas.DrawRoundRect(left + edge / 2f, edge / 2f, left + slot - edge / 2f, h - edge / 2f, Math.Max(0f, radius - edge / 2f), Math.Max(0f, radius - edge / 2f), _outline);
            }
        }
    }

    private void DrawThread(Canvas canvas, float w, float h)
    {
        var radius = h / 2f;
        _slot.Set(0f, 0f, w, h);
        _fill.SetShader(null);
        _fill.Alpha = 255;
        _fill.Color = Palette.Alpha(Palette.Accent, Palette.IsLight ? 0.13f : 0.17f);
        canvas.DrawRoundRect(_slot, radius, radius, _fill);
        var edge = Math.Max(1f, UiKit.Dpf(0.8f));
        _outline.StrokeWidth = edge;
        _outline.Color = Palette.Alpha(Palette.Accent, 0.26f);
        canvas.DrawRoundRect(edge / 2f, edge / 2f, w - edge / 2f, h - edge / 2f, radius - edge / 2f, radius - edge / 2f, _outline);
        if (_progress <= 0) return;
        var fraction = Math.Clamp(_progress / (float)_max, 0f, 1f);
        var right = Math.Max(w * fraction, Math.Min(UiKit.Dpf(1.5f), w));
        _slot.Set(0f, 0f, Math.Min(w, right), h);
        var fillRadius = Math.Min(radius, right / 2f);
        using var shader = new LinearGradient(0f, 0f, right, 0f, new[] { Palette.Accent.ToArgb(), Palette.Accent2.ToArgb(), Palette.Success.ToArgb() }, new[] { 0f, 0.58f, 1f }, Shader.TileMode.Clamp!);
        _fill.SetShader(shader);
        canvas.DrawRoundRect(_slot, fillRadius, fillRadius, _fill);
        _fill.SetShader(null);
        if (right >= h * 1.2f)
        {
            _fill.Color = Color.Argb(150, 255, 255, 255);
            canvas.DrawCircle(right - h * 0.5f, h * 0.5f, Math.Max(1f, h * 0.15f), _fill);
        }
    }

    private static Color MeterToneMix(Color from, Color to, float amount)
    {
        amount = Math.Clamp(amount, 0f, 1f);
        return Color.Argb(
            (int)Math.Round(from.A + (to.A - from.A) * amount),
            (int)Math.Round(from.R + (to.R - from.R) * amount),
            (int)Math.Round(from.G + (to.G - from.G) * amount),
            (int)Math.Round(from.B + (to.B - from.B) * amount));
    }
}
