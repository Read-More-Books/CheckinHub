using Android.Animation;
using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using CheckinHub.Core.Models;

namespace CheckinHub.Android.Ui;

/// <summary>
/// A · 分段打卡轨。只画 Core.ProgressRailPresenter 给出的真实计划：
/// 小分母逐格、每格填充与勾号同时表示该单位已计入；剩余额度用实色格表示仍可用，从不盖完成勾；
/// Counter 与大分母用连续渐变胶囊；没有分母不创建本视图。绘制是纯信息展示，不是按钮，无点击处理。
/// </summary>
public sealed class ProgressRailView : View
{
    public const int SegmentedHeightDp = 20;
    public const int ContinuousHeightDp = 12;
    private const int GapDp = 4;
    private readonly ProgressRailPlan _plan;
    private readonly Paint _fill = new(PaintFlags.AntiAlias);
    private readonly Paint _stroke = new(PaintFlags.AntiAlias);
    private readonly Paint _tick = new(PaintFlags.AntiAlias);
    private readonly RectF _rect = new();
    private readonly RectF _second = new();
    private ValueAnimator? _animator;
    private LinearGradient? _shader;
    private int _shaderWidth = -1;
    private ProgressRailState _shaderState = (ProgressRailState)(-1);
    private float _reveal;
    private int _generation;
    private bool _pendingReveal;

