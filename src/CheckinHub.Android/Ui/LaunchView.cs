using Android.Animation;
using Android.Content;
using Android.Graphics;
using Android.Views;
using CheckinHub.Core.Models;

namespace CheckinHub.Android.Ui;

/// <summary>
/// 启动首屏 v5：暖纸上的双签落印是对整枚 check in hub 的图形解释——朱砂后签代表其他游戏/账号的日签，
/// 松墨前签代表今天亲自落定的这一笔，暖纸对勾是印。品牌动画让后签滑入→前签压上→对勾落笔。
/// 整组品牌（图标、字标、说明与加载信号）作为一枚标志，整体几何中心对齐整窗中心，而不是只把图标放在屏幕中点。
/// 图标本体因此位于整窗中线上方；字标与七格信号留在下方，合起来上下留白相等，不再呈现整块偏低。
/// 本地读取超过品牌帧时，后签在墨签背后缓慢探出/收拢，下方七格日签做一列柔和的周波；不旋转、不弹跳、无发光。
/// 全部动画票据仍归 MotionOwner，离屏/取消/重建使旧代次失效；减少动态/低端/关闭直接呈现静态终态。
/// </summary>
public sealed class LaunchView : View
{
    private readonly Paint _fill = new(PaintFlags.AntiAlias);
    private readonly Paint _text = new(PaintFlags.AntiAlias);
    private readonly Typeface _sansBold = UiKit.Sans(true);
    private readonly Typeface _sans = UiKit.Sans(false);
    private readonly RectF _rect = new();
    private readonly Rect _bounds = new();
    private readonly Color _colBg;
    private readonly Color _colAccent;
    private readonly Color _colText;
    private readonly Color _colText2;
    private readonly int[] _windowLocation = new int[2];
    private readonly MotionOwner _owner = new();
    private ValueAnimator? _brandAnim;
    private ValueAnimator? _loopAnim;
    private ValueAnimator? _fadeAnim;
    private float _t;
    private float _wordmarkAlpha = 1f;
    private float _loopPhase = 1f;
    private bool _loading;
    private bool _motionEnabled = true;
    private string _caption = "正在整理今日日签";

    private const int LoadingLoopMs = 2200;

    private MotionPolicy Policy => !_motionEnabled ? MotionPolicy.Off : UiKit.MotionMode;
    private bool FullMotion => Policy == MotionPolicy.Full;

    /// <summary>品牌帧预算：完整 540ms 合成；减少动态 100ms 仅字标透明度；低端静态 160ms 停驻；关闭直接交接。</summary>
    public int BrandDurationMs => Policy switch
    {
        MotionPolicy.Full => MotionSpec.BrandIntroMs,
        MotionPolicy.Reduced => MotionSpec.BrandReduceMs,
        MotionPolicy.LowEnd => 160,
        _ => 0,
    };

    public LaunchView(Context context) : base(context)
    {
        _colBg = Palette.Bg;
        _colAccent = Palette.Accent;
        _colText = Palette.Text;
        _colText2 = Palette.Text2;
        Clickable = true;
        Focusable = false;
        SetBackgroundColor(_colBg);
    }

    public void SetMotion(bool enabled)
    {
        _motionEnabled = enabled;
        if (Policy != MotionPolicy.Full)
        {
            StopAnimators();
            _t = 1f;
            _wordmarkAlpha = 1f;
            _loopPhase = 1f;
        }
        Invalidate();
    }

    public void SetCaption(string text)
    {
        _caption = text;
        Invalidate();
    }

