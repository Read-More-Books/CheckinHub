using System;

namespace CheckinHub.Core.Models;

/// <summary>动效预算档位：由用户开关、系统动画倍率、省电模式与低内存设备共同决定。</summary>
public enum MotionPolicy
{
    Off = 0,
    Reduced = 1,
    LowEnd = 2,
    Full = 3,
}

/// <summary>三次贝塞尔缓动控制点 (0,0) → (X1,Y1) → (X2,Y2) → (1,1)。</summary>
public readonly record struct MotionCurve(float X1, float Y1, float X2, float Y2);

/// <summary>一次进入动画的预算：时长、延迟、纵向位移与起始缩放。透明度统一从 0 到 1。</summary>
public sealed record EnterPlan(int DurationMs, int DelayMs, float DistanceDp, float Scale);

/// <summary>
/// CheckinHub Motion v3 的可离线验证规范。单位：毫秒 / dp / 无单位倍数。
/// 原则：状态反馈快进缓出；进入有余地，退出更快更小；移动只用于解释层级；
/// 减少动态时只保留透明度，低端机与关闭档直接落终态。Android 层只读取这些 token，不另造节奏。
/// </summary>
public static class MotionSpec
{
    // ── 时长 ──────────────────────────────────────────────────────────────
    public const int PressInMs = 90;        // 按下必须跟手
    public const int PressOutMs = 170;      // 松开比按下慢一点，避免闪缩
    public const int StateMs = 180;         // 勾选 / 开关 / 选中的状态变化
    public const int EnterMs = 200;         // 卡片 / 局部内容进入
    public const int PageEnterMs = 220;     // 页面进入
    public const int ExitMs = 140;          // 退出：更快，更短，不带弹跳
    public const int BannerEnterMs = 220;   // 卡池卡片的优先级略高于普通行
    public const int RefreshSettleMs = 180; // 刷新成功回执收束
    public const int ReducedMs = 100;       // 减少动态：仅短渐隐渐显
    public const int LowEndMs = 100;        // 低端机：有限透明度预算
    public const int BrandIntroMs = 540;    // 启动标志与七格节奏编排总长
    public const int BrandReduceMs = 100;   // 减少动态的启动交叉淡入：与其余 Reduced 预算同为 100ms

    // ── 空间 / 透明度 / 缩放 ─────────────────────────────────────────────
    public const int StaggerStepMs = 36;    // 编排步距
    public const int StaggerMaxItems = 4;   // 只编排前 4 个；其余同批到达，不排队看动画
    public const float EnterDistanceDp = 8f;
    public const float PageEnterDistanceDp = 6f;
    public const float BannerEnterDistanceDp = 10f;
    public const float ExitDistanceDp = 3f;
    public const float EnterScale = 0.985f;
    public const float BannerEnterScale = 0.985f;
    public const float PressScale = 0.975f;
    public const float ExitScale = 0.99f;
    public const float EnterAlpha = 0f;
    public const float ExitAlpha = 0f;

    // ── 缓动 ──────────────────────────────────────────────────────────────
    /// <summary>标准：大多数即时状态与回弹复位。</summary>
    public static readonly MotionCurve Standard = new(0.20f, 0f, 0f, 1f);
    /// <summary>进入：迅速离开起点，长时间柔软落位（decelerate，绝不过冲）。</summary>
    public static readonly MotionCurve Enter = new(0.05f, 0.70f, 0.10f, 1f);
    /// <summary>退出：立刻加速离开，不在终点拖尾（accelerate）。</summary>
    public static readonly MotionCurve Exit = new(0.30f, 0f, 0.80f, 0.15f);

    public static MotionPolicy Resolve(bool userMotionEnabled, float animatorDurationScale, bool lowRamDevice, bool powerSaveMode)
    {
        if (!userMotionEnabled || !IsEnabledScale(animatorDurationScale))
            return MotionPolicy.Off;
        if (lowRamDevice)
            return MotionPolicy.LowEnd;
        // 省电模式或系统把动画调快：去掉位移、缩放与编排，只保留必要的 100ms 状态淡入。
        if (powerSaveMode || animatorDurationScale < 0.999f)
            return MotionPolicy.Reduced;
        return MotionPolicy.Full;
    }

