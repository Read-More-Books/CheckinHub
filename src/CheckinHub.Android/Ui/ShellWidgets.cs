using Android.Animation;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Text;
using Android.Views;
using Android.Widget;
using CheckinHub.Core.Models;
using Color = Android.Graphics.Color;
using Orientation = Android.Widget.Orientation;

namespace CheckinHub.Android.Ui;

public enum SideNavVariant
{
    Sidebar,
    Rail,
    Drawer,
}

/// <summary>侧栏 / 轨道 / 抽屉通用导航项：社区用官方社区图标，功能项用矢量图标。</summary>
public sealed class SideNavItemView : FrameLayout
{
    private readonly SideNavVariant _variant;
    private readonly bool _active;
    private View? _indicatorBar;
    private ValueAnimator? _bgAnimator;

    public SideNavItemView(
        Context context,
        string title,
        int count,
        bool active,
        bool motion,
        SideNavVariant variant,
        Community? community,
        int vectorIconRes) : base(context)
    {
        _variant = variant;
        _active = active;
        Clickable = true;
        Focusable = true;
        ContentDescription = title;
        Selected = active;

        var radius = variant == SideNavVariant.Rail ? 14f : 10f;
        if (variant == SideNavVariant.Rail)
        {
            LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(58), UiKit.Dp(58))
            {
                BottomMargin = UiKit.Dp(3),
            };
            BuildRail(context, title, count, active, community, vectorIconRes, radius);
        }
        else
        {
            LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(46))
            {
                BottomMargin = UiKit.Dp(2),
            };
            BuildRow(context, title, count, active, community, vectorIconRes, radius);
        }

        var content = active
            ? UiKit.RoundRect(Palette.AccentSoft, radius, Palette.Alpha(Palette.Accent, 0.18f), 1)
            : UiKit.RoundRect(Color.Transparent, radius);
        Background = UiKit.Ripple(content, active ? Palette.AccentSoft : Palette.InkAlpha(18), radius);
        if (active && motion && UiKit.MotionEnabled)
        {
            // NV01：选中底色 160ms 交叉淡入；指示条 scaleY .6→1 180ms（pivot 底部）；低端机仅 100ms alpha。
            AnimatorUtil.FadeDrawableIn(Background, 160, 100);
            var bar = _indicatorBar;
            if (bar != null && AnimatorUtil.FullMotion)
            {
                bar.ScaleY = 0.6f;
                var pivot = UiKit.Dpf(variant == SideNavVariant.Rail ? 18f : 20f);
                bar.PivotX = 0f;
                bar.PivotY = pivot;
                var target = bar;
                Post(() =>
                {
                    if (!target.IsAttachedToWindow)
                        return;
                    AnimatorUtil.CancelView(target);
                    target.Animate()?.ScaleY(1f).SetDuration(180).SetInterpolator(AnimatorUtil.Decel1).Start();
                });
            }
        }
    }

    protected override void OnDetachedFromWindow()
    {
        AnimatorUtil.CancelAndDispose(ref _bgAnimator);
        if (_indicatorBar != null)
            AnimatorUtil.CancelView(_indicatorBar);
        base.OnDetachedFromWindow();
    }

    private void BuildRail(Context context, string title, int count, bool active, Community? community, int vectorIconRes, float radius)
    {
        var col = new LinearLayout(context) { Orientation = Orientation.Vertical };
        col.SetGravity(GravityFlags.CenterHorizontal | GravityFlags.Center);
        col.SetPadding(0, UiKit.Dp(4), 0, UiKit.Dp(3));
        AddView(col, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        View icon;
        if (community.HasValue)
        {
            var ci = new CommunityIconView(context, community.Value, 24);
            ci.LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(24), UiKit.Dp(24)) { Gravity = GravityFlags.CenterHorizontal };
            icon = ci;
        }
        else
        {
            var iv = new ImageView(context);
            iv.SetImageResource(vectorIconRes);
            iv.SetColorFilter(active ? Palette.Accent : Palette.Text3, PorterDuff.Mode.SrcIn);
            iv.LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(22), UiKit.Dp(22)) { Gravity = GravityFlags.CenterHorizontal };
            icon = iv;
        }

        col.AddView(icon);

        var label = UiKit.Text(context, title, 9.5f, active ? Palette.Accent : Palette.Text2, bold: active);
        label.Gravity = GravityFlags.Center;
        label.SetSingleLine(true);
        label.SetPadding(0, UiKit.Dp(3), 0, 0);
        col.AddView(label, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        if (active)
        {
            var bar = new View(context);
            bar.SetBackgroundColor(Palette.Accent);
            _indicatorBar = bar;
            AddView(bar, new LayoutParams(UiKit.Dp(3), UiKit.Dp(18))
            {
                Gravity = GravityFlags.Left | GravityFlags.CenterVertical,
            });
        }

        if (count > 0)
        {
            var badge = BuildBadge(context, count, active, rail: true);
            AddView(badge, new LayoutParams(ViewGroup.LayoutParams.WrapContent, UiKit.Dp(15))
            {
                Gravity = GravityFlags.Top | GravityFlags.Right,
                TopMargin = UiKit.Dp(5),
                RightMargin = UiKit.Dp(4),
            });
        }
    }

    private void BuildRow(Context context, string title, int count, bool active, Community? community, int vectorIconRes, float radius)
    {
        var row = new LinearLayout(context) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(UiKit.Dp(5), 0, UiKit.Dp(10), 0);
        AddView(row, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        var bar = new View(context);
        bar.SetBackgroundColor(Palette.Accent);
        bar.Visibility = active ? ViewStates.Visible : ViewStates.Invisible;
        _indicatorBar = bar;
        row.AddView(bar, new LinearLayout.LayoutParams(UiKit.Dp(3), UiKit.Dp(20)) { RightMargin = UiKit.Dp(8) });

        View icon;
        if (community.HasValue)
        {
            icon = new CommunityIconView(context, community.Value, 24);
        }
        else
        {
            var iv = new ImageView(context);
            iv.SetImageResource(vectorIconRes);
            iv.SetColorFilter(active ? Palette.Accent : Palette.Text3, PorterDuff.Mode.SrcIn);
            iv.LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(20), UiKit.Dp(20));
            icon = iv;
        }

        row.AddView(icon);

        var label = UiKit.Text(context, title, 13.5f, active ? Palette.Accent : Palette.Text2, bold: active);
        label.SetSingleLine(true);
        label.Ellipsize = TextUtils.TruncateAt.End;
        label.SetPadding(UiKit.Dp(10), 0, 0, 0);
        row.AddView(label, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        if (count > 0)
        {
            var badge = BuildBadge(context, count, active, rail: false);
            var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
            {
                LeftMargin = UiKit.Dp(6),
            };
            row.AddView(badge, lp);
        }
    }

    private static TextView BuildBadge(Context context, int count, bool active, bool rail)
    {
        var badge = UiKit.Text(context, count.ToString(), rail ? 8.5f : 10f, active ? Palette.Accent : Palette.Text3, bold: true, mono: true);
        badge.SetPadding(rail ? UiKit.Dp(4) : UiKit.Dp(6), 0, rail ? UiKit.Dp(4) : UiKit.Dp(6), 0);
        badge.Gravity = GravityFlags.Center;
        badge.Background = rail
            ? UiKit.RoundRect(active ? Palette.Accent : Palette.Surface3, 999)
            : UiKit.RoundRect(active ? Palette.AccentTint(33) : Palette.InkAlpha(13), 999,
                active ? Palette.AccentTint(56) : Palette.InkAlpha(13), 1);
        if (rail && active)
            badge.SetTextColor(Palette.AccentInk);
        badge.SetIncludeFontPadding(false);
        return badge;
    }
}

