using Android.Animation;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using CheckinHub.Android;
using Color = Android.Graphics.Color;
using Path = Android.Graphics.Path;

namespace CheckinHub.Android.Ui;

/// <summary>
/// 静止纸面底层（v1.0.18 起替代旧「极光」背景）。保留类型/属性名以兼容调用方；
/// 不再创建 ValueAnimator、Gradient、星屑或任何装饰性重绘，屏幕内容由前景的纸面与墨字承担层级。
/// </summary>
public sealed class AuroraBackgroundView : View
{
    private readonly Paint _paper = new(PaintFlags.AntiAlias);
    private Bitmap? _backdrop;
    private string _backdropPath = string.Empty;
    public AuroraBackgroundView(Context context) : base(context)
    {
        Focusable = false;
        Clickable = false;
    }
    public bool MotionEnabled { get; set; } = true;
    public bool WorkPaused { get; set; }
    public bool AppActive { get; set; } = true;
    public bool HasCustomBackdrop => _backdrop != null;
    public int BackdropSoftnessPercent { get; private set; } = 28;

    /// <summary>v3.3：本地私有壁纸只从此路径解码；不回退到网络、内容 URI 或外部文件。损坏/缺失时保持原纸面。</summary>
    public void SetBackdrop(string? path, int softnessPercent)
    {
        BackdropSoftnessPercent = Math.Clamp(softnessPercent, 0, 85);
        var next = path ?? string.Empty;
        if (!string.Equals(next, _backdropPath, StringComparison.Ordinal))
        {
            _backdrop?.Recycle();
            _backdrop = null;
            _backdropPath = next;
            if (next.Length > 0)
            {
                try { _backdrop = BitmapFactory.DecodeFile(next); }
                catch { _backdrop = null; }
            }
        }
        Invalidate();
    }
    /// <summary>保留滚动通知 API；底层静止，无需延时唤醒任何重绘。</summary>
    public void NotifyScrollActivity() { }
    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        if (Width <= 0 || Height <= 0) return;
        if (_backdrop != null)
        {
            var w = (float)Width;
            var h = (float)Height;
            var bw = _backdrop.Width;
            var bh = _backdrop.Height;
            if (bw > 0 && bh > 0)
            {
                // centerCrop，静态一次绘制。壁纸只改变纸面，不参与网络、导出或账号数据。
                var scale = Math.Max(w / bw, h / bh);
                var dw = bw * scale;
                var dh = bh * scale;
                var dest = new RectF((w - dw) / 2f, (h - dh) / 2f, (w + dw) / 2f, (h + dh) / 2f);
                _paper.FilterBitmap = true;
                _paper.Dither = true;
                canvas.DrawBitmap(_backdrop, null, dest, _paper);
                if (BackdropSoftnessPercent > 0)
                {
                    _paper.Color = Palette.Alpha(Palette.IsLight ? Color.ParseColor("#F4EFE4") : Color.ParseColor("#07100E"), BackdropSoftnessPercent / 100f);
                    canvas.DrawRect(0, 0, w, h, _paper);
                }
                return;
            }
        }
        // v2.1 青笺苔墨：纸面水彩晕染、细纸纤维与低对比度叶枝，全部静态几何，不启动任何装饰动画。
        BotanicalArt.DrawPaper(canvas, Width, Height);
    }
}

public readonly record struct PulseStats(int Total, int Success, int Already, int Failed, int None)
{
    public int Settled => Success + Already;
}

/// <summary>日签卡单日状态：无记录为空、有记录但存在失败/停止为未完成、全部成功为完成。</summary>
public enum DaySignState
{
    Empty,
    Incomplete,
    Complete,
}

/// <summary>Pulse Deck：进度环 + 统计 + 7 日节奏 + 完成印章。</summary>
public sealed class PulseDeckView : View
{
    /// <summary>手机/桌面统一使用的日签 hero 高度。环、今日大数、七日历都在这个画布内完成布局。</summary>
    public const int CardHeightDp = 280;
    private readonly Paint _paint = new(PaintFlags.AntiAlias);
    private readonly Paint _textPaint = new(PaintFlags.AntiAlias);
    private readonly Paint _haloPaint = new(PaintFlags.AntiAlias);
    private readonly Paint _ornamentPaint = new(PaintFlags.AntiAlias);
    private readonly GradientDrawable _cardBg = new();
    private readonly RectF _arcRect = new();
    private readonly RectF _cellRect = new();
    private readonly Path _clipPath = new();
    private readonly DashPathEffect _dashEffect;
    private readonly Typeface _sansBold = UiKit.Sans(true);
    private readonly Typeface _sans = UiKit.Sans(false);
    private readonly Typeface _serifBold = UiKit.Serif(true);
    private readonly Typeface _mono = UiKit.Mono(false);
    private readonly Typeface _monoBold = UiKit.Mono(true);
    private PulseStats _stats = new(0, 0, 0, 0, 0);
    private bool _running;
    private float _ratio;
    private float _targetRatio;
    private int _displayedCount;
    private string _countText = "0";
    private string _totalText = "/0";
    private string _titleText = "准备第一张日签";
    private string _dateText = string.Empty;
    private string _descText = string.Empty;
    private readonly string[] _statTexts = { "0", "0", "0", "0" };
    private ValueAnimator? _ratioAnimator;
    private ValueAnimator? _stampAnimator;
    private ValueAnimator? _stampFadeAnimator;
    private ValueAnimator? _haloAnimator;
    private float _stampScale = 1f;
    private float _stampAlpha;
    private float _haloAlpha;
    private bool _sealActive;
    private int _pulseGeneration;
    private int _sealGeneration;
    private bool _motionEnabled = true;
    private bool _attached;
    private DaySignState[] _dayStates = new DaySignState[7];

