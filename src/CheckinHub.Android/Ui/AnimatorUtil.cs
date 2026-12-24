using Android.Animation;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Views.Animations;
using Path = Android.Graphics.Path;

namespace CheckinHub.Android.Ui;

/// <summary>动画器安全释放：先置空引用再取消/释放，吞掉已释放/已分离后的取消异常，避免 ObjectDisposedException 崩溃。</summary>
public static class AnimatorUtil
{
    /// <summary>Decel-1：cubic-bezier(.22,1,.36,1)，动效 v2 的一次性收束曲线。</summary>
    public static readonly IInterpolator Decel1 = new PathInterpolator(0.22f, 1f, 0.36f, 1f);

    /// <summary>完整动效：设置开启且非低端机。</summary>
    public static bool FullMotion => UiKit.MotionEnabled && !UiKit.LowEndDevice;

    /// <summary>氛围/循环动效是否允许（完整模式）。</summary>
    public static bool Ambient => FullMotion;

    /// <summary>
    /// 三档时长：完整用 fullMs；低端机压缩到 lowMs（默认 100ms 的 alpha）；关闭动效为 0（瞬时）。
    /// </summary>
    public static int Ms(int fullMs, int lowMs = 100)
    {
        if (!UiKit.MotionEnabled)
            return 0;
        if (UiKit.LowEndDevice)
            return Math.Min(fullMs, Math.Max(1, lowMs));
        return fullMs;
    }

    public static void CancelAndDispose(ref ValueAnimator? animator)
    {
        var target = animator;
        animator = null;
        CancelAndDispose(target);
    }

    // ValueAnimator 是 Java 对象，启动后只由托管字段引用时可能先被释放，随后结束回调/取消就会命中 disposed。
    // 运行期间由这里强持有；结束或取消时先摘除再释放。整个应用只应在 UI 线程调用。
    private sealed class AnimationLease
    {
        public Action? OnFinished;
    }

    private static readonly Dictionary<ValueAnimator, AnimationLease> Running =
        new(ReferenceEqualityComparer.Instance);

    /// <summary>所有一次性/循环 ValueAnimator 的唯一启动入口：登记强引用，结束回调只触发一次。</summary>
    public static bool Start(ValueAnimator? animator, Action? onFinished = null)
    {
        if (animator == null)
            return false;
        if (Running.ContainsKey(animator))
            return false;
        var lease = new AnimationLease { OnFinished = onFinished };
        Running[animator] = lease;
        animator.AnimationEnd += (_, _) => ReleaseAnimation(animator);
        try
        {
            animator.Start();
            return true;
        }
        catch
        {
            // 启动失败不把对象永久留在强引用表；此时原生动画并未运行，不调用结束回调。
            Running.Remove(animator);
            SafeDispose(animator);
            return false;
        }
    }

    private static void ReleaseAnimation(ValueAnimator animator)
    {
        if (!Running.Remove(animator, out var lease))
            return;
        var callback = lease.OnFinished;
        lease.OnFinished = null;
        if (callback != null)
        {
            try { callback(); }
            catch { /* 已完成回调的异常不能从动画线程泄漏；状态由提交定时器/下一帧兜底。 */ }
        }

        SafeDispose(animator);
    }

    private static void SafeDispose(ValueAnimator animator)
    {
        try { animator.Dispose(); }
        catch { /* 已释放 */ }
    }

    public static void CancelAndDispose(ValueAnimator? animator)
    {
        if (animator == null)
            return;
        // 先摘除，Cancel 触发的旧 AnimationEnd 不会再落回已取消的回调。
        Running.Remove(animator);
        try
        {
            animator.Cancel();
        }
        catch
        {
            // 已释放/已分离的动画器
        }

        SafeDispose(animator);
    }

    /// <summary>Activity 销毁时收尾本进程 UI 线程上仍被登记的动画器。</summary>
    public static void CancelAll()
    {
        var pending = Running.Keys.ToArray();
        foreach (var animator in pending)
            CancelAndDispose(animator);
    }

    /// <summary>安全取消视图上的 ViewPropertyAnimator（不保存 C# 包装，避免引用已释放对象）。</summary>
    public static void CancelView(View? view)
    {
        if (view == null)
            return;
        try
        {
            view.Animate()?.Cancel();
        }
        catch
        {
            // 已分离/已释放视图
        }
    }