/// <summary>顶栏 / 校验 / 签到忙碌指示线：完整模式 1150ms 循环滑动；低端机与关闭动效显示静态 45% 细条。</summary>
public sealed class IndeterminateLineView : View
{
    private readonly Paint _paint = new(PaintFlags.AntiAlias);
    private readonly RectF _rect = new();
    private ValueAnimator? _animator;
    private float _phase;
    private bool _running;
    private bool _visible;
    private bool _motionEnabled = true;
    private int _fadeGeneration;
    private bool _attached;
    private bool _windowVisible = true;

    public IndeterminateLineView(Context context) : base(context)
    {
    }

    public void SetState(bool running, bool motionEnabled)
    {
        var wasShowing = _running && _visible;
        _running = running;
        _motionEnabled = motionEnabled;
        _fadeGeneration++;
        if (running)
        {
            _visible = true;
            if (motionEnabled && _attached && _windowVisible)
                Start();
            else
                Stop();
            // CK01 顶线 160ms 淡入只在进入运行态时播一次；重复状态刷新不再重置透明度，避免顶线闪烁。
            if (!wasShowing)
            {
                if (AnimatorUtil.FullMotion && motionEnabled)
                {
                    AnimatorUtil.CancelView(this);
                    Alpha = Math.Min(Alpha, 0.01f);
                    try
                    {
                        Animate()?.Alpha(1f).SetDuration(160).SetInterpolator(AnimatorUtil.Decel1).Start();
                    }
                    catch
                    {
                        Alpha = 1f;
                    }
                }
                else
                {
                    AnimatorUtil.CancelView(this);
                    Alpha = 1f;
                }
            }
            else if (!motionEnabled)
            {
                // 运行中切到低端/关闭：立即落为静态 45% 细条。
                AnimatorUtil.CancelView(this);
                Alpha = 1f;
            }

            Invalidate();
            return;
        }

        // 停止：完整模式 140ms 淡出后一次收起；低端/关闭立即隐藏。
        if (!_visible)
        {
            Stop();
            Invalidate();
            return;
        }

        if (!AnimatorUtil.FullMotion || !motionEnabled)
        {
            Stop();
            _visible = false;
            AnimatorUtil.CancelView(this);
            Alpha = 1f;
            Invalidate();
            return;
        }

        var generation = _fadeGeneration;
        Stop();
        AnimatorUtil.CancelView(this);
        try
        {
            Animate()?.Alpha(0f).SetDuration(140).SetInterpolator(AnimatorUtil.Decel1).Start();
        }
        catch
        {
            _visible = false;
            Alpha = 1f;
        }

        PostDelayed(() =>
        {
            if (generation != _fadeGeneration || _running)
                return;
            _visible = false;
            AnimatorUtil.CancelView(this);
            Alpha = 1f;
            Invalidate();
        }, 140);
        Invalidate();
    }

