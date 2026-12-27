using Android.Animation;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Views.Animations;
using Path = Android.Graphics.Path;
using CheckinHub.Core.Models;

namespace CheckinHub.Android.Ui;

/// <summary>一个动画域的所有权/代次票据。重新入场、切换页面或离屏时作废旧回调，晚到的结果不得写回新状态。</summary>
public sealed class MotionOwner
{
    private int _generation;
    public int Generation => _generation;
    public int Next() => ++_generation;
    public void Invalidate() => _generation++;
}

/// <summary>动画器安全释放：先置空引用再取消/释放，吞掉已释放/已分离后的取消异常，避免 ObjectDisposedException 崩溃。</summary>
public static class AnimatorUtil
{
    // Motion v3：节奏只从 Core MotionSpec 读取，避免各控件自造时长/曲线。
    public static readonly IInterpolator EnterInterp = new PathInterpolator(MotionSpec.Enter.X1, MotionSpec.Enter.Y1, MotionSpec.Enter.X2, MotionSpec.Enter.Y2);
    public static readonly IInterpolator ExitInterp = new PathInterpolator(MotionSpec.Exit.X1, MotionSpec.Exit.Y1, MotionSpec.Exit.X2, MotionSpec.Exit.Y2);
    public static readonly IInterpolator StandardInterp = new PathInterpolator(MotionSpec.Standard.X1, MotionSpec.Standard.Y1, MotionSpec.Standard.X2, MotionSpec.Standard.Y2);
    /// <summary>兼容旧调用的名字；v3 起与进入/标准节奏保持一致，不再是单独一条曲线。</summary>
    public static readonly IInterpolator Decel1 = StandardInterp;

    /// <summary>完整动效：用户开启、系统未关闭/加速动画、非省电、非低内存。</summary>
    public static bool FullMotion => UiKit.MotionMode == MotionPolicy.Full;
    public static bool MotionAllowed => UiKit.MotionMode != MotionPolicy.Off;
    public static bool Ambient => FullMotion;

    /// <summary>三档时长：完整 fullMs；减少动态/低端/省电压到 lowMs 以内；关闭为 0。</summary>
    public static int Ms(int fullMs, int lowMs = 100)
    {
        var policy = UiKit.MotionMode;
        if (policy == MotionPolicy.Off) return 0;
        if (policy == MotionPolicy.Full) return Math.Max(0, fullMs);
        return Math.Min(Math.Max(0, fullMs), Math.Max(1, lowMs));
    }

    // ViewPropertyAnimator 不是 ValueAnimator；给每次入场分配 epoch，防止旧 PostDelayed 在新一次入场后再次写回。
    private static readonly Dictionary<View, int> EntranceEpoch = new(ReferenceEqualityComparer.Instance);
    private static int _entranceSequence;

    /// <summary>
    /// Motion v3 的统一入场：只动 alpha / translationY / scale，不触发布局。
    /// 完整档按 EnterPlan 的缓动/编排执行；减少动态与低端只剩短透明度；关闭直接落终态。
    /// </summary>
    public static void PlayEntrance(View? view, EnterPlan plan)
    {
        if (view == null)
            return;
        CancelView(view);
        var epoch = ++_entranceSequence;
        EntranceEpoch[view] = epoch;
        if (UiKit.MotionMode == MotionPolicy.Off || plan.DurationMs <= 0)
        {
            FinishEntrance(view, epoch);
            return;
        }
        view.Alpha = 0f;
        view.TranslationY = UiKit.Dpf(plan.DistanceDp);
        view.ScaleX = plan.Scale;
        view.ScaleY = plan.Scale;
        if (plan.DelayMs > 0)
        {
            view.PostDelayed(() => StartEntrance(view, plan, epoch), plan.DelayMs);
        }
        else
        {
            StartEntrance(view, plan, epoch);
        }
    }