    /// <summary>
    /// 容器淡入（可带少量上移）。完整：fullMs + fromYDp；低端机：≤lowMs alpha 无位移；关闭：直接显示。
    /// 只动 alpha / translationY，不触发布局。
    /// </summary>
    public static void FadeIn(View? view, int fullMs, float fromYDp = 0f, int lowMs = 100, int delayMs = 0)
    {
        if (view == null)
            return;
        CancelView(view);
        if (!UiKit.MotionEnabled)
        {
            view.Alpha = 1f;
            view.TranslationY = 0f;
            return;
        }

        if (!view.IsAttachedToWindow)
        {
            // 视图尚未挂载（例如刚构建的页面区块）：挂载后再执行淡入，避免对分离视图启动动画。
            view.Alpha = 0f;
            view.TranslationY = fromYDp > 0f && !UiKit.LowEndDevice ? UiKit.Dpf(fromYDp) : 0f;
            view.Post(() =>
            {
                if (view.IsAttachedToWindow)
                    FadeIn(view, fullMs, fromYDp, lowMs, delayMs);
                else
                {
                    view.Alpha = 1f;
                    view.TranslationY = 0f;
                }
            });
            return;
        }

        if (UiKit.LowEndDevice || fromYDp <= 0f)
        {
            view.Alpha = 0f;
            view.TranslationY = 0f;
            var duration = UiKit.LowEndDevice ? Math.Min(fullMs, Math.Max(1, lowMs)) : fullMs;
            try
            {
                var anim = view.Animate()?.Alpha(1f).SetDuration(duration);
                if (anim != null)
                {
                    anim.SetInterpolator(Decel1);
                    if (delayMs > 0)
                        anim.SetStartDelay(delayMs);
                    anim.Start();
                }
                else
                {
                    view.Alpha = 1f;
                }
            }
            catch
            {
                view.Alpha = 1f;
            }
            return;
        }

        view.Alpha = 0f;
        view.TranslationY = UiKit.Dpf(fromYDp);
        try
        {
            var anim = view.Animate()?.Alpha(1f).TranslationY(0f).SetDuration(fullMs);
            if (anim != null)
            {
                anim.SetInterpolator(Decel1);
                if (delayMs > 0)
                    anim.SetStartDelay(delayMs);
                anim.Start();
            }
            else
            {
                view.Alpha = 1f;
                view.TranslationY = 0f;
            }
        }
        catch
        {
            view.Alpha = 1f;
            view.TranslationY = 0f;
        }
    }

    /// <summary>只做 alpha 过渡（完整/低端均按 Ms；关闭瞬时）。</summary>
    public static void FadeTo(View? view, float targetAlpha, int fullMs, int lowMs = 100, Action? completed = null)
    {
        if (view == null)
        {
            completed?.Invoke();
            return;
        }
        CancelView(view);
        var duration = Ms(fullMs, lowMs);
        if (duration <= 0 || !view.IsAttachedToWindow)
        {
            view.Alpha = targetAlpha;
            completed?.Invoke();
            return;
        }

        try
        {
            var anim = view.Animate()?.Alpha(targetAlpha).SetDuration(duration);
            if (anim == null)
            {
                view.Alpha = targetAlpha;
                completed?.Invoke();
                return;
            }

            anim.SetInterpolator(Decel1);
            if (completed != null)
            {
                view.PostDelayed(() =>
                {
                    // 状态收束用定时器提交，不依赖动画结束回调（动画被打断/掉帧时也正确）。
                    completed();
                }, duration);
            }
            anim.Start();
        }
        catch
        {
            view.Alpha = targetAlpha;
            completed?.Invoke();
        }
    }

    /// <summary>背景/芯片选中态交叉淡入：完整 140ms；低端 ≤100ms；关闭瞬时。</summary>
    public static void FadeDrawableIn(Drawable? drawable, int fullMs = 140, int lowMs = 100)
    {
        if (drawable == null)
            return;
        if (!UiKit.MotionEnabled)
        {
            try { drawable.Alpha = 255; } catch { }
            return;
        }
        var duration = UiKit.LowEndDevice ? Math.Min(fullMs, Math.Max(1, lowMs)) : fullMs;
        try
        {
            drawable.Alpha = 0;
        }
        catch
        {
            return;
        }

        var animator = ValueAnimator.OfInt(0, 255);
        animator.SetDuration(duration);
        animator.SetInterpolator(Decel1);
        animator.Update += (_, e) =>
        {
            try
            {
                if (drawable != null)
                    drawable.Alpha = (int)(e.Animation?.AnimatedValue ?? 255);
            }
            catch
            {
                // 视图已分离/背景已释放
            }
        };
        if (!Start(animator))
        {
            try { drawable.Alpha = 255; } catch { }
        }
    }
}

/// <summary>
/// 日印（Daymark）自绘：与 docs/design/app-icon-v3 同一几何与配色（108 viewBox，可见区 72×72）。
/// 静态缓存 Paint/Path/Gradient，OnDraw 中不分配对象；供启动帧、落定印章、空状态共用。
/// </summary>
public static class DaymarkArt
{
    private static readonly Paint FramePaint = new(PaintFlags.AntiAlias);
    private static readonly Paint BarPaint = new(PaintFlags.AntiAlias);
    private static readonly Paint SettlePaint = new(PaintFlags.AntiAlias);
    private static readonly Paint BloomPaint = new(PaintFlags.AntiAlias);
    private static readonly Paint EndGlowPaint = new(PaintFlags.AntiAlias);
    private static readonly RectF FrameRect = new(38f, 32f, 70f, 76f);
    private static readonly Path SettlePath = new();
    private const int FrameColors = unchecked((int)0xFF9DF9EC);
    private const int Teal = unchecked((int)0xFF5FE3CE);
    private const int Sky = unchecked((int)0xFF62C8FF);
    private const int SkySoft = unchecked((int)0xFF6CC8FF);
    private const int BarMid = unchecked((int)0xFF8CECD8);
    private const int Amber = unchecked((int)0xFFF5C76A);
    private const int SettleStart = unchecked((int)0xFFA8FCEE);