    /// <summary>冷启动：新建私有代次后播放；旧代次即便晚到也不能覆盖终态。</summary>
    public void ShowBrand()
    {
        _loading = false;
        Alpha = 1f;
        Visibility = ViewStates.Visible;
        StopAnimators();
        var policy = Policy;
        _t = policy == MotionPolicy.Full ? 0f : 1f;
        _wordmarkAlpha = policy == MotionPolicy.Reduced ? 0f : 1f;
        if (policy == MotionPolicy.Off || policy == MotionPolicy.LowEnd)
        {
            _t = 1f;
            _wordmarkAlpha = 1f;
            Invalidate();
            return;
        }

        var gen = _owner.Next();
        ValueAnimator driver;
        float target;
        if (policy == MotionPolicy.Full)
        {
            driver = ValueAnimator.OfFloat(0f, 1f) ?? throw new InvalidOperationException("ValueAnimator unavailable");
            driver.SetDuration(MotionSpec.BrandIntroMs);
            driver.SetInterpolator(new global::Android.Views.Animations.LinearInterpolator());
            target = 1f;
        }
        else
        {
            // Reduced：图形已是终态，只让字标透明度在 100ms 内接上。
            driver = ValueAnimator.OfFloat(_wordmarkAlpha, 1f) ?? throw new InvalidOperationException("ValueAnimator unavailable");
            driver.SetDuration(MotionSpec.BrandReduceMs);
            driver.SetInterpolator(AnimatorUtil.StandardInterp);
            target = 1f;
        }
        driver.Update += (_, e) =>
        {
            if (_owner.Generation != gen || !IsAttachedToWindow)
                return;
            var value = (float)(e.Animation?.AnimatedValue ?? target);
            if (policy == MotionPolicy.Full)
                _t = value;
            else
            {
                _t = 1f;
                _wordmarkAlpha = value;
            }
            Invalidate();
        };
        _brandAnim = driver;
        var started = AnimatorUtil.Start(driver, _owner, gen, () =>
        {
            if (_owner.Generation != gen)
                return;
            if (ReferenceEquals(_brandAnim, driver))
                _brandAnim = null;
            _t = 1f;
            _wordmarkAlpha = 1f;
            Invalidate();
        });
        if (!started)
        {
            _brandAnim = null;
            _t = 1f;
            _wordmarkAlpha = 1f;
            Invalidate();
        }
    }

    /// <summary>
    /// 等待本地数据时的动态状态：图标仍居中、字标不消失；只让朱砂后签探出/收拢与下方七格周波持续。
    /// 仅 Full 注册一个 2.2s 循环 ValueAnimator；Reduced/LowEnd/Off 保持确定性静态帧，无计时器/线程。
    /// </summary>
    public void ShowSkeleton()
    {
        _loading = true;
        _t = 1f;
        _wordmarkAlpha = 1f;
        StopAnimators();
        _loopPhase = 1f;
        if (FullMotion)
        {
            _loopPhase = 0f;
            var gen = _owner.Next();
            var loop = ValueAnimator.OfFloat(0f, 1f) ?? throw new InvalidOperationException("ValueAnimator unavailable");
            loop.SetDuration(LoadingLoopMs);
            loop.RepeatCount = ValueAnimator.Infinite;
            loop.RepeatMode = ValueAnimatorRepeatMode.Restart;
            loop.SetInterpolator(new global::Android.Views.Animations.LinearInterpolator());
            loop.Update += (_, e) =>
            {
                if (_owner.Generation != gen || !IsAttachedToWindow)
                    return;
                _loopPhase = (float)(e.Animation?.AnimatedValue ?? 0f);
                Invalidate();
            };
            _loopAnim = loop;
            if (!AnimatorUtil.Start(loop, _owner, gen))
                _loopAnim = null;
        }
        Invalidate();
    }

    /// <summary>退出：完整 140ms exit 曲线，减少动态/低端 80ms 仅透明度，关闭即时。由 BootAsync 等待固定时长后移除。</summary>
    public void BeginFadeOut(int durationMs)
    {
        StopAnimators();
        if (durationMs <= 0)
        {
            Alpha = 0f;
            return;
        }
        var gen = _owner.Next();
        var from = Alpha;
        var fade = ValueAnimator.OfFloat(from, 0f) ?? throw new InvalidOperationException("ValueAnimator unavailable");
        fade.SetDuration(durationMs);
        fade.SetInterpolator(AnimatorUtil.ExitInterp);
        var exitShift = Policy == MotionPolicy.Full ? UiKit.Dpf(3) : 0f;
        fade.Update += (_, e) =>
        {
            if (_owner.Generation != gen || Handle == IntPtr.Zero)
                return;
            var alpha = (float)(e.Animation?.AnimatedValue ?? 0f);
            Alpha = alpha;
            if (exitShift > 0f && from > 0.001f)
                TranslationY = -exitShift * (1f - alpha / from);
        };
        _fadeAnim = fade;
        AnimatorUtil.Start(fade, _owner, gen, () =>
        {
            if (_owner.Generation != gen)
                return;
            if (ReferenceEquals(_fadeAnim, fade))
                _fadeAnim = null;
        });
    }

