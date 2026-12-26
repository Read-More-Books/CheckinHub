using Android.Content;
using Android.Graphics;
using Android.Views;

namespace CheckinHub.Android.Ui;

/// <summary>抽卡分析专用的圆角渐变进度条：只画轨道和当前比例，不参与业务计算。</summary>
public sealed class GachaMeterView : View
{
    private readonly Paint _track = new(PaintFlags.AntiAlias);
    private readonly Paint _fill = new(PaintFlags.AntiAlias);
    private readonly Color _start;
    private readonly Color _end;
    private readonly Color _trackColor;

    public float Fraction { get; private set; }

    public GachaMeterView(Context context, Color start, Color end, Color track, int heightDp = 8) : base(context)
    {
        _start = start;
        _end = end;
        _trackColor = track;
        _track.Color = track;
        _fill.SetStyle(Paint.Style.Fill);
        LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(heightDp));
        ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants;
    }

    public void SetValue(int value, int max)
    {
        Fraction = max > 0 ? Math.Clamp(value / (float)max, 0f, 1f) : 0f;
        ContentDescription = $"{value} / {max}";
        Invalidate();
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        var w = Width;
        var h = Height;
        if (w <= 0 || h <= 0) return;
        var r = h / 2f;
        canvas.DrawRoundRect(new RectF(0, 0, w, h), r, r, _track);
        if (Fraction <= 0f) return;
        // 非零时至少画出一个圆角端点，避免 0.5% 的可见概率在窄条上完全消失。
        var right = Math.Max(h, w * Fraction);
        right = Math.Min(w, right);
        _fill.SetShader(new LinearGradient(0, 0, right, 0, _start, _end, Shader.TileMode.Clamp!));
        canvas.DrawRoundRect(new RectF(0, 0, right, h), r, r, _fill);
    }
}