    public PulseDeckView(Context context) : base(context)
    {
        LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(CardHeightDp));
        _dashEffect = new DashPathEffect(new[] { UiKit.Dpf(2f), UiKit.Dpf(5f) }, 0);
        _cardBg.SetCornerRadius(UiKit.Dpf(24));
        _haloPaint.SetStyle(Paint.Style.Stroke);
        _haloPaint.StrokeWidth = UiKit.Dpf(9f);
    }

    public bool MotionEnabled
    {
        get => _motionEnabled;
        set
        {
            _motionEnabled = value;
            if (!value)
            {
                AnimatorUtil.CancelAndDispose(ref _ratioAnimator);
                _ratio = _targetRatio;
                _displayedCount = _stats.Settled;
                if (_sealActive)
                {
                    // 关闭动效：取消进行中的落定/淡出并让待执行定时器失效，静态保留印章。
                    _sealGeneration++;
                    AnimatorUtil.CancelAndDispose(ref _stampAnimator);
                    AnimatorUtil.CancelAndDispose(ref _stampFadeAnimator);
                    AnimatorUtil.CancelAndDispose(ref _haloAnimator);
                    _stampScale = 1f;
                    _stampAlpha = 1f;
                    _haloAlpha = 0f;
                }
                UpdateTexts();
                Invalidate();
            }
        }
    }

    public void Update(PulseStats stats, bool running, bool animate = true, IReadOnlyList<DaySignState>? dayStates = null)
    {
        _stats = stats;
        _running = running;
        _dayStates = dayStates != null && dayStates.Count == 7
            ? dayStates.ToArray()
            : new DaySignState[7];
        if (running)
            ResetStamp();
        UpdateDayDescription();
        _targetRatio = stats.Total == 0 ? 0f : Math.Clamp((float)stats.Settled / stats.Total, 0f, 1f);
        AnimatorUtil.CancelAndDispose(ref _ratioAnimator);
        _pulseGeneration++;
        var generation = _pulseGeneration;

        // 只有已挂载且处于完整动效模式时才补间进度环；低端机/关闭动效直接跳目标值。
        var canAnimate = animate && _motionEnabled && UiKit.MotionEnabled && !UiKit.LowEndDevice
                         && _attached && IsAttachedToWindow;
        if (!canAnimate)
        {
            _ratio = _targetRatio;
            _displayedCount = stats.Settled;
            UpdateTexts();
            Invalidate();
            return;
        }

        var animator = ValueAnimator.OfFloat(_ratio, _targetRatio);
        animator.SetDuration(360);
        animator.SetInterpolator(AnimatorUtil.Decel1);
        animator.Update += (_, e) =>
        {
            // 旧动画的帧回调绝不能写入新一次更新/已分离的视图；帧与定时提交都绑定本次 generation。
            if (generation != _pulseGeneration || !_attached || !ReferenceEquals(_ratioAnimator, animator))
                return;
            _ratio = (float)(e.Animation?.AnimatedValue ?? _targetRatio);
            // 大数字随环同帧插值，避免动画途中出现“数字还是旧值、环已走到新比例”的互相矛盾。
            _displayedCount = (int)Math.Round(Math.Clamp(_ratio, 0f, 1f) * stats.Settled);
            _countText = _displayedCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Invalidate();
        };
        animator.AnimationEnd += (_, _) =>
        {
            if (_ratioAnimator == animator)
                _ratioAnimator = null;
            AnimatorUtil.CancelAndDispose(animator);
        };
        _ratioAnimator = animator;
        AnimatorUtil.Start(animator);

        // 状态收束用定时器提交，不依赖动画结束回调（被打断/掉帧也正确）。
        PostDelayed(() =>
        {
            if (generation != _pulseGeneration || !_attached)
                return;
            _ratio = _targetRatio;
            _displayedCount = stats.Settled;
            UpdateTexts();
            Invalidate();
        }, 360);
        UpdateTexts();
        Invalidate();
    }

    private void UpdateTexts()
    {
        _countText = _displayedCount.ToString();
        _totalText = "/" + _stats.Total;
        _titleText = _stats.Total == 0 ? "准备第一张日签" : (_running ? "签到进行中" : "今日日签");
        _descText = BuildDescription();
        _statTexts[0] = _stats.Success.ToString();
        _statTexts[1] = _stats.Already.ToString();
        _statTexts[2] = _stats.Failed.ToString();
        _statTexts[3] = _stats.None.ToString();
        var now = DateTimeOffset.Now;
        _dateText = $"{now:yyyy.MM.dd} {WeekName(now.DayOfWeek)}";
    }

    private void UpdateDayDescription()
    {
        var today = DateTime.Today;
        var todayIndex = ((int)today.DayOfWeek + 6) % 7;
        var weekStart = today.AddDays(-todayIndex);
        var parts = new List<string>(7);
        for (var i = 0; i < 7; i++)
        {
            var date = weekStart.AddDays(i);
            var label = i == todayIndex && _running
                ? "签到中"
                : date > today
                    ? "未到"
                    : _dayStates[i] switch
                    {
                        DaySignState.Complete => "完成",
                        DaySignState.Incomplete => "未完成",
                        _ => "无记录",
                    };
            parts.Add($"{date.Month}/{date.Day} {label}");
        }

        var overall = _stats.Total == 0
            ? "尚无签到账号"
            : $"{BuildDescription()}；成功 {_stats.Success}，已签到 {_stats.Already}，失败 {_stats.Failed}，未签到 {_stats.None}";
        ContentDescription = overall + "。本周签到：" + string.Join("，", parts);
    }

    /// <summary>新一轮签到开始时清除上一轮静态印章（低端机/关闭动效会保留静态印章，直到下一轮）。</summary>
    public void ResetStamp()
    {
        _sealGeneration++;
        AnimatorUtil.CancelAndDispose(ref _stampAnimator);
        AnimatorUtil.CancelAndDispose(ref _stampFadeAnimator);
        AnimatorUtil.CancelAndDispose(ref _haloAnimator);
        _sealActive = false;
        _stampAlpha = 0f;
        _stampScale = 1f;
        _haloAlpha = 0f;
        Invalidate();
    }

    /// <summary>CK03 落定：完整 320ms 落定（轻过冲）→ 1.2s 停留 → 300ms 淡出；低端机 110ms alpha 后静态保留；关闭直接静态。</summary>
    public void PlayStamp()
    {
        if (!_motionEnabled || !UiKit.MotionEnabled || !_attached || !IsAttachedToWindow)
        {
            // 关闭动效/未挂载：清掉上一轮残留动画与定时器，直接静态显示印章。
            ResetStamp();
            _sealActive = true;
            _stampScale = 1f;
            _stampAlpha = 1f;
            _haloAlpha = 0f;
            Invalidate();
            return;
        }

        if (UiKit.LowEndDevice)
        {
            ResetStamp();
            _sealActive = true;
            _stampScale = 1f;
            _stampAlpha = 0f;
            var lowGeneration = _sealGeneration;
            var alphaAnim = ValueAnimator.OfFloat(0f, 1f);
            alphaAnim.SetDuration(110);
            alphaAnim.SetInterpolator(AnimatorUtil.Decel1);
            alphaAnim.Update += (_, e) =>
            {
                if (lowGeneration != _sealGeneration || !_attached || !ReferenceEquals(_stampAnimator, alphaAnim))
                    return;
                _stampAlpha = (float)(e.Animation?.AnimatedValue ?? 1f);
                Invalidate();
            };
            alphaAnim.AnimationEnd += (_, _) =>
            {
                if (_stampAnimator == alphaAnim)
                    _stampAnimator = null;
                AnimatorUtil.CancelAndDispose(alphaAnim);
            };
            _stampAnimator = alphaAnim;
            AnimatorUtil.Start(alphaAnim);
            // 状态收束用定时器兜底：动画被打断也保证静态印章完全显现。
            PostDelayed(() =>
            {
                if (lowGeneration != _sealGeneration || !_sealActive || !_attached)
                    return;
                AnimatorUtil.CancelAndDispose(ref _stampAnimator);
                _stampScale = 1f;
                _stampAlpha = 1f;
                Invalidate();
            }, 110);
            Invalidate();
            return;
        }

        ResetStamp();
        _sealActive = true;
        _stampAlpha = 0f;
        _stampScale = 0.86f;
        _haloAlpha = 0f;
        var sealGeneration = _sealGeneration;

        // 环外柔光 480ms 一次
        var halo = ValueAnimator.OfFloat(0f, 1f);
        halo.SetDuration(480);
        halo.SetInterpolator(new global::Android.Views.Animations.LinearInterpolator());
        halo.Update += (_, e) =>
        {
            if (sealGeneration != _sealGeneration || !_attached || !ReferenceEquals(_haloAnimator, halo))
                return;
            var p = (float)(e.Animation?.AnimatedValue ?? 1f);
            _haloAlpha = (float)Math.Sin(Math.PI * Math.Clamp(p, 0f, 1f)) * 0.65f;
            Invalidate();
        };
        halo.AnimationEnd += (_, _) =>
        {
            if (_haloAnimator == halo)
                _haloAnimator = null;
            AnimatorUtil.CancelAndDispose(halo);
        };
        _haloAnimator = halo;
        AnimatorUtil.Start(halo);

        // 320ms 落定（唯一一次轻过冲）
        var stamp = ValueAnimator.OfFloat(0f, 1f);
        stamp.SetDuration(320);
        stamp.SetInterpolator(new global::Android.Views.Animations.OvershootInterpolator(1.2f));
        stamp.Update += (_, e) =>
        {
            if (sealGeneration != _sealGeneration || !_attached || !ReferenceEquals(_stampAnimator, stamp))
                return;
            var t = (float)(e.Animation?.AnimatedValue ?? 1f);
            _stampScale = 0.86f + 0.14f * t;
            _stampAlpha = Math.Clamp(t * 2.2f, 0f, 1f);
            Invalidate();
        };
        stamp.AnimationEnd += (_, _) =>
        {
            if (_stampAnimator == stamp)
                _stampAnimator = null;
            AnimatorUtil.CancelAndDispose(stamp);
        };
        _stampAnimator = stamp;
        AnimatorUtil.Start(stamp);

        PostDelayed(() =>
        {
            if (sealGeneration != _sealGeneration || !_sealActive || !_attached)
                return;
            _stampScale = 1f;
            _stampAlpha = 1f;
            Invalidate();
        }, 320);

        // 停留 1.2s → 300ms 淡出；停留与淡出结束都用定时器提交状态
        PostDelayed(() =>
        {
            if (sealGeneration != _sealGeneration || !_sealActive || !_attached)
                return;
            AnimatorUtil.CancelAndDispose(ref _stampFadeAnimator);
            var fade = ValueAnimator.OfFloat(1f, 0f);
            fade.SetDuration(300);
            fade.SetInterpolator(AnimatorUtil.Decel1);
            fade.Update += (_, e) =>
            {
                if (sealGeneration != _sealGeneration || !_attached || !ReferenceEquals(_stampFadeAnimator, fade))
                    return;
                _stampAlpha = (float)(e.Animation?.AnimatedValue ?? 0f);
                Invalidate();
            };
            fade.AnimationEnd += (_, _) =>
            {
                if (_stampFadeAnimator == fade)
                    _stampFadeAnimator = null;
                AnimatorUtil.CancelAndDispose(fade);
            };
            _stampFadeAnimator = fade;
            AnimatorUtil.Start(fade);
            PostDelayed(() =>
            {
                if (sealGeneration != _sealGeneration || !_attached)
                    return;
                _sealActive = false;
                _stampAlpha = 0f;
                _stampScale = 1f;
                _haloAlpha = 0f;
                Invalidate();
            }, 300);
        }, 320 + 1200);
    }

    protected override void OnAttachedToWindow()
    {
        base.OnAttachedToWindow();
        _attached = true;
    }

    protected override void OnDetachedFromWindow()
    {
        _attached = false;
        _pulseGeneration++;
        _sealGeneration++;
        // 先提交进度环最终状态，避免常驻复用视图在切换页面后停在半途。
        _ratio = _targetRatio;
        _displayedCount = _stats.Settled;
        UpdateTexts();
        var keepStaticSeal = _sealActive && (!_motionEnabled || UiKit.LowEndDevice || !UiKit.MotionEnabled)
                             && _stampAnimator == null;
        AnimatorUtil.CancelAndDispose(ref _ratioAnimator);
        AnimatorUtil.CancelAndDispose(ref _stampAnimator);
        AnimatorUtil.CancelAndDispose(ref _stampFadeAnimator);
        AnimatorUtil.CancelAndDispose(ref _haloAnimator);
        if (!keepStaticSeal)
        {
            _sealActive = false;
            _stampAlpha = 0f;
            _stampScale = 1f;
            _haloAlpha = 0f;
        }

        base.OnDetachedFromWindow();
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        float w = Width;
        float h = Height;
        if (w <= 0 || h <= 0)
            return;

        // 青笺日签 hero：左侧是今天真实的落定数，右侧是环，底部是一周七个真实自然日。
        // 颜色只是辅助：每个状态同时有日期数字、位置、独立文案，不单靠青/金/灰区分。
        _cardBg.SetColor(Palette.SurfaceGlass);
        _cardBg.SetStroke(Math.Max(1, UiKit.Dp(1)), _running ? Palette.AccentTint(110) : Palette.Line);
        _cardBg.SetBounds(0, 0, (int)w, (int)h);
        _cardBg.Draw(canvas);

        float pad = UiKit.Dpf(18);
        float radius = UiKit.Dpf(47);
        float stroke = UiKit.Dpf(8);
        float cx = w - pad - stroke / 2f - radius;
        float cy = UiKit.Dpf(112);
        float ringLeft = cx - radius - stroke / 2f;

        // 水彩柔光只铺在环周围；外圈细虚线像笺纸压纹，不参与进度比例。
        _paint.SetStyle(Paint.Style.Fill);
        _paint.SetShader(null);
        _paint.SetPathEffect(null);
        _paint.Color = Palette.AccentSoft;
        canvas.DrawCircle(cx, cy, radius + stroke + UiKit.Dpf(3), _paint);
        _paint.SetStyle(Paint.Style.Stroke);
        _paint.StrokeWidth = UiKit.Dpf(1.05f);
        _paint.Color = Palette.AccentTint(_running ? 112 : 66);
        _paint.SetPathEffect(_dashEffect);
        canvas.DrawCircle(cx, cy, radius + UiKit.Dpf(7.4f), _paint);
        _paint.SetPathEffect(null);

        _paint.StrokeCap = Paint.Cap.Round;
        _paint.StrokeWidth = stroke;
        _paint.Color = Palette.AccentTint(Palette.IsLight ? 32 : 40);
        canvas.DrawCircle(cx, cy, radius, _paint);

        if (_ratio > 0.001f)
        {
            _arcRect.Set(cx - radius, cy - radius, cx + radius, cy + radius);
            using var sweep = new SweepGradient(cx, cy,
                new[] { Palette.Accent2.ToArgb(), Palette.Accent3.ToArgb(), Palette.PrimaryStart.ToArgb(), Palette.PrimaryEnd.ToArgb(), Palette.Accent2.ToArgb() },
                new[] { 0f, 0.24f, 0.46f, 0.72f, 1f });
            _paint.SetShader(sweep);
            canvas.DrawArc(_arcRect, -90, 360f * Math.Clamp(_ratio, 0f, 1f), false, _paint);
            _paint.SetShader(null);
        }

        // 顶端：衬线小标题 + 两片嫩叶，右侧是暖纸日期胶囊。
        _textPaint.SetTypeface(_serifBold);
        _textPaint.TextSize = UiKit.Dpf(19f);
        _textPaint.Color = Palette.Text;
        _textPaint.TextAlign = Paint.Align.Left;
        _textPaint.LetterSpacing = 0f;
        float headerBaseline = UiKit.Dpf(34);
        float leafX = pad;
        // 正常状态的外层区块标题已经写着“今日日签”，画布内只留嫩叶，不把同一行标题印两遍。
        // 只有进行中 / 等待第一张 / 详情等真正不同的状态才在卡内补充短句。
        if (_titleText != "今日日签")
        {
            canvas.DrawText(_titleText, pad, headerBaseline, _textPaint);
            leafX = pad + _textPaint.MeasureText(_titleText) + UiKit.Dpf(5);
        }
        _ornamentPaint.SetStyle(Paint.Style.Fill);
        BotanicalArt.DrawLeaf(canvas, _ornamentPaint, _ornamentPaint,
            leafX, UiKit.Dpf(29), leafX + UiKit.Dpf(15), UiKit.Dpf(18), UiKit.Dpf(4.2f),
            Palette.Alpha(Palette.Accent, 0.17f), Palette.Alpha(Palette.Accent, 0.68f));
        BotanicalArt.DrawLeaf(canvas, _ornamentPaint, _ornamentPaint,
            leafX + UiKit.Dpf(2), UiKit.Dpf(31), leafX + UiKit.Dpf(10), UiKit.Dpf(39), UiKit.Dpf(3f),
            Palette.Alpha(Palette.WarmLeaf, 0.25f), Palette.Alpha(Palette.Amber, 0.55f));

        _textPaint.SetTypeface(_sans);
        _textPaint.TextSize = UiKit.Dpf(10f);
        var dateWidth = _textPaint.MeasureText(_dateText);
        float pillTop = UiKit.Dpf(14);
        float pillH = UiKit.Dpf(26);
        float pillPad = UiKit.Dpf(11);
        float pillW = dateWidth + pillPad * 2;
        var pill = new RectF(w - pad - pillW, pillTop, w - pad, pillTop + pillH);
        _fillRound(canvas, pill, pillH / 2f, Palette.Surface2, Palette.LineTint(56), Math.Max(1f, UiKit.Dpf(1)));
        _textPaint.Color = Palette.Text2;
        _textPaint.TextAlign = Paint.Align.Center;
        canvas.DrawText(_dateText, pill.CenterX(), pill.CenterY() + UiKit.Dpf(3.6f), _textPaint);

        // 左侧：今天的真实落定数与目标，数字用大号衬线突出，比例放在环心避免重复。
        _textPaint.SetTypeface(_sans);
        _textPaint.TextSize = UiKit.Dpf(11.5f);
        _textPaint.Color = Palette.Text2;
        _textPaint.TextAlign = Paint.Align.Left;
        canvas.DrawText("今日已落定", pad, UiKit.Dpf(74), _textPaint);

        _textPaint.SetTypeface(_serifBold);
        _textPaint.TextSize = UiKit.Dpf(_countText.Length >= 4 ? 32f : _countText.Length == 3 ? 36f : 42f);
        _textPaint.Color = Palette.Accent;
        float numberBaseline = UiKit.Dpf(128);
        canvas.DrawText(_countText, pad, numberBaseline, _textPaint);
        float countWidth = _textPaint.MeasureText(_countText);
        _textPaint.SetTypeface(_sans);
        _textPaint.TextSize = UiKit.Dpf(14f);
        _textPaint.Color = Palette.Text3;
        canvas.DrawText(_totalText, pad + countWidth + UiKit.Dpf(4), numberBaseline - UiKit.Dpf(1), _textPaint);

        _fillRound(canvas, new RectF(pad + UiKit.Dpf(1), numberBaseline + UiKit.Dpf(8), pad + UiKit.Dpf(29), numberBaseline + UiKit.Dpf(11)),
            UiKit.Dpf(1.5f), Palette.AccentTint(Palette.IsLight ? 146 : 178), null, 0);

        _textPaint.SetTypeface(_sans);
        _textPaint.TextSize = UiKit.Dpf(10.8f);
        _textPaint.Color = Palette.Text2;
        _textPaint.TextAlign = Paint.Align.Left;
        canvas.Save();
        canvas.ClipRect(pad, UiKit.Dpf(144), ringLeft - UiKit.Dpf(5), UiKit.Dpf(175));
        canvas.DrawText(_descText, pad, UiKit.Dpf(164), _textPaint);
        canvas.Restore();

        // 环心：12 / 16 与百分比。落定印章出现时暂时让位给日印，结束后恢复。
        if (!_sealActive)
        {
            var countLabel = _countText;
            var totalLabel = _totalText;
            _textPaint.SetTypeface(_sansBold);
            _textPaint.TextSize = UiKit.Dpf(countLabel.Length >= 3 ? 21f : 25f);
            var innerCountW = _textPaint.MeasureText(countLabel);
            _textPaint.SetTypeface(_sans);
            _textPaint.TextSize = UiKit.Dpf(13.5f);
            var innerTotalW = _textPaint.MeasureText(totalLabel);
            var innerGap = UiKit.Dpf(2);
            var innerStart = cx - (innerCountW + innerGap + innerTotalW) / 2f;
            var innerBaseline = cy + UiKit.Dpf(2);
            _textPaint.SetTypeface(_sansBold);
            _textPaint.TextSize = UiKit.Dpf(countLabel.Length >= 3 ? 21f : 25f);
            _textPaint.Color = Palette.Text;
            _textPaint.TextAlign = Paint.Align.Left;
            canvas.DrawText(countLabel, innerStart, innerBaseline, _textPaint);
            _textPaint.SetTypeface(_sans);
            _textPaint.TextSize = UiKit.Dpf(13.5f);
            _textPaint.Color = Palette.Text3;
            canvas.DrawText(totalLabel, innerStart + innerCountW + innerGap, innerBaseline - UiKit.Dpf(1), _textPaint);

            var percentText = $"{Math.Round(Math.Clamp(_ratio, 0f, 1f) * 100f):0}%";
            _textPaint.SetTypeface(_sansBold);
            _textPaint.TextSize = UiKit.Dpf(11.5f);
            _textPaint.Color = Palette.Accent;
            _textPaint.TextAlign = Paint.Align.Center;
            canvas.DrawText(percentText, cx, cy + UiKit.Dpf(20), _textPaint);
        }

        // 一周七格：真实日期落在实际星期位置；已完成实心、未完成暖金、今天青环、未来留白。
        float timelineY = h - UiKit.Dpf(82);
        float colW = (w - pad * 2) / 7f;
        float firstX = pad + colW * 0.5f;
        float lastX = pad + colW * 6.5f;
        _paint.SetStyle(Paint.Style.Stroke);
        _paint.StrokeWidth = Math.Max(1f, UiKit.Dpf(1.35f));
        _paint.StrokeCap = Paint.Cap.Round;
        _paint.Color = Palette.LineTint(48);
        _paint.SetPathEffect(null);
        _paint.SetShader(null);
        canvas.DrawLine(firstX, timelineY, lastX, timelineY, _paint);
        for (var i = 1; i < 7; i++)
        {
            if (_dayStates[i - 1] == DaySignState.Complete && _dayStates[i] == DaySignState.Complete)
            {
                _paint.Color = Palette.AccentTint(130);
                _paint.StrokeWidth = Math.Max(1f, UiKit.Dpf(2f));
                canvas.DrawLine(pad + colW * (i - 0.5f), timelineY, pad + colW * (i + 0.5f), timelineY, _paint);
            }
        }

        var today = DateTime.Today;
        var todayIndex = ((int)today.DayOfWeek + 6) % 7;
        var weekStart = today.AddDays(-todayIndex);
        var weekNames = new[] { "一", "二", "三", "四", "五", "六", "日" };
        for (var i = 0; i < 7; i++)
        {
            float x = pad + colW * (i + 0.5f);
            var date = weekStart.AddDays(i);
            var state = _dayStates[i];
            var isToday = i == todayIndex;
            var isFuture = date > today;
            Color fill;
            Color edge;
            Color ink;
            Color labelTone;
            string label;
            if (isFuture)
            {
                fill = Palette.Surface2;
                edge = Palette.LineTint(55);
                ink = Palette.Text4;
                labelTone = Palette.Text4;
                label = "未到";
            }
            else if (isToday && _running)
            {
                fill = Palette.Surface;
                edge = Palette.Accent;
                ink = Palette.Accent;
                labelTone = Palette.Accent;
                label = "签到中";
            }
            else if (state == DaySignState.Complete)
            {
                fill = Palette.Accent;
                edge = Palette.Accent;
                ink = Palette.AccentInk;
                labelTone = Palette.Accent;
                label = "已完成";
            }
            else if (state == DaySignState.Incomplete)
            {
                fill = Palette.WarningSoft;
                edge = Palette.Warning;
                ink = Palette.Warning;
                labelTone = Palette.Warning;
                label = "未完成";
            }
            else if (isToday)
            {
                fill = Palette.Surface;
                edge = Palette.Accent;
                ink = Palette.Accent;
                labelTone = Palette.Accent;
                label = "待签到";
            }
            else
            {
                fill = Palette.Surface2;
                edge = Palette.LineTint(55);
                ink = Palette.Text4;
                labelTone = Palette.Text4;
                label = "无记录";
            }

            float r = UiKit.Dpf(14f);
            if (isToday)
            {
                _paint.SetStyle(Paint.Style.Stroke);
                _paint.StrokeWidth = Math.Max(1f, UiKit.Dpf(1.1f));
                _paint.Color = Palette.AccentTint(_running ? 128 : 76);
                canvas.DrawCircle(x, timelineY, r + UiKit.Dpf(3.2f), _paint);
            }
            _fillRound(canvas, new RectF(x - r, timelineY - r, x + r, timelineY + r), r, fill, edge, Math.Max(1f, UiKit.Dpf(1.35f)));

            _textPaint.SetTypeface(_sansBold);
            _textPaint.TextSize = UiKit.Dpf(10.2f);
            _textPaint.Color = ink;
            _textPaint.TextAlign = Paint.Align.Center;
            canvas.DrawText(date.Day.ToString(System.Globalization.CultureInfo.InvariantCulture), x, timelineY + UiKit.Dpf(3.6f), _textPaint);

            _textPaint.SetTypeface(isToday ? _sansBold : _sans);
            _textPaint.TextSize = UiKit.Dpf(10.5f);
            _textPaint.Color = isToday ? Palette.Accent : Palette.Text3;
            canvas.DrawText(weekNames[i], x, timelineY + UiKit.Dpf(27f), _textPaint);

            _textPaint.SetTypeface(_sans);
            _textPaint.TextSize = UiKit.Dpf(9.2f);
            _textPaint.Color = labelTone;
            canvas.DrawText(label, x, timelineY + UiKit.Dpf(42f), _textPaint);
        }

        if (_sealActive && _stampAlpha > 0f)
            DrawStamp(canvas, cx, cy);
    }

    private void _fillRound(Canvas canvas, RectF rect, float radius, Color fill, Color? stroke, float strokeWidth)
    {
        _paint.SetStyle(Paint.Style.Fill);
        _paint.SetShader(null);
        _paint.SetPathEffect(null);
        _paint.Color = fill;
        canvas.DrawRoundRect(rect, radius, radius, _paint);
        if (stroke.HasValue)
        {
            _paint.SetStyle(Paint.Style.Stroke);
            _paint.StrokeWidth = strokeWidth;
            _paint.Color = stroke.Value;
            canvas.DrawRoundRect(rect, radius, radius, _paint);
        }
    }

    private string BuildDescription()
    {
        var total = _stats.Total;
        if (total == 0)
            return "添加账号，开始每日签到";
        if (_running)
            return "正在签到，请稍候…";
        if (_stats.Failed > 0)
            return $"还有 {_stats.Failed} 个未完成";
        if (_stats.Settled >= total)
            return "今日签到已全部落定";
        if (_stats.Settled == 0)
            return $"还有 {total} 个待签到";
        return $"还有 {total - _stats.Settled} 个待处理";
    }

    private void DrawStatItem(Canvas canvas, float centerX, float cy, Color dotColor, string label, string valueText)
    {
        _textPaint.SetTypeface(_sans);
        _textPaint.TextSize = UiKit.Dpf(10f);
        var labelW = _textPaint.MeasureText(label);
        _textPaint.SetTypeface(_monoBold);
        _textPaint.TextSize = UiKit.Dpf(11.5f);
        var valueW = _textPaint.MeasureText(valueText);
        float dotD = UiKit.Dpf(6);
        float gap = UiKit.Dpf(4);
        float totalW = dotD + gap + labelW + gap + valueW;
        float x = centerX - totalW / 2f;

        _paint.SetStyle(Paint.Style.Fill);
        _paint.SetShader(null);
        _paint.SetPathEffect(null);
        _paint.Color = dotColor;
        canvas.DrawCircle(x + dotD / 2f, cy, dotD / 2f, _paint);

        float baseline = cy + UiKit.Dpf(3.5f);
        _textPaint.SetTypeface(_sans);
        _textPaint.TextSize = UiKit.Dpf(10f);
        _textPaint.Color = Palette.Text3;
        _textPaint.TextAlign = Paint.Align.Left;
        canvas.DrawText(label, x + dotD + gap, baseline, _textPaint);

        _textPaint.SetTypeface(_monoBold);
        _textPaint.TextSize = UiKit.Dpf(11.5f);
        _textPaint.Color = Palette.Text;
        canvas.DrawText(valueText, x + dotD + gap + labelW + gap, baseline, _textPaint);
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

    private void DrawStamp(Canvas canvas, float cx, float cy)
    {
        float alpha = Math.Clamp(_stampAlpha, 0f, 1f);
        if (alpha <= 0.001f)
            return;
        // 环外柔光 480ms 一次（环外描边，不铺满卡片）
        if (_haloAlpha > 0.01f)
        {
            _haloPaint.Color = Palette.Alpha(Palette.Accent, _haloAlpha * alpha);
            canvas.DrawCircle(cx, cy, UiKit.Dpf(34), _haloPaint);
        }

        // 48dp「日印」小印章（容器按可见比例放大到 78dp，居中盖在进度环上）
        DaymarkArt.Draw(canvas, cx, cy, UiKit.Dpf(78f),
            alpha: alpha,
            scale: Math.Clamp(_stampScale, 0.5f, 1.3f),
            frameProgress: 1f,
            barProgress: 1f,
            settleProgress: 1f,
            bloomAlpha: 0.4f * alpha);
    }

    private void DrawCenteredText(Canvas canvas, string text, float cx, float baseline, float sizeSp, Color color, bool bold, bool mono)
    {
        _textPaint.SetTypeface(mono ? (bold ? _monoBold : _mono) : (bold ? _sansBold : _sans));
        _textPaint.TextSize = UiKit.Dpf(sizeSp);
        _textPaint.Color = color;
        _textPaint.TextAlign = Paint.Align.Center;
        canvas.DrawText(text, cx, baseline, _textPaint);
        _textPaint.TextAlign = Paint.Align.Left;
    }
}