    public void StopAnimators()
    {
        _owner.Invalidate();
        AnimatorUtil.CancelAndDispose(ref _brandAnim);
        AnimatorUtil.CancelAndDispose(ref _loopAnim);
        AnimatorUtil.CancelAndDispose(ref _fadeAnim);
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
        canvas.DrawColor(_colBg);
        DrawBrand(canvas);
    }

    // ---------------- 中轴品牌帧（v5 双签落印） ----------------

    /// <summary>以整窗 DecorView 的中点为基准反算局部绘制坐标，而不是假设自身 Width/Height 关于屏幕对称。</summary>
    private void ResolveWindowCenter(out float cx, out float centerY)
    {
        cx = Width / 2f;
        centerY = Height / 2f;
        var window = RootView;
        if (window == null || window.Width <= 0 || window.Height <= 0)
            return;
        GetLocationInWindow(_windowLocation);
        cx = window.Width / 2f - _windowLocation[0];
        centerY = window.Height / 2f - _windowLocation[1];
    }

    private void DrawBrand(Canvas canvas)
    {
        // v1.5: 本 View 的局部中心不一定是屏幕中心——业务根带系统栏/IME padding，且状态栏与导航栏高度通常不对称。
        // 将 DecorView 的整窗中心换算到当前 View 的局部坐标；图标底纸、探出的后签、对勾与波纹全部共用这一中轴。
        ResolveWindowCenter(out var cx, out var centerY);
        bool full = FullMotion;
        float elapsedMs = _t * MotionSpec.BrandIntroMs;
        float visible = UiKit.Dpf(116f);
        // v6：先按实际字体墨迹边界量出整组标志，再把整组的中点（不是图标自己的中点）放到整窗中心。
        // 底部始终预留七格信号位，品牌帧与加载骨架使用同一位置，接续时不跳动。
        float tileHalf = visible * DaymarkArt.TileHalfRatio;
        _text.SetTypeface(_sansBold);
        _text.TextSize = UiKit.Dpf(25f);
        _text.TextAlign = Paint.Align.Left;
        _text.GetTextBounds("CheckinHub", 0, 10, _bounds);
        float wordTop = tileHalf + UiKit.Dpf(13f);
        float wordBaselineFromCenter = wordTop - _bounds.Top;
        float wordBottom = wordTop + _bounds.Height();
        _text.SetTypeface(_sans);
        _text.TextSize = UiKit.Dpf(11.5f);
        _text.GetTextBounds(_caption, 0, _caption.Length, _bounds);
        float captionTop = wordBottom + UiKit.Dpf(8f);
        float captionBaselineFromCenter = captionTop - _bounds.Top;
        float captionBottom = captionTop + _bounds.Height();
        float signalHeight = UiKit.Dpf(4f);
        float signalTopFromCenter = captionBottom + UiKit.Dpf(8f);
        float lockupBottom = signalTopFromCenter + signalHeight;
        centerY += (tileHalf - lockupBottom) / 2f;
        float outerAlpha = 1f;
        float emblemScale = 1f;
        float rear = 1f;
        float front = 1f;
        float check = 1f;
        if (full)
        {
            if (!_loading)
            {
                outerAlpha = Ease(Local(elapsedMs, 0f, 120f));
                // 只做一次克制收束，终态严格 1.0；无弹跳/过冲。
                emblemScale = 0.90f + 0.10f * Ease(Local(elapsedMs, 0f, 420f));
                rear = Ease(Local(elapsedMs, 0f, 250f));
                front = Ease(Local(elapsedMs, 90f, 270f));
                check = Ease(Local(elapsedMs, 280f, 240f));
            }
            else
            {
                // 后签像整理中的一叠日签从左后方探出再退回；周期首尾导数连续，无重置闪烁。
                float wave = 0.5f - 0.5f * (float)Math.Cos(2.0 * Math.PI * _loopPhase);
                rear = 0.55f + 0.45f * wave;
            }
        }
        DaymarkArt.Draw(canvas, cx, centerY, visible, alpha: outerAlpha, scale: emblemScale,
            frameProgress: rear, barProgress: check, settleProgress: front, bloomAlpha: 1f);

        float wordT = full ? Ease(Local(elapsedMs, 190f, 270f)) : _wordmarkAlpha;
        float wordOffset = full && !_loading ? (1f - wordT) * UiKit.Dpf(6) : 0f;
        float wordBaseline = centerY + wordBaselineFromCenter + wordOffset;
        int wordAlpha = (int)(255 * Math.Clamp(wordT, 0f, 1f));
        DrawWordmark(canvas, cx, wordBaseline, wordAlpha);

        _text.Alpha = wordAlpha;
        _text.SetTypeface(_sans);
        _text.TextSize = UiKit.Dpf(11.5f);
        _text.Color = _colText2;
        _text.TextAlign = Paint.Align.Center;
        float captionBaseline = centerY + captionBaselineFromCenter;
        canvas.DrawText(_caption, cx, captionBaseline, _text);
        _text.Alpha = 255;

        if (_loading)
            DrawDayRhythm(canvas, cx, centerY + signalTopFromCenter);
    }