    static DaymarkArt()
    {
        FramePaint.SetStyle(Paint.Style.Stroke);
        FramePaint.StrokeWidth = 6f;
        FramePaint.SetShader(new LinearGradient(38f, 31f, 72f, 78f,
            new[] { FrameColors, Teal, Sky }, new[] { 0f, 0.46f, 1f }, Shader.TileMode.Clamp!));

        BarPaint.SetStyle(Paint.Style.Stroke);
        BarPaint.StrokeWidth = 6f;
        BarPaint.StrokeCap = Paint.Cap.Round;
        BarPaint.SetShader(new LinearGradient(38f, 54f, 79f, 54f,
            new[] { FrameColors, Teal, BarMid, Amber }, new[] { 0f, 0.5f, 0.8f, 1f }, Shader.TileMode.Clamp!));

        SettlePaint.SetStyle(Paint.Style.Fill);
        SettlePaint.SetShader(new LinearGradient(42f, 57f, 66f, 73f,
            new[] { SettleStart, Teal, SkySoft }, new[] { 0f, 0.45f, 1f }, Shader.TileMode.Clamp!));

        BloomPaint.SetStyle(Paint.Style.Fill);
        BloomPaint.SetShader(new RadialGradient(54f, 55f, 34f,
            new int[] { unchecked((int)0x265FE3CE), unchecked((int)0x0F5FE3CE), unchecked((int)0x005FE3CE) },
            new float[] { 0f, 0.55f, 1f }, Shader.TileMode.Clamp!));

        EndGlowPaint.SetStyle(Paint.Style.Fill);
        EndGlowPaint.Color = Color.ParseColor("#F5C76A");

        SettlePath.MoveTo(41f, 54f);
        SettlePath.LineTo(67f, 54f);
        SettlePath.LineTo(67f, 67.6f);
        SettlePath.QuadTo(67f, 73f, 61.6f, 73f);
        SettlePath.LineTo(46.4f, 73f);
        SettlePath.QuadTo(41f, 73f, 41f, 67.6f);
        SettlePath.Close();
    }

    /// <summary>
    /// 绘制日印。visibleSize 为中央 72×72 可见区映射到的像素尺寸（例如 94dp）。
    /// frameProgress: 外框/透明度；barProgress: 中横从左到右描出；settleProgress: 下格微亮；bloomAlpha: 背景柔光。
    /// </summary>
    public static void Draw(
        Canvas canvas,
        float cx,
        float cy,
        float visibleSize,
        float alpha = 1f,
        float scale = 1f,
        float frameProgress = 1f,
        float barProgress = 1f,
        float settleProgress = 1f,
        float bloomAlpha = 1f)
    {
        if (visibleSize <= 0f || alpha <= 0.001f)
            return;
        float a = Math.Clamp(alpha, 0f, 1f);
        float s = visibleSize / 72f * Math.Clamp(scale, 0.01f, 2f);
        canvas.Save();
        canvas.Translate(cx, cy);
        canvas.Scale(s, s);
        canvas.Translate(-54f, -54f);

        if (bloomAlpha > 0.001f)
        {
            BloomPaint.Alpha = (int)(255 * Math.Clamp(bloomAlpha, 0f, 1f) * a);
            canvas.DrawCircle(54f, 55f, 34f, BloomPaint);
        }

        float settle = Math.Clamp(settleProgress, 0f, 1f);
        if (settle > 0.001f)
        {
            SettlePaint.Alpha = (int)(255 * 0.26f * settle * a);
            canvas.DrawPath(SettlePath, SettlePaint);
        }

        float frame = Math.Clamp(frameProgress, 0f, 1f);
        if (frame > 0.001f)
        {
            FramePaint.Alpha = (int)(255 * frame * a);
            canvas.DrawRoundRect(FrameRect, 8.4f, 8.4f, FramePaint);
        }

        float bar = Math.Clamp(barProgress, 0f, 1f);
        if (bar > 0.001f)
        {
            BarPaint.Alpha = (int)(255 * a);
            canvas.DrawLine(38f, 54f, 38f + 41f * bar, 54f, BarPaint);
            if (bar > 0.82f)
            {
                float glow = Math.Clamp((bar - 0.82f) / 0.18f, 0f, 1f);
                EndGlowPaint.Alpha = (int)(255 * 0.9f * glow * a);
                canvas.DrawCircle(79f, 54f, 3.2f, EndGlowPaint);
            }
        }

        canvas.Restore();
    }
}