    private static bool IsEnabledScale(float scale) => !float.IsNaN(scale) && scale > 0.001f;

    public static bool AllowsMovement(MotionPolicy policy) => policy == MotionPolicy.Full;

    public static int ControlMs(MotionPolicy policy) => policy switch
    {
        MotionPolicy.Full => StateMs,
        MotionPolicy.Reduced => ReducedMs,
        MotionPolicy.LowEnd => LowEndMs,
        _ => 0,
    };

    public static int PressOutMsFor(MotionPolicy policy) => policy == MotionPolicy.Full ? PressOutMs : 0;

    public static int FadeMs(MotionPolicy policy, int fullMs = EnterMs) => policy switch
    {
        MotionPolicy.Full => fullMs,
        MotionPolicy.Reduced => Math.Min(fullMs, ReducedMs),
        MotionPolicy.LowEnd => Math.Min(fullMs, LowEndMs),
        _ => 0,
    };

    /// <summary>普通进入（筛选后的行、局部面板）。step 只在首次进入时传入；实时刷新传 stagger:false。</summary>
    public static EnterPlan EnterPlanFor(MotionPolicy policy, int index = 0, bool stagger = false)
    {
        if (policy != MotionPolicy.Full)
            return new(FadeMs(policy), 0, 0f, 1f);
        var delay = stagger ? Math.Min(Math.Max(0, index), StaggerMaxItems - 1) * StaggerStepMs : 0;
        return new(EnterMs, delay, EnterDistanceDp, EnterScale);
    }

    public static EnterPlan BannerEnterPlanFor(MotionPolicy policy, int index = 0)
    {
        if (policy != MotionPolicy.Full)
            return new(FadeMs(policy, BannerEnterMs), 0, 0f, 1f);
        var delay = Math.Min(Math.Max(0, index), StaggerMaxItems - 1) * (StaggerStepMs + 4);
        return new(BannerEnterMs, delay, BannerEnterDistanceDp, BannerEnterScale);
    }

    public static EnterPlan PageEnterPlanFor(MotionPolicy policy)
        => policy == MotionPolicy.Full
            ? new(PageEnterMs, 0, PageEnterDistanceDp, 1f)
            : new(FadeMs(policy, PageEnterMs), 0, 0f, 1f);

    /// <summary>退出非对称：比进入短，位移更小，略微收拢。非完整档不留位移。</summary>
    public static EnterPlan ExitPlanFor(MotionPolicy policy)
        => policy == MotionPolicy.Full
            ? new(ExitMs, 0, ExitDistanceDp, ExitScale)
            : new(FadeMs(policy, ExitMs), 0, 0f, 1f);

    public static int BrandAnimationMs(MotionPolicy policy) => policy switch
    {
        MotionPolicy.Full => BrandIntroMs,
        MotionPolicy.Reduced => BrandReduceMs,
        _ => 0,
    };

    /// <summary>启动内容接续：比退出更缓，低端仅透明度预算。</summary>
    public static int LaunchSettleMs(MotionPolicy policy) => policy switch
    {
        MotionPolicy.Full => 240,
        MotionPolicy.Reduced => ReducedMs,
        MotionPolicy.LowEnd => LowEndMs,
        _ => 0,
    };

    /// <summary>启动层退出后的内容落位：完整档 240ms、6dp 向上归零且不缩放；减少动态/低端仅同一轴上的透明度交接。</summary>
    public static EnterPlan LaunchEnterPlanFor(MotionPolicy policy)
        => policy == MotionPolicy.Full
            ? new(LaunchSettleMs(policy), 0, PageEnterDistanceDp, 1f)
            : new(FadeMs(policy, LaunchSettleMs(policy)), 0, 0f, 1f);

    public static int BrandExitMs(MotionPolicy policy) => policy switch
    {
        MotionPolicy.Full => ExitMs,
        MotionPolicy.Reduced => 80,
        MotionPolicy.LowEnd => 80,
        _ => 0,
    };
}