    /// <summary>七格不是虚假进度百分比，只表示今天仍在载入：一列呼吸的日签波纹，周而复始但幅度克制。</summary>
    private void DrawDayRhythm(Canvas canvas, float cx, float top)
    {
        float cellW = UiKit.Dpf(15f);
        float cellH = UiKit.Dpf(4f);
        float gap = UiKit.Dpf(4f);
        float totalW = 7f * cellW + 6f * gap;
        float startX = cx - totalW / 2f;
        _fill.SetShader(null);
        _fill.SetStyle(Paint.Style.Fill);
        for (var i = 0; i < 7; i++)
        {
            float intensity = 0f;
            if (FullMotion)
            {
                double angle = 2.0 * Math.PI * (_loopPhase - i * 0.085);
                intensity = 0.5f + 0.5f * (float)Math.Cos(angle);
            }
            int alpha = (int)(255f * (0.24f + 0.76f * intensity));
            _fill.Color = Color.Argb(alpha, _colAccent.R, _colAccent.G, _colAccent.B);
            float left = startX + i * (cellW + gap);
            _rect.Set(left, top, left + cellW, top + cellH);
            canvas.DrawRoundRect(_rect, cellH / 2f, cellH / 2f, _fill);
        }
    }

    private static float Local(float elapsedMs, float startMs, float durationMs)
    {
        if (durationMs <= 0f)
            return elapsedMs >= startMs ? 1f : 0f;
        return Math.Clamp((elapsedMs - startMs) / durationMs, 0f, 1f);
    }

    // 统一次级曲线：进入用 MotionSpec.Enter，不在 Canvas 自绘里另造 cubic-out。
    private static float Ease(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return AnimatorUtil.EnterInterp.GetInterpolation(t);
    }

    private void DrawWordmark(Canvas canvas, float cx, float baseline, int alpha)
    {
        _text.SetTypeface(_sansBold);
        _text.TextSize = UiKit.Dpf(25f);
        _text.TextAlign = Paint.Align.Left;
        _text.SetShadowLayer(0f, 0f, 0f, Color.Transparent);
        const string left = "Checkin";
        const string right = "Hub";
        float lw = _text.MeasureText(left);
        float rw = _text.MeasureText(right);
        float start = cx - (lw + rw) / 2f;
        _text.Alpha = alpha;
        _text.Color = _colText;
        canvas.DrawText(left, start, baseline, _text);
        _text.Color = _colAccent;
        canvas.DrawText(right, start + lw, baseline, _text);
        _text.Alpha = 255;
        _text.TextAlign = Paint.Align.Center;
    }

    protected override void OnAttachedToWindow()
    {
        base.OnAttachedToWindow();
    }
}