public enum QrVisualState
{
    Loading,
    Waiting,
    Scanned,
    Expired,
    Done,
    Error,
}

/// <summary>二维码面板：骨架 -> 等待扫码 + 激光扫描 -> 已扫码 -> 已过期蒙层 -> 成功圆环。</summary>
public sealed class QrCodeView : View
{
    private readonly Paint _paint = new(PaintFlags.AntiAlias);
    private Bitmap? _image;
    private QrVisualState _state = QrVisualState.Loading;
    private float _laserT;
    private float _doneT;
    private ValueAnimator? _laserAnimator;
    private ValueAnimator? _doneAnimator;
    private bool _motionEnabled = true;

    public QrCodeView(Context context) : base(context)
    {
        LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(264), UiKit.Dp(264));
    }

    public bool MotionEnabled
    {
        get => _motionEnabled;
        set
        {
            _motionEnabled = value;
            if (!value)
            {
                StopLaser();
                _doneT = _state == QrVisualState.Done ? 1f : 0f;
                Invalidate();
            }
            else if (_state is QrVisualState.Waiting or QrVisualState.Scanned)
            {
                StartLaser();
            }
        }
    }

    public void SetLoading()
    {
        _image = null;
        _state = QrVisualState.Loading;
        StopLaser();
        Invalidate();
    }

    public void SetImage(Bitmap image, QrVisualState state)
    {
        _image = image;
        _state = state;
        if (_motionEnabled && state is QrVisualState.Waiting or QrVisualState.Scanned)
            StartLaser();
        else
            StopLaser();
        Invalidate();
    }

    public void SetState(QrVisualState state)
    {
        _state = state;
        if (state is QrVisualState.Waiting or QrVisualState.Scanned)
        {
            if (_motionEnabled)
                StartLaser();
        }
        else
        {
            StopLaser();
        }

        if (state == QrVisualState.Done)
            PlayDone();
        Invalidate();
    }

    public void PlayDone()
    {
        AnimatorUtil.CancelAndDispose(ref _doneAnimator);
        if (!_motionEnabled || !IsAttachedToWindow)
        {
            _doneT = 1f;
            Invalidate();
            return;
        }

        _doneT = 0f;
        var animator = ValueAnimator.OfFloat(0f, 1f);
        animator.SetDuration(450);
        animator.SetInterpolator(new global::Android.Views.Animations.OvershootInterpolator(1.6f));
        animator.Update += (_, e) =>
        {
            if (!ReferenceEquals(_doneAnimator, animator) || !IsAttachedToWindow)
                return;
            _doneT = (float)(e.Animation?.AnimatedValue ?? 1f);
            Invalidate();
        };
        animator.AnimationEnd += (_, _) =>
        {
            if (_doneAnimator == animator)
                _doneAnimator = null;
            AnimatorUtil.CancelAndDispose(animator);
        };
        _doneAnimator = animator;
        AnimatorUtil.Start(animator);
    }

    protected override void OnAttachedToWindow()
    {
        base.OnAttachedToWindow();
        if (_motionEnabled && _state is QrVisualState.Waiting or QrVisualState.Scanned)
            StartLaser();
    }

    protected override void OnDetachedFromWindow()
    {
        StopLaser();
        AnimatorUtil.CancelAndDispose(ref _doneAnimator);
        base.OnDetachedFromWindow();
    }

    private void StartLaser()
    {
        if (_laserAnimator != null || !IsAttachedToWindow)
            return;
        var animator = ValueAnimator.OfFloat(0f, 1f);
        animator.SetDuration(2600);
        animator.RepeatCount = ValueAnimator.Infinite;
        animator.SetInterpolator(new global::Android.Views.Animations.AccelerateDecelerateInterpolator());
        animator.Update += (_, e) =>
        {
            if (!ReferenceEquals(_laserAnimator, animator) || !IsAttachedToWindow)
                return;
            _laserT = (float)(e.Animation?.AnimatedValue ?? 0f);
            Invalidate();
        };
        _laserAnimator = animator;
        AnimatorUtil.Start(animator);
    }

    private void StopLaser()
    {
        AnimatorUtil.CancelAndDispose(ref _laserAnimator);
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        float w = Width;
        float h = Height;
        if (w <= 0 || h <= 0)
            return;
        var rect = new RectF(0, 0, w, h);

        using (var card = new GradientDrawable())
        {
            card.SetCornerRadius(UiKit.Dpf(14));
            card.SetColor(Color.White);
            card.SetBounds(0, 0, (int)w, (int)h);
            card.Draw(canvas);
        }

        float pad = UiKit.Dpf(18);
        var qrRect = new RectF(pad, pad, w - pad, h - pad);

        if (_image != null)
        {
            var src = new Rect(0, 0, _image.Width, _image.Height);
            canvas.DrawBitmap(_image, src, qrRect, _paint);
        }
        else if (_state == QrVisualState.Loading)
        {
            DrawSkeleton(canvas, qrRect);
        }

        if (_state == QrVisualState.Waiting || _state == QrVisualState.Scanned)
        {
            canvas.Save();
            using var clip = new Path();
            clip.AddRoundRect(qrRect, UiKit.Dpf(8), UiKit.Dpf(8), Path.Direction.Cw!);
            canvas.ClipPath(clip);
            float y = qrRect.Top + qrRect.Height() * _laserT;
            using var laser = new LinearGradient(0, y - UiKit.Dpf(26), 0, y + UiKit.Dpf(4),
                new[] { Color.Transparent.ToArgb(), Palette.AccentTint(70).ToArgb(), Palette.Accent.ToArgb() },
                new[] { 0f, 0.75f, 1f }, Shader.TileMode.Clamp!);
            using var laserPaint = new Paint(PaintFlags.AntiAlias);
            laserPaint.SetShader(laser);
            canvas.DrawRect(qrRect.Left, y - UiKit.Dpf(26), qrRect.Right, y + UiKit.Dpf(2), laserPaint);
            laserPaint.SetShader(null);
            laserPaint.Color = Palette.Accent;
            laserPaint.StrokeWidth = UiKit.Dpf(2f);
            canvas.DrawLine(qrRect.Left, y, qrRect.Right, y, laserPaint);
            canvas.Restore();
        }

        // corner marks
        float cornerInset = UiKit.Dpf(9);
        float cornerLen = UiKit.Dpf(18);
        using var cornerPaint = new Paint(PaintFlags.AntiAlias);
        cornerPaint.SetStyle(Paint.Style.Stroke);
        cornerPaint.StrokeWidth = UiKit.Dpf(2.4f);
        cornerPaint.StrokeCap = Paint.Cap.Round;
        cornerPaint.StrokeJoin = Paint.Join.Round;
        cornerPaint.Color = Palette.Alpha(Palette.Accent, 0.9f);
        var pulse = _motionEnabled ? (float)(0.75 + 0.25 * Math.Sin(_laserT * Math.PI * 2)) : 0.85f;
        cornerPaint.Alpha = (int)(255 * pulse);
        DrawCorner(canvas, cornerInset, cornerInset, 1, 1, cornerLen, cornerPaint);
        DrawCorner(canvas, w - cornerInset, cornerInset, -1, 1, cornerLen, cornerPaint);
        DrawCorner(canvas, cornerInset, h - cornerInset, 1, -1, cornerLen, cornerPaint);
        DrawCorner(canvas, w - cornerInset, h - cornerInset, -1, -1, cornerLen, cornerPaint);

        if (_state == QrVisualState.Expired)
        {
            canvas.Save();
            using var overlay = new Path();
            overlay.AddRoundRect(rect, UiKit.Dpf(14), UiKit.Dpf(14), Path.Direction.Cw!);
            canvas.ClipPath(overlay);
            using var dim = new Paint(PaintFlags.AntiAlias);
            dim.Color = Color.Argb(210, 6, 14, 18);
            canvas.DrawRect(rect, dim);
            canvas.Restore();
            DrawOverlayText(canvas, "二维码已过期", "点击下方「刷新二维码」重新获取", Color.ParseColor("#FFB3B3"));
        }
        else if (_state == QrVisualState.Error)
        {
            canvas.Save();
            using var overlay = new Path();
            overlay.AddRoundRect(rect, UiKit.Dpf(14), UiKit.Dpf(14), Path.Direction.Cw!);
            canvas.ClipPath(overlay);
            using var dim = new Paint(PaintFlags.AntiAlias);
            dim.Color = Color.Argb(210, 6, 14, 18);
            canvas.DrawRect(rect, dim);
            canvas.Restore();
            DrawOverlayText(canvas, "二维码暂不可用", "请点击下方「刷新二维码」重试", Color.ParseColor("#FFB3B3"));
        }
        else if (_state == QrVisualState.Done)
        {
            float cx = w / 2f;
            float cy = h / 2f;
            float scale = Math.Clamp(_doneT, 0.2f, 1.15f);
            float radius = UiKit.Dpf(46) * scale;
            using var circle = new Paint(PaintFlags.AntiAlias);
            circle.SetShader(new RadialGradient(cx, cy, radius,
                new[] { Palette.AccentGradientStart.ToArgb(), Palette.AccentGradientMid.ToArgb(), Palette.AccentGradientEnd.ToArgb() },
                new[] { 0f, 0.6f, 1f }, Shader.TileMode.Clamp!));
            canvas.DrawCircle(cx, cy, radius, circle);
            circle.SetShader(null);
            circle.SetStyle(Paint.Style.Stroke);
            circle.StrokeWidth = UiKit.Dpf(2.4f);
            circle.Color = Palette.InkAlpha(220);
            canvas.DrawCircle(cx, cy, radius, circle);
            circle.SetStyle(Paint.Style.Stroke);
            circle.StrokeWidth = UiKit.Dpf(4f);
            circle.StrokeCap = Paint.Cap.Round;
            circle.StrokeJoin = Paint.Join.Round;
            circle.Color = Palette.AccentInk;
            using var check = new Path();
            check.MoveTo(cx - radius * 0.36f, cy + radius * 0.02f);
            check.LineTo(cx - radius * 0.08f, cy + radius * 0.28f);
            check.LineTo(cx + radius * 0.40f, cy - radius * 0.24f);
            canvas.DrawPath(check, circle);
        }
    }

    private void DrawSkeleton(Canvas canvas, RectF rect)
    {
        using var shimmer = new LinearGradient(rect.Left, rect.Top, rect.Right, rect.Bottom,
            new[] { Color.ParseColor("#EEF3F2").ToArgb(), Color.ParseColor("#D5E5E2").ToArgb(), Color.ParseColor("#EEF3F2").ToArgb() },
            new[] { 0f, 0.5f, 1f }, Shader.TileMode.Clamp!);
        using var paint = new Paint(PaintFlags.AntiAlias);
        paint.SetShader(shimmer);
        canvas.DrawRoundRect(rect, UiKit.Dpf(8), UiKit.Dpf(8), paint);
        paint.SetShader(null);
        paint.Color = Color.Argb(30, 4, 33, 29);
        paint.SetStyle(Paint.Style.Stroke);
        paint.StrokeWidth = UiKit.Dpf(2f);
        var cx = rect.CenterX();
        var cy = rect.CenterY();
        canvas.DrawArc(new RectF(cx - UiKit.Dpf(18), cy - UiKit.Dpf(18), cx + UiKit.Dpf(18), cy + UiKit.Dpf(18)),
            _laserT * 360f, 250, false, paint);
    }

    private void DrawOverlayText(Canvas canvas, string title, string hint, Color color)
    {
        using var paint = new Paint(PaintFlags.AntiAlias);
        paint.SetTypeface(UiKit.Sans(true));
        paint.TextSize = UiKit.Dpf(13f);
        paint.Color = Color.White;
        paint.TextAlign = Paint.Align.Center;
        canvas.DrawText(title, Width / 2f, Height / 2f - UiKit.Dpf(4), paint);
        paint.SetTypeface(UiKit.Sans(false));
        paint.TextSize = UiKit.Dpf(10.5f);
        // 遮罩始终覆盖在白色二维码卡片上，使用固定的浅色文字保证深浅主题下都可读。
        paint.Color = Color.ParseColor("#DCE7E6");
        canvas.DrawText(hint, Width / 2f, Height / 2f + UiKit.Dpf(18), paint);
        paint.Color = color;
        paint.TextSize = UiKit.Dpf(11f);
        paint.SetTypeface(UiKit.Sans(true));
        canvas.DrawText("请点击下方刷新", Width / 2f, Height / 2f + UiKit.Dpf(42), paint);
    }

    private static void DrawCorner(Canvas canvas, float x, float y, int sx, int sy, float len, Paint paint)
    {
        using var path = new Path();
        path.MoveTo(x + sx * len, y);
        path.LineTo(x, y);
        path.LineTo(x, y + sy * len);
        canvas.DrawPath(path, paint);
    }
}

