using Android.Animation;
using Android.Content;
using Android.Graphics;
using Android.Views;
using CheckinHub.Core.Models;

namespace CheckinHub.Android.Ui;

/// <summary>
/// 启动首屏 Motion v3 / 品牌 v4：暖纸票根上的三叶合签依次落位（松墨两叶 → 朱砂一叶 → 共同枢纽留白），
/// 随后字标与七格日签收束；无极光、无模糊、无渐变背景。所有 ValueAnimator 都登记在 MotionOwner 票据下，
/// 离屏/取消/重建会作废旧代次；骨架只在本地读取超过品牌帧仍未完成时出现。
/// </summary>
public sealed class LaunchView : View
{
    private readonly Paint _fill = new(PaintFlags.AntiAlias);
    private readonly Paint _stroke = new(PaintFlags.AntiAlias);
    private readonly Paint _text = new(PaintFlags.AntiAlias);
    private readonly Typeface _sansBold = UiKit.Sans(true);
    private readonly Typeface _sans = UiKit.Sans(false);
    private readonly Typeface _mono = UiKit.Mono(false);
    private readonly RectF _rect = new();
    private readonly Color _colBg;
    private readonly Color _colSurface;
    private readonly Color _colAccent;
    private readonly Color _colAccentInk;
    private readonly Color _colLineStrong;
    private readonly Color _colText;
    private readonly Color _colText2;
    private readonly Color _colText3;
    private readonly Color _colSkeleton;
    private readonly string _dateText;
    private readonly MotionOwner _owner = new();
    private ValueAnimator? _brandAnim;
    private ValueAnimator? _skeletonAnim;
    private ValueAnimator? _fadeAnim;
    private float _t;
    private float _wordmarkAlpha = 1f;
    private float _skeletonBreath = 1f;
    private bool _skeleton;
    private bool _motionEnabled = true;
    private string _caption = "正在整理今日日签";

    private MotionPolicy Policy => !_motionEnabled ? MotionPolicy.Off : UiKit.MotionMode;
    private bool FullMotion => Policy == MotionPolicy.Full;

    /// <summary>品牌帧预算：完整 540ms；减少动态 100ms 仅透明度；低端静态 160ms 停驻；关闭直接交接。</summary>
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
        _colSurface = Palette.Surface;
        _colAccent = Palette.Accent;
        _colAccentInk = Palette.AccentInk;
        _colLineStrong = Palette.LineStrong;
        _colText = Palette.Text;
        _colText2 = Palette.Text2;
        _colText3 = Palette.Text3;
        _colSkeleton = Palette.Skeleton;
        var now = DateTimeOffset.Now;
        _dateText = $"{now.Month}月{now.Day}日 {WeekName(now.DayOfWeek)}";
        _stroke.SetStyle(Paint.Style.Stroke);
        _stroke.StrokeJoin = Paint.Join.Round;
        _stroke.StrokeCap = Paint.Cap.Round;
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
            _skeletonBreath = 1f;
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
        _skeleton = false;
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
            // Reduced：图形与字标都已经是静态终态，只让字标透明度在 100ms 内接上。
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
            {
                _t = value;
            }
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

    /// <summary>LM03：仅完整模式给静态骨架整体 1.4s、0.72–1.0 的轻微呼吸；减少动态/低端/关闭保持静止。</summary>
    public void ShowSkeleton()
    {
        _skeleton = true;
        _t = 1f;
        StopAnimators();
        _skeletonBreath = 1f;
        if (FullMotion)
        {
            _skeletonBreath = 0.72f;
            var gen = _owner.Next();
            var breath = ValueAnimator.OfFloat(0f, 1f) ?? throw new InvalidOperationException("ValueAnimator unavailable");
            breath.SetDuration(1400);
            breath.RepeatCount = ValueAnimator.Infinite;
            breath.RepeatMode = ValueAnimatorRepeatMode.Reverse;
            breath.SetInterpolator(new global::Android.Views.Animations.LinearInterpolator());
            breath.Update += (_, e) =>
            {
                if (_owner.Generation != gen || !IsAttachedToWindow)
                    return;
                var p = (float)(e.Animation?.AnimatedValue ?? 0f);
                _skeletonBreath = 0.72f + 0.28f * p;
                Invalidate();
            };
            _skeletonAnim = breath;
            if (!AnimatorUtil.Start(breath, _owner, gen))
                _skeletonAnim = null;
        }
        Invalidate();
    }