    private static void StartEntrance(View view, EnterPlan plan, int epoch)
    {
        if (!EntranceEpoch.TryGetValue(view, out var current) || current != epoch)
            return;
        if (!view.IsAttachedToWindow)
        {
            view.Post(() => StartEntrance(view, plan, epoch));
            return;
        }
        if (UiKit.MotionMode == MotionPolicy.Off)
        {
            FinishEntrance(view, epoch);
            return;
        }
        try
        {
            var anim = view.Animate()?.Alpha(1f).TranslationY(0f).ScaleX(1f).ScaleY(1f)
                .SetDuration(Math.Max(1, plan.DurationMs));
            if (anim == null)
            {
                FinishEntrance(view, epoch);
                return;
            }
            anim.SetInterpolator(UiKit.MotionMode == MotionPolicy.Full ? EnterInterp : StandardInterp);
            // 结束时摘除强引用，并核对代次；取消/重新入场由下一次 PlayEntrance 覆盖 epoch，不会误写新状态。
            anim.WithEndAction(new Java.Lang.Runnable(() => FinishEntrance(view, epoch)));
            anim.Start();
        }
        catch
        {
            FinishEntrance(view, epoch);
        }
    }

    private static void FinishEntrance(View view, int epoch)
    {
        if (EntranceEpoch.TryGetValue(view, out var current) && current == epoch)
            EntranceEpoch.Remove(view);
        try
        {
            view.Alpha = 1f;
            view.TranslationY = 0f;
            view.ScaleX = 1f;
            view.ScaleY = 1f;
        }
        catch { /* 视图已释放 */ }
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
        public MotionOwner? Owner;
        public int Generation;
    }

    /// <summary>
    /// 带 owner/代次的一次性/循环动画登记。提交前若票据已失效直接拒绝；结束时再次核对代次才允许写回状态。
    /// 启动后仍强持有 ValueAnimator，取消/结束均摘除并释放。
    /// </summary>
    public static bool Start(ValueAnimator? animator, MotionOwner owner, int generation, Action? onFinished = null)
    {
        if (animator == null || owner.Generation != generation)
            return false;
        if (Running.ContainsKey(animator))
            return false;
        var lease = new AnimationLease { OnFinished = onFinished, Owner = owner, Generation = generation };
        Running[animator] = lease;
        animator.AnimationEnd += (_, _) => ReleaseAnimation(animator);
        try
        {
            animator.Start();
            return true;
        }
        catch
        {
            Running.Remove(animator);
            SafeDispose(animator);
            return false;
        }
    }

    /// <summary>离屏/重建时取消某个域的全部登记；不触发旧域回调。</summary>
    public static void CancelOwned(MotionOwner? owner)
    {
        if (owner == null)
            return;
        foreach (var pair in Running.ToArray())
        {
            if (ReferenceEquals(pair.Value.Owner, owner))
                CancelAndDispose(pair.Key);
        }
    }

    /// <summary>只保留仍处于当前代次的回调，防止取消竞态/复用旧视图回写。</summary>
    private static bool IsCurrent(AnimationLease lease) => lease.Owner == null || lease.Owner.Generation == lease.Generation;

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
        if (!IsCurrent(lease))
            callback = null;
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
        // 先使该代次失效，任何已排队的旧结果都不能写回；再摘除，Cancel 触发的旧 AnimationEnd 不会再落回已取消的回调。
        if (Running.TryGetValue(animator, out var lease))
            lease.Owner?.Invalidate();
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
        EntranceEpoch.Remove(view);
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
        if (UiKit.MotionMode == MotionPolicy.Off)
        {
            view.Alpha = 1f;
            view.TranslationY = 0f;
            view.ScaleX = 1f;
            view.ScaleY = 1f;
            return;
        }