/// <summary>CK06 运行中当前账号左侧 3dp 呼吸条：完整模式 900ms 往返（alpha 0.35↔1），低端/关闭静止 0.75。</summary>
public sealed class PulseBarView : View
{
    private ValueAnimator? _animator;
    private bool _attached;
    private bool _windowVisible = true;
    private bool _scrollPaused;
    private int _pauseGeneration;

    public PulseBarView(Context context) : base(context)
    {
        SetBackgroundColor(Palette.Accent);
        ApplyStaticAlpha();
    }

    private bool ShouldRun => AnimatorUtil.Ambient && _attached && _windowVisible && !_scrollPaused;

    private void ApplyStaticAlpha()
    {
        Alpha = AnimatorUtil.FullMotion ? 0.35f : 0.75f;
    }

    private void UpdateAnimator()
    {
        if (ShouldRun)
            Start();
        else
            Stop();
    }

    private void Start()
    {
        if (_animator != null)
            return;
        var animator = ValueAnimator.OfFloat(0.35f, 1f);
        animator.SetDuration(900);
        animator.RepeatCount = ValueAnimator.Infinite;
        animator.RepeatMode = ValueAnimatorRepeatMode.Reverse;
        animator.SetInterpolator(new global::Android.Views.Animations.LinearInterpolator());
        animator.Update += (_, e) => Alpha = (float)(e.Animation?.AnimatedValue ?? 1f);
        _animator = animator;
        AnimatorUtil.Start(animator);
    }