    /// <summary>退出非对称：完整 140ms exit 曲线，减少动态/低端 80ms 仅透明度，关闭即时。由 BootAsync 等待固定时长后移除。</summary>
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
        // 完整档退出只上提 3dp（比进入的 6dp 更小、更快）；减少动态/低端没有位移。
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
        AnimatorUtil.CancelAndDispose(ref _skeletonAnim);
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
        if (_skeleton)
            DrawSkeleton(canvas);
        else
            DrawBrand(canvas);
    }

    // ---------------- LM01 品牌帧（v4 三叶合签） ----------------

    private void DrawBrand(Canvas canvas)
    {
        float w = Width;
        float h = Height;
        float cx = w / 2f;
        float centerY = h * 0.39f;
        float elapsedMs = _t * MotionSpec.BrandIntroMs;
        float visible = UiKit.Dpf(88);
        bool full = FullMotion;
        if (full)
        {
            // 0–360ms 票根轻落：只做 alpha + 一次收束 scale（.94→1），不做弹跳。
            float tileAlpha = Local(elapsedMs, 0f, 160f);
            float motifScale = 0.94f + 0.06f * Ease(Local(elapsedMs, 0f, 360f));
            // 两片松墨叶先展开；中心留白打开；朱砂叶延迟到 200ms 才落笔，成为唯一重音。
            DaymarkArt.Draw(canvas, cx, centerY, visible,
                alpha: tileAlpha, scale: motifScale,
                frameProgress: Ease(Local(elapsedMs, 40f, 240f)),
                barProgress: Ease(Local(elapsedMs, 100f, 220f)),
                settleProgress: Ease(Local(elapsedMs, 200f, 220f)), bloomAlpha: 1f);
        }
        else
        {
            DaymarkArt.Draw(canvas, cx, centerY, visible, alpha: 1f, scale: 1f);
        }

        // 260–540ms 字标、日期、说明沿同一纵轴轻轻上移 6dp 落位。
        float wordT = full ? Ease(Local(elapsedMs, 260f, 280f)) : _wordmarkAlpha;
        float wordOffset = full ? (1f - wordT) * UiKit.Dpf(6) : 0f;
        float wordBaseline = centerY + visible * 0.5f + UiKit.Dpf(40) + wordOffset;
        DrawWordmark(canvas, cx, wordBaseline, (int)(255 * Math.Clamp(wordT, 0f, 1f)));

        _text.Alpha = (int)(255 * Math.Clamp(wordT, 0f, 1f));
        _text.SetTypeface(_mono);
        _text.TextSize = UiKit.Dpf(11f);
        _text.Color = _colText3;
        _text.TextAlign = Paint.Align.Center;
        canvas.DrawText(_dateText, cx, wordBaseline + UiKit.Dpf(22), _text);

        _text.SetTypeface(_sans);
        _text.TextSize = UiKit.Dpf(11.5f);
        _text.Color = _colText2;
        float captionBaseline = wordBaseline + UiKit.Dpf(62);
        canvas.DrawText(_caption, cx, captionBaseline, _text);
        _text.Alpha = 255;

        // 310–534ms：七格日签按 24ms 步距、单格 80ms 落位；仅今日格以主题强调色填实。
        // 每格只动 scale(.92→1) 与 y(4dp→0)，今日以外不做延迟强调。
        float cellW = UiKit.Dpf(18);
        float cellH = UiKit.Dpf(24);
        float gap = UiKit.Dpf(6);
        float totalW = 7 * cellW + 6 * gap;
        float startX = cx - totalW / 2f;
        float top = captionBaseline + UiKit.Dpf(18);
        var todayIndex = ((int)DateTime.Today.DayOfWeek + 6) % 7;
        for (var i = 0; i < 7; i++)
        {
            float localT = full ? Local(elapsedMs, 310f + i * 24f, 80f) : 1f;
            if (localT <= 0f)
                continue;
            float eased = Ease(localT);
            float scale = 0.92f + 0.08f * eased;
            float x = startX + i * (cellW + gap) + cellW * (1f - scale) / 2f;
            float y = top + (1f - eased) * UiKit.Dpf(4) + cellH * (1f - scale) / 2f;
            float cw = cellW * scale;
            float ch = cellH * scale;
            _rect.Set(x, y, x + cw, y + ch);
            var isToday = i == todayIndex;
            Color fill;
            Color stroke;
            Color checkColor;
            if (isToday)
            {
                fill = Palette.Alpha(_colAccent, eased);
                stroke = fill;
                checkColor = Palette.Alpha(_colAccentInk, eased);
            }
            else
            {
                fill = Palette.Alpha(_colSurface, eased);
                stroke = Palette.Alpha(_colLineStrong, eased);
                checkColor = Color.Transparent;
            }

            _fill.Color = fill;
            _fill.SetStyle(Paint.Style.Fill);
            canvas.DrawRoundRect(_rect, UiKit.Dpf(4.5f), UiKit.Dpf(4.5f), _fill);
            _stroke.Color = stroke;
            _stroke.StrokeWidth = UiKit.Dpf(1);
            _stroke.StrokeCap = Paint.Cap.Butt;
            canvas.DrawRoundRect(_rect, UiKit.Dpf(4.5f), UiKit.Dpf(4.5f), _stroke);
            if (isToday)
            {
                _stroke.Color = checkColor;
                _stroke.StrokeWidth = UiKit.Dpf(1.8f);
                _stroke.StrokeCap = Paint.Cap.Round;
                float mx = _rect.Left + cw * 0.26f;
                float my = _rect.Top + ch * 0.54f;
                canvas.DrawLine(mx, my, _rect.Left + cw * 0.44f, my + ch * 0.16f, _stroke);
                canvas.DrawLine(_rect.Left + cw * 0.44f, my + ch * 0.16f, _rect.Left + cw * 0.76f, _rect.Top + ch * 0.34f, _stroke);
            }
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
        _text.TextSize = UiKit.Dpf(22f);
        _text.TextAlign = Paint.Align.Left;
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

    // ---------------- LM03 同构骨架 ----------------

    private void DrawSkeleton(Canvas canvas)
    {
        float w = Width;
        float left = UiKit.Dpf(16);
        float cardW = Math.Max(UiKit.Dpf(200), w - UiKit.Dpf(32));
        float top = UiKit.Dpf(16);
        var breath = Math.Clamp(_skeletonBreath, 0.62f, 1f);

        // 顶部栏骨架
        FillCircle(canvas, left + UiKit.Dpf(16), top + UiKit.Dpf(18), UiKit.Dpf(15), SkeletonColor(breath));
        DrawBar(canvas, left + UiKit.Dpf(42), top + UiKit.Dpf(12), UiKit.Dpf(112), UiKit.Dpf(9), breath);
        DrawBar(canvas, w - left - UiKit.Dpf(46), top + UiKit.Dpf(12), UiKit.Dpf(46), UiKit.Dpf(9), breath);

        // 日签卡骨架
        float dayTop = top + UiKit.Dpf(52);
        float dayH = UiKit.Dpf(128);
        _rect.Set(left, dayTop, left + cardW, dayTop + dayH);
        DrawRoundedRect(canvas, _rect, UiKit.Dpf(16), _colSurface, Palette.Alpha(_colLineStrong, 0.5f * breath), UiKit.Dpf(1));
        FillCircle(canvas, left + UiKit.Dpf(14) + UiKit.Dpf(28), dayTop + UiKit.Dpf(14) + UiKit.Dpf(28), UiKit.Dpf(27), SkeletonColor(breath));
        DrawBar(canvas, left + UiKit.Dpf(82), dayTop + UiKit.Dpf(18), cardW * 0.38f, UiKit.Dpf(10), breath);
        DrawBar(canvas, left + UiKit.Dpf(82), dayTop + UiKit.Dpf(36), cardW * 0.26f, UiKit.Dpf(8), breath);
        float cellW = UiKit.Dpf(12);
        float gap = UiKit.Dpf(3);
        float cellsStart = left + cardW - UiKit.Dpf(16) - (7 * cellW + 6 * gap);
        for (var i = 0; i < 7; i++)
        {
            _rect.Set(cellsStart + i * (cellW + gap), dayTop + UiKit.Dpf(18),
                cellsStart + i * (cellW + gap) + cellW, dayTop + UiKit.Dpf(18) + UiKit.Dpf(18));
            DrawRoundedRect(canvas, _rect, UiKit.Dpf(4.5f), SkeletonColor(breath), null, 0);
        }

        DrawBar(canvas, left + UiKit.Dpf(16), dayTop + UiKit.Dpf(88), cardW * 0.58f, UiKit.Dpf(7), breath);
        for (var i = 0; i < 4; i++)
        {
            float sx = left + UiKit.Dpf(16) + i * (cardW - UiKit.Dpf(32)) / 4f;
            FillCircle(canvas, sx + UiKit.Dpf(3), dayTop + UiKit.Dpf(110), UiKit.Dpf(3), SkeletonColor(breath));
            DrawBar(canvas, sx + UiKit.Dpf(11), dayTop + UiKit.Dpf(106), UiKit.Dpf(30), UiKit.Dpf(7), breath);
        }

        // 账号面板骨架
        float panelTop = dayTop + dayH + UiKit.Dpf(12);
        float panelH = UiKit.Dpf(190);
        _rect.Set(left, panelTop, left + cardW, panelTop + panelH);
        DrawRoundedRect(canvas, _rect, UiKit.Dpf(16), _colSurface, Palette.Alpha(_colLineStrong, 0.5f * breath), UiKit.Dpf(1));
        for (var i = 0; i < 3; i++)
        {
            float rowTop = panelTop + UiKit.Dpf(22) + i * UiKit.Dpf(56);
            _rect.Set(left + UiKit.Dpf(14), rowTop, left + UiKit.Dpf(14) + UiKit.Dpf(24), rowTop + UiKit.Dpf(24));
            DrawRoundedRect(canvas, _rect, UiKit.Dpf(7), SkeletonColor(breath), null, 0);
            DrawBar(canvas, left + UiKit.Dpf(48), rowTop + UiKit.Dpf(2), cardW * 0.42f, UiKit.Dpf(9), breath);
            DrawBar(canvas, left + UiKit.Dpf(48), rowTop + UiKit.Dpf(16), cardW * 0.56f, UiKit.Dpf(7), breath);
            _rect.Set(left + cardW - UiKit.Dpf(16) - UiKit.Dpf(48), rowTop + UiKit.Dpf(4),
                left + cardW - UiKit.Dpf(16), rowTop + UiKit.Dpf(4) + UiKit.Dpf(18));
            DrawRoundedRect(canvas, _rect, UiKit.Dpf(9), SkeletonColor(breath), null, 0);
        }

        _text.SetTypeface(_sans);
        _text.TextSize = UiKit.Dpf(10.5f);
        _text.Color = _colText3;
        _text.Alpha = (int)(255 * breath);
        _text.TextAlign = Paint.Align.Center;
        canvas.DrawText("正在载入本地数据…", w / 2f, panelTop + panelH + UiKit.Dpf(26), _text);
        _text.Alpha = 255;
    }

    private Color SkeletonColor(float breath)
        => Palette.Alpha(_colSkeleton, 0.82f * breath);

    private void DrawBar(Canvas canvas, float left, float top, float width, float height, float breath)
    {
        _rect.Set(left, top, left + width, top + height);
        DrawRoundedRect(canvas, _rect, height / 2f, SkeletonColor(breath), null, 0);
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