    public ProgressRailView(Context context, ProgressRailPlan plan, string? contentDescription, bool animate) : base(context)
    {
        _plan = plan;
        ImportantForAccessibility = ImportantForAccessibility.Yes;
        ContentDescription = string.IsNullOrWhiteSpace(contentDescription)
            ? "进度"
            : contentDescription;
        LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent,
            UiKit.Dp(plan.Style == ProgressRailStyle.Segmented ? SegmentedHeightDp : ContinuousHeightDp));
        _reveal = animate ? 0f : 1f;
        _pendingReveal = animate;
        _tick.SetStyle(Paint.Style.Stroke);
        _tick.StrokeWidth = UiKit.Dpf(1.8f);
        _tick.StrokeCap = Paint.Cap.Round;
        _tick.StrokeJoin = Paint.Join.Round;
        _stroke.SetStyle(Paint.Style.Stroke);
        _stroke.StrokeWidth = Math.Max(1f, UiKit.Dpf(1f));
        _fill.SetStyle(Paint.Style.Fill);
    }

    protected override void OnAttachedToWindow()
    {
        base.OnAttachedToWindow();
        if (!_pendingReveal)
            return;
        _pendingReveal = false;
        if (!UiKit.MotionEnabled || UiKit.LowEndDevice)
        {
            _reveal = 1f;
            Invalidate();
            return;
        }
        // 首次出现只补间一次 200ms；之后的数据刷新直接显示终值，不循环呼吸、不把勾做成奖励到账提示。
        _reveal = 0f;
        var generation = ++_generation;
        var animator = ValueAnimator.OfFloat(0f, 1f) ?? throw new InvalidOperationException("系统未能创建一次性轨道动画");
        animator.SetDuration(200);
        animator.SetInterpolator(AnimatorUtil.Decel1);
        animator.Update += (_, e) =>
        {
            if (generation != _generation || !ReferenceEquals(_animator, animator))
                return;
            _reveal = (float)(e.Animation?.AnimatedValue ?? 1f);
            Invalidate();
        };
        animator.AnimationEnd += (_, _) =>
        {
            if (ReferenceEquals(_animator, animator))
            {
                _animator = null;
                _reveal = 1f;
                Invalidate();
            }
            AnimatorUtil.CancelAndDispose(animator);
        };
        _animator = animator;
        AnimatorUtil.Start(animator);
    }

    protected override void OnDetachedFromWindow()
    {
        _generation++;
        _pendingReveal = false;
        AnimatorUtil.CancelAndDispose(ref _animator);
        _shader?.Dispose();
        _shader = null;
        _shaderWidth = -1;
        base.OnDetachedFromWindow();
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        float w = Width, h = Height;
        if (w <= 0 || h <= 0 || !_plan.Visible)
            return;
        if (_plan.Style == ProgressRailStyle.Segmented)
            DrawSegmented(canvas, w, h);
        else
            DrawContinuous(canvas, w, h);
    }

    private void DrawSegmented(Canvas canvas, float w, float h)
    {
        var units = Math.Clamp(_plan.Units, 1, ProgressRailPresenter.MaxSegmentedUnits);
        var gap = UiKit.Dpf(GapDp);
        var slot = (w - gap * (units - 1)) / units;
        if (slot <= 0)
            return;
        var radius = Math.Min(UiKit.Dpf(6f), h / 2f);
        _fill.SetShader(null);
        _fill.Alpha = 255;
        _stroke.Color = Palette.LineTint(52);

        var shown = _plan.FilledUnits * _reveal;
        for (var i = 0; i < units; i++)
        {
            var left = i * (slot + gap);
            _rect.Set(left, 0f, left + slot, h);
            // 空槽保留完整可见形状与描边，不画成会消失的小点。
            _fill.Color = Palette.InkAlpha(18);
            canvas.DrawRoundRect(_rect, radius, radius, _fill);
            _stroke.Alpha = 255;
            canvas.DrawRoundRect(_rect, radius, radius, _stroke);
            if (i >= _plan.FilledUnits)
                continue;

            var fillFraction = Math.Clamp(shown - i, 0f, 1f);
            if (fillFraction <= 0f)
                continue;
            _fill.Alpha = (int)Math.Round(255 * fillFraction);
            if (_plan.State == ProgressRailState.Claimed)
            {
                _fill.Color = Palette.Text3;
                canvas.DrawRoundRect(_rect, radius, radius, _fill);
            }
            else if (_plan.IsRemaining)
            {
                // 额度是“还剩几次可用”，不是成功：不使用 Success 绿，也不画勾。
                _fill.Color = Palette.Info;
                canvas.DrawRoundRect(_rect, radius, radius, _fill);
            }
            else
            {
                EnsureShader(w, h);
                _fill.SetShader(_shader);
                canvas.DrawRoundRect(_rect, radius, radius, _fill);
                _fill.SetShader(null);
            }
            _fill.Alpha = 255;
            if (!_plan.ShowCheckmarks || _plan.IsRemaining)
                continue;

            // 勾随对应格的最后一段填充淡入；它是“计入目标”的冗余形状，不单独宣布奖励到账。
            var tickAlpha = Math.Clamp((shown - i - 0.35f) / 0.60f, 0f, 1f);
            if (tickAlpha <= 0f)
                continue;
            _tick.Color = _plan.State == ProgressRailState.Claimed ? Palette.Surface : Palette.AccentInk;
            _tick.Alpha = (int)Math.Round(255 * tickAlpha);
            var cx = left + slot / 2f;
            var cy = h / 2f;
            var dx = Math.Min(UiKit.Dpf(4.6f), slot * 0.13f);
            canvas.DrawLine(cx - dx, cy + UiKit.Dpf(0.1f), cx - dx * 0.25f, cy + dx * 0.82f, _tick);
            canvas.DrawLine(cx - dx * 0.25f, cy + dx * 0.82f, cx + dx, cy - dx * 0.72f, _tick);
            _tick.Alpha = 255;
        }
        _fill.Alpha = 255;
        _fill.SetShader(null);
    }

    private void DrawContinuous(Canvas canvas, float w, float h)
    {
        var radius = h / 2f;
        _rect.Set(0f, 0f, w, h);
        _fill.SetShader(null);
        _fill.Alpha = 255;
        _fill.Color = Palette.InkAlpha(18);
        canvas.DrawRoundRect(_rect, radius, radius, _fill);
        _stroke.Color = Palette.LineTint(48);
        canvas.DrawRoundRect(_rect, radius, radius, _stroke);

        var fraction = Math.Clamp(_plan.Fraction, 0f, 1f);
        var fillW = w * fraction * Math.Clamp(_reveal, 0f, 1f);
        if (fillW > 0f)
        {
            _second.Set(0f, 0f, Math.Max(fillW, 1f), h);
            var fillRadius = Math.Min(radius, fillW / 2f);
            if (_plan.State == ProgressRailState.Claimed)
            {
                _fill.SetShader(null);
                _fill.Color = Palette.Text3;
                _fill.Alpha = 255;
                canvas.DrawRoundRect(_second, fillRadius, fillRadius, _fill);
            }
            else if (_plan.IsRemaining)
            {
                _fill.SetShader(null);
                _fill.Color = Palette.Info;
                _fill.Alpha = 255;
                canvas.DrawRoundRect(_second, fillRadius, fillRadius, _fill);
            }
            else
            {
                EnsureShader(w, h);
                // v3.6.03：轨道底色是半透明墨色；切到渐变前必须把画笔恢复为不透明白，否则整条渐变会被底色 alpha 压成灰绿。
                _fill.SetShader(null);
                _fill.Color = Color.White;
                _fill.Alpha = 255;
                _fill.SetShader(_shader);
                canvas.DrawRoundRect(_second, fillRadius, fillRadius, _fill);
                _fill.SetShader(null);
            }
        }
        _fill.Alpha = 255;

        // 仅当接口给出明确达成/领奖语义且连续条达到 100% 才画右侧终点；Counter/未知不画假奖励节点。
        if (_plan.ShowEndpoint && fraction >= 1f && _reveal >= 0.9f)
        {
            var outer = Math.Min(UiKit.Dpf(4.3f), h / 2f - 1f);
            if (outer > 0f)
            {
                var cx = w - outer - UiKit.Dpf(1.5f);
                var cy = h / 2f;
                _fill.Color = Palette.Surface;
                canvas.DrawCircle(cx, cy, outer, _fill);
                _fill.Color = _plan.State == ProgressRailState.Claimed ? Palette.Text3 : Palette.Warning;
                canvas.DrawCircle(cx, cy, outer * 0.55f, _fill);
            }
        }
    }

    private void EnsureShader(float w, float h)
    {
        if (_shader != null && Math.Abs(_shaderWidth - w) < 0.5f && _shaderState == _plan.State)
            return;
        _shader?.Dispose();
        _shader = null;
        _shaderWidth = (int)Math.Ceiling(w);
        _shaderState = _plan.State;
        var start = Palette.Accent;
        var end = Palette.Info;
        if (_plan.State is ProgressRailState.Reached or ProgressRailState.Claimable)
        {
            start = Palette.Success;
            end = Palette.Accent2;
        }
        _shader = new LinearGradient(0f, 0f, w, 0f, start, end, Shader.TileMode.Clamp!);
    }
}