    private void Stop()
    {
        AnimatorUtil.CancelAndDispose(ref _animator);
        ApplyStaticAlpha();
    }

    /// <summary>滚动期间立即停呼吸，停止滚动约 160ms 后恢复。</summary>
    public void PauseBriefly()
    {
        if (!AnimatorUtil.Ambient || !_attached)
            return;
        _scrollPaused = true;
        var generation = ++_pauseGeneration;
        UpdateAnimator();
        PostDelayed(() =>
        {
            if (generation == _pauseGeneration)
            {
                _scrollPaused = false;
                UpdateAnimator();
            }
        }, 160);
    }

    protected override void OnAttachedToWindow()
    {
        base.OnAttachedToWindow();
        _attached = true;
        UpdateAnimator();
    }

    protected override void OnDetachedFromWindow()
    {
        _attached = false;
        _pauseGeneration++;
        AnimatorUtil.CancelAndDispose(ref _animator);
        base.OnDetachedFromWindow();
    }

    protected override void OnWindowVisibilityChanged(ViewStates visibility)
    {
        base.OnWindowVisibilityChanged(visibility);
        _windowVisible = visibility == ViewStates.Visible;
        if (!_windowVisible)
        {
            if (_animator != null)
            {
                AnimatorUtil.CancelAndDispose(ref _animator);
                ApplyStaticAlpha();
            }
        }
        else
        {
            UpdateAnimator();
        }
    }
}

