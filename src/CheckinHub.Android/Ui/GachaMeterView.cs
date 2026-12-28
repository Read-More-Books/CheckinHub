using Android.Content;
using Android.Graphics;
using Android.Views;

namespace CheckinHub.Android.Ui;

/// <summary>
/// 抽卡分析专用「星轨」概率条：只画轨道和当前比例，不参与业务计算。
/// 语境是概率与运气，保留每一处调用自己的双色语义（紫→青、紫→蓝、警示→珊瑚），
/// 再加一条细亮轨迹与靠近前沿的星点高光；与战绩的玉釉、资源的液面、下载的光栅刻意区分。
/// 星点只是材质高光，不代表保底、出金节点或额外概率。
/// </summary>
public sealed class GachaMeterView : View
{
    private readonly Paint _track = new(PaintFlags.AntiAlias);
    private readonly Paint _fill = new(PaintFlags.AntiAlias);
    private readonly Paint _sheen = new(PaintFlags.AntiAlias) { StrokeCap = Paint.Cap.Round };
    private readonly Paint _glint = new(PaintFlags.AntiAlias);
    private readonly Color _start;
    private readonly Color _end;
    private readonly Color _trackColor;
    private readonly RectF _rect = new();
    private readonly RectF _fillRect = new();

    public float Fraction { get; private set; }

    public GachaMeterView(Context context, Color start, Color end, Color track, int heightDp = 8) : base(context)
    {
        _start = start;
        _end = end;
        _trackColor = track;
        _track.Color = track;
        _fill.SetStyle(Paint.Style.Fill);
        _sheen.SetStyle(Paint.Style.Stroke);
        _glint.SetStyle(Paint.Style.Fill);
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
        _rect.Set(0, 0, w, h);
        canvas.DrawRoundRect(_rect, r, r, _track);
        if (Fraction <= 0f) return;
        // 非零时至少画出一个圆角端点，避免 0.5% 的可见概率在窄条上完全消失。
        var right = Math.Max(h, w * Fraction);
        right = Math.Min(w, right);
        _fillRect.Set(0, 0, right, h);
        using var gradient = new LinearGradient(0, 0, right, 0, _start, _end, Shader.TileMode.Clamp!);
        _fill.SetShader(gradient);
        _fill.Alpha = 255;
        canvas.DrawRoundRect(_fillRect, r, r, _fill);
        _fill.SetShader(null);
        // v3.6.03 星轨精修：细亮轨迹只落在填充内部，星点随前沿位置出现；不另外占用高度，不改变任何比例或颜色端点。
        if (right >= h * 1.75f)
        {
            _sheen.StrokeWidth = Math.Max(1f, h * 0.105f);
            _sheen.Color = Color.Argb(Palette.IsLight ? 68 : 82, 255, 255, 255);
            canvas.DrawLine(h * 0.92f, h * 0.29f, right - h * 0.92f, h * 0.29f, _sheen);
        }
        if (right >= h * 1.25f)
        {
            _glint.Color = Color.Argb(Palette.IsLight ? 108 : 124, 255, 255, 255);
            canvas.DrawCircle(right - h * 0.52f, h * 0.36f, Math.Max(1f, h * 0.135f), _glint);
        }
    }
}