    private void Start()
    {
        if (_animator != null || !_motionEnabled)
            return;
        var animator = ValueAnimator.OfFloat(0f, 1f);
        animator.SetDuration(1150);
        animator.RepeatCount = ValueAnimator.Infinite;
        animator.SetInterpolator(new global::Android.Views.Animations.LinearInterpolator());
        animator.Update += (_, e) =>
        {
            if (!ReferenceEquals(_animator, animator) || !_attached || !_windowVisible)
                return;
            _phase = (float)(e.Animation?.AnimatedValue ?? 0f);
            Invalidate();
        };
        _animator = animator;
        AnimatorUtil.Start(animator);
    }

    private void Stop()
    {
        AnimatorUtil.CancelAndDispose(ref _animator);
        _phase = 0f;
    }

    protected override void OnAttachedToWindow()
    {
        base.OnAttachedToWindow();
        _attached = true;
        if (_running && _motionEnabled && _windowVisible)
            Start();
    }

    protected override void OnWindowVisibilityChanged(ViewStates visibility)
    {
        base.OnWindowVisibilityChanged(visibility);
        _windowVisible = visibility == ViewStates.Visible;
        if (!_windowVisible)
            Stop();
        else if (_running && _motionEnabled)
            Start();
    }

    protected override void OnDetachedFromWindow()
    {
        _attached = false;
        _fadeGeneration++;
        Stop();
        AnimatorUtil.CancelView(this);
        base.OnDetachedFromWindow();
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        if (!_visible || Width <= 0 || Height <= 0)
            return;
        if (!_motionEnabled)
        {
            _paint.Color = Palette.Alpha(Palette.Accent, 0.45f);
            canvas.DrawRect(0, 0, Width, Height, _paint);
            return;
        }

        float seg = Width * 0.34f;
        float x = -seg + _phase * (Width + seg);
        _paint.Color = Palette.Accent;
        _rect.Set(x, 0, x + seg, Height);
        canvas.DrawRoundRect(_rect, Height / 2f, Height / 2f, _paint);
    }
}