/// <summary>下拉刷新结果：成功 / 已是最新 / 失败（失败同时由页面常驻错误条承接重试，不再 Toast）。</summary>
public readonly record struct RefreshOutcome(bool Success, bool Empty = false, string? Message = null);

/// <summary>
/// 下拉刷新容器（RF01–RF03）：阻尼 0.35、阈值 72dp、上限 96dp；状态机
/// Idle → Pulling → Armed → Refreshing → Result(ok/empty/fail) → Collapsing。
/// 关闭氛围动效时仍可拖动与显示状态文字，只是不做回弹/淡出动画。
/// </summary>
public sealed class PullRefreshLayout : FrameLayout
{
    private readonly PageScrollView _scroll;
    private readonly Func<Task<RefreshOutcome>> _onRefresh;
    private readonly LinearLayout _indicator;
    private readonly ImageView _arrow;
    private readonly SpinnerView _spinner;
    private readonly View _resultDot;
    private readonly TextView _label;
    private float _downRawY;
    private float _pull;
    private bool _dragging;
    private bool _refreshing;
    private bool _resultPhase;
    private ValueAnimator? _pullAnimator;
    private int _stateGeneration;

    public PullRefreshLayout(Context context, PageScrollView scroll, Func<Task<RefreshOutcome>> onRefresh) : base(context)
    {
        _scroll = scroll;
        _onRefresh = onRefresh;
        AddView(scroll, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        _indicator = new LinearLayout(context) { Orientation = Orientation.Horizontal };
        _indicator.SetGravity(GravityFlags.CenterVertical);
        _indicator.SetPadding(UiKit.Dp(12), 0, UiKit.Dp(12), 0);
        _indicator.Background = UiKit.Gradient(Palette.PanelStart, Palette.PanelEnd, 999, Palette.LineStrong, 1);
        _indicator.Elevation = UiKit.Dpf(4);
        _arrow = new ImageView(context);
        _arrow.SetImageResource(Resource.Drawable.ic_refresh);
        _arrow.SetColorFilter(Palette.Accent, PorterDuff.Mode.SrcIn);
        _indicator.AddView(_arrow, new LinearLayout.LayoutParams(UiKit.Dp(14), UiKit.Dp(14)));
        _spinner = new SpinnerView(context) { Visibility = ViewStates.Gone };
        _spinner.SetColor(Palette.Accent);
        _indicator.AddView(_spinner, new LinearLayout.LayoutParams(UiKit.Dp(14), UiKit.Dp(14)));
        _resultDot = new View(context);
        _resultDot.Background = UiKit.RoundRect(Palette.Success, 999);
        _resultDot.Visibility = ViewStates.Gone;
        var dotLp = new LinearLayout.LayoutParams(UiKit.Dp(7), UiKit.Dp(7))
        {
            RightMargin = UiKit.Dp(6),
        };
        _indicator.AddView(_resultDot, dotLp);
        _label = UiKit.Text(context, "下拉刷新登录状态", 11.5f, Palette.Text2);
        _label.SetPadding(UiKit.Dp(6), 0, 0, 0);
        _indicator.AddView(_label);
        var lp = new LayoutParams(ViewGroup.LayoutParams.WrapContent, UiKit.Dp(34))
        {
            Gravity = GravityFlags.Top | GravityFlags.CenterHorizontal,
            TopMargin = UiKit.Dp(6),
        };
        AddView(_indicator, lp);
        _indicator.TranslationY = -UiKit.Dpf(52);
        _indicator.Alpha = 0f;
    }

    public override bool OnInterceptTouchEvent(MotionEvent? ev)
    {
        // 关闭氛围动效也必须能下拉刷新（修正旧版 !UiKit.MotionEnabled 直接拦截的问题）。
        if (ev == null || _refreshing)
            return false;
        switch (ev.ActionMasked)
        {
            case MotionEventActions.Down:
                _downRawY = ev.RawY;
                _dragging = false;
                return false;
            case MotionEventActions.Move:
                if (_scroll.ScrollY <= 0 && ev.RawY - _downRawY > UiKit.Dpf(8))
                {
                    _dragging = true;
                    _pull = 0f;
                    Parent?.RequestDisallowInterceptTouchEvent(true);
                    return true;
                }

                return false;
        }

        return false;
    }

    public override bool OnTouchEvent(MotionEvent? ev)
    {
        if (ev == null)
            return false;
        switch (ev.ActionMasked)
        {
            case MotionEventActions.Move:
                var dy = Math.Max(0f, ev.RawY - _downRawY);
                _pull = Math.Min(dy * 0.35f, UiKit.Dpf(96));
                ApplyPull();
                return true;
            case MotionEventActions.Up:
            case MotionEventActions.Cancel:
                _dragging = false;
                if (_pull >= UiKit.Dpf(72))
                    _ = StartRefreshAsync();
                else
                    AnimateResetPull();
                return true;
        }

        return true;
    }

    private void ApplyPull()
    {
        var threshold = UiKit.Dpf(72);
        _indicator.Alpha = Math.Clamp(_pull / UiKit.Dpf(28), 0f, 1f);
        _indicator.TranslationY = -UiKit.Dpf(52) + _pull;
        _scroll.TranslationY = _pull * 0.5f;
        _arrow.Rotation = UiKit.MotionEnabled ? _pull * 2.4f : 0f;
        _label.Text = _pull >= threshold ? "松开刷新登录状态" : "下拉刷新登录状态";
    }

    private void ApplyRefreshPull(float pull, float indicatorAlpha = 1f)
    {
        _pull = pull;
        var shown = Math.Min(pull, UiKit.Dpf(44));
        _indicator.Alpha = indicatorAlpha;
        _indicator.TranslationY = -UiKit.Dpf(52) + shown;
        _scroll.TranslationY = Math.Min(pull, UiKit.Dpf(26));
    }

    protected override void OnDetachedFromWindow()
    {
        _stateGeneration++;
        AnimatorUtil.CancelAndDispose(ref _pullAnimator);
        _refreshing = false;
        _resultPhase = false;
        _dragging = false;
        _pull = 0f;
        _scroll.TranslationY = 0f;
        _indicator.Alpha = 0f;
        _indicator.TranslationY = -UiKit.Dpf(52);
        base.OnDetachedFromWindow();
    }

    private void ResetVisualState()
    {
        _pull = 0f;
        _refreshing = false;
        _resultPhase = false;
        _arrow.Visibility = ViewStates.Visible;
        _arrow.Rotation = 0f;
        _arrow.Alpha = 1f;
        _spinner.Visibility = ViewStates.Gone;
        _spinner.Alpha = 1f;
        _resultDot.Visibility = ViewStates.Gone;
        _label.Text = "下拉刷新登录状态";
        _label.SetTextColor(Palette.Text2);
        _scroll.TranslationY = 0f;
        _indicator.Alpha = 0f;
        _indicator.TranslationY = -UiKit.Dpf(52);
    }

    private void AnimateResetPull()
    {
        AnimatorUtil.CancelAndDispose(ref _pullAnimator);
        var generation = ++_stateGeneration;
        var duration = AnimatorUtil.Ms(180, 100);
        if (duration <= 0 || !IsAttachedToWindow)
        {
            ResetVisualState();
            return;
        }

        var from = _pull;
        var anim = ValueAnimator.OfFloat(from, 0f);
        anim.SetDuration(duration);
        anim.SetInterpolator(AnimatorUtil.Decel1);
        anim.Update += (_, e) =>
        {
            if (generation != _stateGeneration || !IsAttachedToWindow || !ReferenceEquals(_pullAnimator, anim))
                return;
            _pull = (float)(e.Animation?.AnimatedValue ?? 0f);
            ApplyPull();
        };
        anim.AnimationEnd += (_, _) =>
        {
            if (_pullAnimator == anim)
                _pullAnimator = null;
            AnimatorUtil.CancelAndDispose(anim);
        };
        _pullAnimator = anim;
        AnimatorUtil.Start(anim);
        // 状态收束用定时器提交，不依赖动画结束回调。
        PostDelayed(() =>
        {
            if (generation != _stateGeneration)
                return;
            AnimatorUtil.CancelAndDispose(ref _pullAnimator);
            ResetVisualState();
        }, duration);
    }

    private async Task StartRefreshAsync()
    {
        if (_refreshing)
            return;
        _refreshing = true;
        var generation = ++_stateGeneration;
        UiKit.Haptic(this, UiKit.HapticKind.Light);
        _resultPhase = false;
        _resultDot.Visibility = ViewStates.Gone;
        _label.SetTextColor(Palette.Text2);
        _label.Text = "正在刷新登录状态…";
        AnimatorUtil.CancelAndDispose(ref _pullAnimator);

        // 箭头淡出、spinner 淡入（关闭动效时瞬时切换）
        _spinner.Visibility = ViewStates.Visible;
        _spinner.Alpha = 1f;
        if (UiKit.MotionEnabled)
        {
            AnimatorUtil.FadeTo(_arrow, 0f, 140, 100);
            AnimatorUtil.FadeIn(_spinner, 140, 0f, 100);
            var arrow = _arrow;
            PostDelayed(() =>
            {
                if (generation == _stateGeneration && _refreshing)
                    arrow.Visibility = ViewStates.Gone;
            }, AnimatorUtil.Ms(140, 100));
        }
        else
        {
            _arrow.Visibility = ViewStates.Gone;
        }

        // 松手后停在 44dp / 内容 26dp
        var settle = AnimatorUtil.Ms(180, 100);
        var fromPull = _pull;
        if (settle <= 0 || !IsAttachedToWindow)
        {
            ApplyRefreshPull(UiKit.Dpf(44));
        }
        else
        {
            var settleAnim = ValueAnimator.OfFloat(fromPull, UiKit.Dpf(44));
            settleAnim.SetDuration(settle);
            settleAnim.SetInterpolator(AnimatorUtil.Decel1);
            settleAnim.Update += (_, e) =>
            {
                if (generation != _stateGeneration || !IsAttachedToWindow || !ReferenceEquals(_pullAnimator, settleAnim))
                    return;
                ApplyRefreshPull((float)(e.Animation?.AnimatedValue ?? UiKit.Dpf(44)));
            };
            settleAnim.AnimationEnd += (_, _) =>
            {
                if (_pullAnimator == settleAnim)
                    _pullAnimator = null;
                AnimatorUtil.CancelAndDispose(settleAnim);
            };
            _pullAnimator = settleAnim;
            AnimatorUtil.Start(settleAnim);
        }

        RefreshOutcome outcome;
        try
        {
            outcome = await _onRefresh();
        }
        catch
        {
            outcome = new RefreshOutcome(false, false, "刷新失败");
        }

        if (generation != _stateGeneration || !IsAttachedToWindow)
        {
            if (generation == _stateGeneration)
                ResetVisualState();
            return;
        }

        AnimateResult(outcome, generation);
    }

    private void AnimateResult(RefreshOutcome outcome, int generation)
    {
        AnimatorUtil.CancelAndDispose(ref _pullAnimator);
        _resultPhase = true;
        _spinner.Visibility = ViewStates.Gone;
        _arrow.Visibility = ViewStates.Gone;
        _resultDot.Visibility = ViewStates.Visible;
        _resultDot.Background = UiKit.RoundRect(outcome.Success ? Palette.Success : Palette.Danger, 999);
        _label.SetTextColor(outcome.Success ? Palette.Success : Palette.Danger);
        if (outcome.Success)
            _label.Text = outcome.Empty ? "已是最新" : outcome.Message ?? $"已刷新 · {DateTime.Now:HH:mm}";
        else
            _label.Text = "刷新失败";
        ApplyRefreshPull(UiKit.Dpf(44), 1f);
        if (UiKit.MotionEnabled)
            AnimatorUtil.FadeIn(_resultDot, 140, 0f, 100);

        // 成功停留 500ms 后 180ms 收起；失败停留 300ms 后 600ms 收起。
        // 低端机：结果文字停留 600ms 后直接收起；关闭动效：停留 600ms 后直接消失。
        var holdMs = UiKit.MotionEnabled && !UiKit.LowEndDevice
            ? (outcome.Success ? 500 : 300)
            : 600;
        var collapseMs = !UiKit.MotionEnabled
            ? 0
            : UiKit.LowEndDevice
                ? 0
                : (outcome.Success ? 180 : 600);

        PostDelayed(() =>
        {
            if (generation != _stateGeneration)
                return;
            AnimateCollapse(collapseMs, generation);
        }, holdMs);
    }

    private void AnimateCollapse(int duration, int generation)
    {
        AnimatorUtil.CancelAndDispose(ref _pullAnimator);
        if (duration <= 0 || !IsAttachedToWindow)
        {
            ResetVisualState();
            return;
        }

        var anim = ValueAnimator.OfFloat(0f, 1f);
        anim.SetDuration(duration);
        anim.SetInterpolator(AnimatorUtil.Decel1);
        anim.Update += (_, e) =>
        {
            if (generation != _stateGeneration || !IsAttachedToWindow || !ReferenceEquals(_pullAnimator, anim))
                return;
            var p = Math.Clamp((float)(e.Animation?.AnimatedValue ?? 1f), 0f, 1f);
            _indicator.Alpha = 1f - p;
            _indicator.TranslationY = -UiKit.Dpf(52) + UiKit.Dpf(44) * (1f - p);
            _scroll.TranslationY = UiKit.Dpf(26) * (1f - p);
        };
        anim.AnimationEnd += (_, _) =>
        {
            if (_pullAnimator == anim)
                _pullAnimator = null;
            AnimatorUtil.CancelAndDispose(anim);
        };
        _pullAnimator = anim;
        AnimatorUtil.Start(anim);
        // 状态收束用定时器提交，避免动画被打断后卡在收起中。
        PostDelayed(() =>
        {
            if (generation != _stateGeneration)
                return;
            AnimatorUtil.CancelAndDispose(ref _pullAnimator);
            ResetVisualState();
        }, duration);
    }
}

/// <summary>自动换行的流式布局，用于「支持游戏」胶囊条。</summary>
public sealed class FlowLayout : ViewGroup
{
    public FlowLayout(Context context) : base(context)
    {
    }

    protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
    {
        int widthSize = MeasureSpec.GetSize(widthMeasureSpec);
        var widthMode = MeasureSpec.GetMode(widthMeasureSpec);
        int maxWidth = widthMode == MeasureSpecMode.Unspecified ? int.MaxValue : widthSize - PaddingLeft - PaddingRight;
        int lineWidth = 0;
        int lineHeight = 0;
        int totalHeight = 0;
        int maxLineWidth = 0;

        for (var i = 0; i < ChildCount; i++)
        {
            var child = GetChildAt(i);
            if (child == null || child.Visibility == ViewStates.Gone)
                continue;
            child.Measure(MeasureSpec.MakeMeasureSpec(Math.Max(0, maxWidth), MeasureSpecMode.AtMost),
                MeasureSpec.MakeMeasureSpec(0, MeasureSpecMode.Unspecified));
            var lp = child.LayoutParameters as MarginLayoutParams;
            int lw = child.MeasuredWidth + (lp?.LeftMargin ?? 0) + (lp?.RightMargin ?? 0);
            int lh = child.MeasuredHeight + (lp?.TopMargin ?? 0) + (lp?.BottomMargin ?? 0);
            if (lineWidth > 0 && lineWidth + lw > maxWidth)
            {
                maxLineWidth = Math.Max(maxLineWidth, lineWidth);
                totalHeight += lineHeight;
                lineWidth = 0;
                lineHeight = 0;
            }

            lineWidth += lw;
            lineHeight = Math.Max(lineHeight, lh);
        }

        maxLineWidth = Math.Max(maxLineWidth, lineWidth);
        totalHeight += lineHeight;
        int measuredWidth = widthMode switch
        {
            MeasureSpecMode.Unspecified => maxLineWidth,
            MeasureSpecMode.AtMost => Math.Min(widthSize, maxLineWidth),
            _ => widthSize,
        };
        SetMeasuredDimension(measuredWidth, ResolveSize(totalHeight + PaddingTop + PaddingBottom, heightMeasureSpec));
    }