        if (!view.IsAttachedToWindow)
        {
            // 视图尚未挂载（例如刚构建的页面区块）：挂载后再执行淡入，避免对分离视图启动动画。
            view.Alpha = 0f;
            view.TranslationY = fromYDp > 0f && FullMotion ? UiKit.Dpf(fromYDp) : 0f;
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

        if (!FullMotion || fromYDp <= 0f)
        {
            view.Alpha = 0f;
            view.TranslationY = 0f;
            var duration = Math.Max(1, Ms(fullMs, lowMs));
            try
            {
                var anim = view.Animate()?.Alpha(1f).SetDuration(duration);
                if (anim != null)
                {
                    anim.SetInterpolator(FullMotion ? EnterInterp : StandardInterp);
                    if (delayMs > 0 && FullMotion)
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
            var anim = view.Animate()?.Alpha(1f).TranslationY(0f).SetDuration(Ms(fullMs, lowMs));
            if (anim != null)
            {
                anim.SetInterpolator(EnterInterp);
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

            anim.SetInterpolator(targetAlpha < view.Alpha ? ExitInterp : EnterInterp);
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
        if (UiKit.MotionMode == MotionPolicy.Off)
        {
            try { drawable.Alpha = 255; } catch { }
            return;
        }
        var duration = Math.Max(1, Ms(fullMs, lowMs));
        try
        {
            drawable.Alpha = 0;
        }
        catch
        {
            return;
        }

        var animator = ValueAnimator.OfInt(0, 255);
        if (animator == null)
            return;
        animator.SetDuration(duration);
        animator.SetInterpolator(StandardInterp);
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
/// v4 品牌母题「三叶合签 / Three-leaf Daymark」：暖纸底、松墨色两叶、朱砂一叶，浅色圆心是共同枢纽。
/// 三枚日签从同一枢纽展开，朱砂叶标记今天已落定；不是通用对勾、字母或发光日字。
/// 同 docs/design/app-icon-v4 的几何（108 viewBox）。静态 Path/Paint，OnDraw 不分配对象；无渐变、无模糊、无多层绘制。
/// 供启动帧、落定印章、空状态共用。参数保持旧签名的兼容性：frameProgress=松墨叶进度，settleProgress=朱砂叶进度，barProgress=中心留白进度。
/// </summary>
internal static class DaymarkArtLegacyV4
{
    private static readonly Color Paper = Color.Rgb(243, 233, 215);
    private static readonly Color Pine = Color.Rgb(20, 61, 53);
    private static readonly Color Seal = Color.Rgb(200, 75, 49);
    private static readonly Paint Fill = new(PaintFlags.AntiAlias);
    private static readonly RectF TileRect = new(8f, 8f, 100f, 100f);
    private static readonly Path Leaf = BuildLeaf();

    // 局部坐标：原点在 108 画布中心，朝右；三叶旋转 150°、-90°、30°。
    // 松墨：左下与前两片；朱砂：右下（30°）唯一强调，不靠闪烁或渐变抢视线。
    private static Path BuildLeaf()
    {
        var p = new Path();
        const float s = 0.68f;
        float X(float v) => 54f + v * s;
        float Y(float v) => 54f + v * s;
        p.MoveTo(X(0), Y(0));
        p.CubicTo(X(7), Y(-9.54f), X(19), Y(-12.93f), X(31), Y(-9.12f));
        p.CubicTo(X(37), Y(-7.21f), X(42), Y(-2.65f), X(46), Y(0));
        p.CubicTo(X(42), Y(2.65f), X(37), Y(7.21f), X(31), Y(9.12f));
        p.CubicTo(X(19), Y(12.93f), X(7), Y(9.54f), X(0), Y(0));
        p.Close();
        return p;
    }

    private static Color At(Color color, float alpha)
        => Color.Argb((int)(255f * Math.Clamp(alpha, 0f, 1f)), color.R, color.G, color.B);

    public static void Draw(Canvas canvas, float cx, float cy, float visibleSize, float alpha = 1f, float scale = 1f,
        float frameProgress = 1f, float barProgress = 1f, float settleProgress = 1f, float bloomAlpha = 1f)
    {
        if (visibleSize <= 0f || alpha <= 0f || scale <= 0f)
            return;
        float a = Math.Clamp(alpha, 0f, 1f);
        float u = visibleSize / 108f;
        canvas.Save();
        canvas.Translate(cx, cy);
        canvas.Scale(scale, scale);
        canvas.Translate(-visibleSize / 2f, -visibleSize / 2f);
        canvas.Scale(u, u);
        canvas.Translate(-54f, -54f);

        // 暖纸票根：纯色平涂 + 单一半径圆角，无描边/阴影/高光。成品是不透明纸签，
        // 旧 bloomAlpha 参数仅为调用兼容保留而不再减淡底纸（否则圆孔留白会穿底）。
        // 自适应前景/单色层仍由生成脚本的透明通道表达，不经过此 Canvas 底纸。
        Fill.SetStyle(Paint.Style.Fill);
        Fill.Color = At(Paper, a);
        canvas.DrawRoundRect(TileRect, 23f, 23f, Fill);

        // 先画松墨两叶，再画朱砂强调叶：最后一片压在枢纽上，是唯一非对称的记忆点。
        DrawLeaf(canvas, 150f, Pine, a * Math.Clamp(frameProgress, 0f, 1f));
        DrawLeaf(canvas, -90f, Pine, a * Math.Clamp(frameProgress, 0f, 1f));
        DrawLeaf(canvas, 30f, Seal, a * Math.Clamp(settleProgress, 0f, 1f));

        // 共同枢纽：留出暖纸色圆孔，不是发光点。barProgress 负责从 0 到完整孔半径的退出，避免硬切。
        float hole = Math.Clamp(barProgress, 0f, 1f);
        if (hole > 0.001f)
        {
            Fill.SetStyle(Paint.Style.Fill);
            Fill.Color = At(Paper, a * hole);
            canvas.DrawCircle(54f, 54f, 2.9f, Fill);
        }
        canvas.Restore();
    }

    private static void DrawLeaf(Canvas canvas, float degrees, Color color, float alpha)
    {
        if (alpha <= 0.001f)
            return;
        Fill.SetStyle(Paint.Style.Fill);
        Fill.Color = At(color, alpha);
        canvas.Save();
        canvas.Rotate(degrees, 54f, 54f);
        canvas.DrawPath(Leaf, Fill);
        canvas.Restore();
    }
}

/// <summary>
/// v5「双签落印 / Two slips, one settled day」：多款游戏的每日打卡被归整为两枚错叠的日签，后签朱砂、前签松墨，一枚暖纸对勾是今日落定的印。
/// 比 v4 的叶形更强地指向 CheckinHub 的多来源汇整与签到；纯色平涂、同 docs/design/app-icon-v5 的 108 几何。
/// 参数：frameProgress=后签滑入；settleProgress=前签入位；barProgress=对勾落笔；bloomAlpha 保留旧调用兼容。
/// 静态 Paint/RectF；OnDraw 不分配对象。所有进度为 0..1，默认 1 是完整终态（印章/空状态共用）。
/// </summary>
public static class DaymarkArt
{
    /// <summary>暖纸底纸（8..100）相对 116dp 可见框的半边长比例；启动页按它量整组标志，避免凭视觉再猜偏移。</summary>
    public const float TileHalfRatio = 46f / 108f;
    private static readonly Color Paper = Color.Rgb(243, 233, 215);
    private static readonly Color Pine = Color.Rgb(20, 61, 53);
    private static readonly Color Seal = Color.Rgb(200, 75, 49);
    private static readonly Paint Fill = new(PaintFlags.AntiAlias);
    private static readonly Paint Ink = new(PaintFlags.AntiAlias)
    {
        StrokeWidth = 9.5f,
    };
    private static readonly RectF TileRect = new(8f, 8f, 100f, 100f);
    private static readonly RectF SlipRect = new();
    private const float RearX = 47.7f;
    private const float FrontX = 62.4f;
    private const float StartX = 48.8f;
    private const float StartY = 54.9f;
    private const float ElbowX = 57.8f;
    private const float ElbowY = 64.0f;
    private const float EndX = 75.6f;
    private const float EndY = 43.8f;

    static DaymarkArt()
    {
        Ink.SetStyle(Paint.Style.Stroke);
        Ink.StrokeJoin = Paint.Join.Round;
        Ink.StrokeCap = Paint.Cap.Round;
    }

    private static Color At(Color color, float alpha)
        => Color.Argb((int)(255f * Math.Clamp(alpha, 0f, 1f)), color.R, color.G, color.B);

    private static void DrawSlip(Canvas canvas, float cx, float side, float radius, Color color, float alpha)
    {
        if (alpha <= 0.001f)
            return;
        canvas.Save();
        canvas.Rotate(45f, cx, 54f);
        SlipRect.Set(cx - side / 2f, 54f - side / 2f, cx + side / 2f, 54f + side / 2f);
        Fill.SetShader(null);
        Fill.SetStyle(Paint.Style.Fill);
        Fill.Color = At(color, alpha);
        canvas.DrawRoundRect(SlipRect, radius, radius, Fill);
        canvas.Restore();
    }

    private static void DrawCheck(Canvas canvas, float progress, float alpha)
    {
        if (progress <= 0.001f)
            return;
        Ink.Color = At(Paper, alpha);
        if (progress <= 0.5f)
        {
            var t = progress * 2f;
            canvas.DrawLine(StartX, StartY, StartX + (ElbowX - StartX) * t, StartY + (ElbowY - StartY) * t, Ink);
            return;
        }
        canvas.DrawLine(StartX, StartY, ElbowX, ElbowY, Ink);
        var second = (progress - 0.5f) * 2f;
        canvas.DrawLine(ElbowX, ElbowY, ElbowX + (EndX - ElbowX) * second, ElbowY + (EndY - ElbowY) * second, Ink);
    }

    /// <summary>在当前 Canvas 已换算的 108 单位坐标中绘制完整品牌，所有阶段都有确定性终态。</summary>
    public static void Draw(Canvas canvas, float cx, float cy, float visibleSize, float alpha = 1f, float scale = 1f,
        float frameProgress = 1f, float barProgress = 1f, float settleProgress = 1f, float bloomAlpha = 1f)
    {
        if (visibleSize <= 0f || alpha <= 0f || scale <= 0f)
            return;
        var a = Math.Clamp(alpha, 0f, 1f);
        var rear = Math.Clamp(frameProgress, 0f, 1f);
        var front = Math.Clamp(settleProgress, 0f, 1f);
        var check = Math.Clamp(barProgress, 0f, 1f);
        var u = visibleSize / 108f;
        canvas.Save();
        canvas.Translate(cx, cy);
        canvas.Scale(scale, scale);
        canvas.Translate(-visibleSize / 2f, -visibleSize / 2f);
        canvas.Scale(u, u);

        // 同一张暖纸票底；图稿用绝对 108 坐标，与 tools/icon_v5.py 的裁切和几何一一对应。
        Fill.SetShader(null);
        Fill.SetStyle(Paint.Style.Fill);
        Fill.Color = At(Paper, a);
        canvas.DrawRoundRect(TileRect, 23f, 23f, Fill);

        // 朱砂后签先从左侧滑入，松墨前签随后从右侧压上；滑入只移动 10 单位，克制不弹跳。
        DrawSlip(canvas, RearX - (1f - rear) * 10f, 55f, 12.5f, Seal, a * Math.Clamp(rear * 3f, 0f, 1f));
        DrawSlip(canvas, FrontX + (1f - front) * 10f, 52f, 11.5f, Pine, a * Math.Clamp(front * 3f, 0f, 1f));
        DrawCheck(canvas, check, a);
        canvas.Restore();
    }
}