    protected override void OnLayout(bool changed, int l, int t, int r, int b)
    {
        int maxWidth = r - l - PaddingLeft - PaddingRight;
        int x = PaddingLeft;
        int y = PaddingTop;
        int lineHeight = 0;

        for (var i = 0; i < ChildCount; i++)
        {
            var child = GetChildAt(i);
            if (child == null || child.Visibility == ViewStates.Gone)
                continue;
            var lp = child.LayoutParameters as MarginLayoutParams;
            int childWidth = child.MeasuredWidth + (lp?.LeftMargin ?? 0) + (lp?.RightMargin ?? 0);
            int childHeight = child.MeasuredHeight + (lp?.TopMargin ?? 0) + (lp?.BottomMargin ?? 0);
            if (x > PaddingLeft && x - PaddingLeft + childWidth > maxWidth)
            {
                x = PaddingLeft;
                y += lineHeight;
                lineHeight = 0;
            }

            int left = x + (lp?.LeftMargin ?? 0);
            int top = y + (lp?.TopMargin ?? 0);
            child.Layout(left, top, left + child.MeasuredWidth, top + child.MeasuredHeight);
            x += childWidth;
            lineHeight = Math.Max(lineHeight, childHeight);
        }
    }

    protected override ViewGroup.LayoutParams GenerateDefaultLayoutParams()
        => new MarginLayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);

    protected override ViewGroup.LayoutParams GenerateLayoutParams(ViewGroup.LayoutParams? p)
        => new MarginLayoutParams(p);

    protected override bool CheckLayoutParams(ViewGroup.LayoutParams? p) => p is MarginLayoutParams;
}

/// <summary>带最大高度限制的 ScrollView，用于弹窗内容滚动。</summary>
public sealed class MaxHeightScrollView : ScrollView
{
    public int MaxHeight { get; set; }

    public MaxHeightScrollView(Context context) : base(context)
    {
    }

    protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
    {
        if (MaxHeight > 0)
        {
            heightMeasureSpec = MeasureSpec.MakeMeasureSpec(MaxHeight, MeasureSpecMode.AtMost);
        }

        base.OnMeasure(widthMeasureSpec, heightMeasureSpec);
    }
}
