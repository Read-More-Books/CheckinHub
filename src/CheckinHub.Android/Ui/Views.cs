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

/// <summary>L0 极光背景：深墨底 + 低饱和径向光斑 + 星屑，低速漂移。</summary>
public sealed class AuroraBackgroundView : View
{
    private readonly Paint _basePaint = new(PaintFlags.AntiAlias) { Dither = true };
    private readonly Paint _blobPaint = new(PaintFlags.AntiAlias) { Dither = true };
    private readonly Paint _starPaint = new(PaintFlags.AntiAlias);
    private readonly Matrix _shaderMatrix = new();
    private LinearGradient? _baseGradient;
    private RadialGradient? _blobTealGradient;
    private RadialGradient? _blobSkyGradient;
    private RadialGradient? _blobAmberGradient;
    private (float X, float Y, float R)[] _stars = Array.Empty<(float, float, float)>();
    private int _cacheWidth;
    private int _cacheHeight;
    private bool _cacheLight;
    private float _phase;
    private ValueAnimator? _animator;
    private bool _motionEnabled = true;
    private bool _appActive = true;
    private bool _scrollPaused;
    private bool _workPaused;
    private readonly bool _lowRam;
    private bool _attached;
    private long _lastFrameMs;

    public AuroraBackgroundView(Context context) : base(context)
    {
        Focusable = false;
        Clickable = false;
        SetLayerType(LayerType.Hardware, null);
        try
        {
            var am = context.GetSystemService(Context.ActivityService) as global::Android.App.ActivityManager;
            _lowRam = am?.IsLowRamDevice ?? false;
        }
        catch
        {
            _lowRam = false;
        }
    }

    private bool Animated => _motionEnabled && !_lowRam;

    public bool MotionEnabled
    {
        get => _motionEnabled;
        set
        {
            _motionEnabled = value;
            UpdateAnimator();
            Invalidate();
        }
    }

    /// <summary>校验/加载/签到等主线程繁忙期间暂停极光持续重绘，把 CPU 让给列表与动画。</summary>
    public bool WorkPaused
    {
        get => _workPaused;
        set
        {
            if (_workPaused == value)
                return;
            _workPaused = value;
            UpdateAnimator();
            if (!value && Animated)
                Invalidate();
        }
    }

    /// <summary>应用进入后台/不可见时暂停持续重绘。</summary>
    public bool AppActive
    {
        get => _appActive;
        set
        {
            if (_appActive == value)
                return;
            _appActive = value;
            UpdateAnimator();
        }
    }

    /// <summary>滚动或布局期间暂停极光重绘，避免和滚动抢主线程。</summary>
    public bool ScrollPaused
    {
        get => _scrollPaused;
        set
        {
            if (_scrollPaused == value)
                return;
            _scrollPaused = value;
            UpdateAnimator();
            if (!value)
                Invalidate();
        }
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
        UpdateAnimator();
        base.OnDetachedFromWindow();
    }

    protected override void OnWindowVisibilityChanged(ViewStates visibility)
    {
        base.OnWindowVisibilityChanged(visibility);
        AppActive = visibility == ViewStates.Visible;
    }

    private void UpdateAnimator()
    {
        var shouldRun = Animated && _appActive && !_scrollPaused && !_workPaused && _attached;
        if (shouldRun)
            StartAnimator();
        else
            StopAnimator();
    }

    private void StartAnimator()
    {
        if (_animator != null)
            return;
        _animator = ValueAnimator.OfFloat(0f, 1f);
        _animator.SetDuration(18000);
        _animator.RepeatCount = ValueAnimator.Infinite;
        _animator.RepeatMode = ValueAnimatorRepeatMode.Reverse;
        _animator.SetInterpolator(new global::Android.Views.Animations.LinearInterpolator());
        _lastFrameMs = 0;
        _animator.Update += (_, e) =>
        {
            // 极光只是背景装饰，限制到约 30fps，避免高刷屏每帧重绘整屏。
            var now = global::Android.OS.SystemClock.ElapsedRealtime();
            if (now - _lastFrameMs < 32)
                return;
            _lastFrameMs = now;
            _phase = (float)(e.Animation?.AnimatedValue ?? 0f);
            Invalidate();
        };
        _animator.Start();
    }

    private void StopAnimator()
    {
        _animator?.Cancel();
        _animator?.Dispose();
        _animator = null;
    }

    private void EnsureCaches(int w, int h)
    {
        if (_baseGradient != null && _cacheWidth == w && _cacheHeight == h && _cacheLight == Palette.IsLight)
            return;
        _cacheWidth = w;
        _cacheHeight = h;
        _cacheLight = Palette.IsLight;
        _baseGradient = new LinearGradient(0, 0, 0, h,
            new[] { Palette.AuroraBase0.ToArgb(), Palette.AuroraBase1.ToArgb(), Palette.AuroraBase2.ToArgb() },
            new[] { 0f, 0.62f, 1f }, Shader.TileMode.Clamp!);
        _blobTealGradient = CreateBlobGradient(w * 0.72f, Palette.AuroraBlobTeal);
        _blobSkyGradient = CreateBlobGradient(w * 0.62f, Palette.AuroraBlobSky);
        _blobAmberGradient = CreateBlobGradient(w * 0.78f, Palette.AuroraBlobAmber);

        if (Palette.IsLight)
        {
            _stars = Array.Empty<(float, float, float)>();
        }
        else
        {
            var count = Math.Clamp((int)(w * h / (UiKit.Dpf(1) * UiKit.Dpf(1)) / 26000f), 8, 40);
            var random = new Random(20261221);
            var stars = new (float, float, float)[count];
            for (var i = 0; i < count; i++)
                stars[i] = ((float)random.NextDouble() * w, (float)random.NextDouble() * h, UiKit.Dpf(random.Next(1, 2)));
            _stars = stars;
        }
    }

    private static RadialGradient CreateBlobGradient(float radius, Color color)
        => new(0, 0, Math.Max(1f, radius),
            new[] { color.ToArgb(), Palette.Alpha(color, 0f).ToArgb() }, new[] { 0f, 1f }, Shader.TileMode.Clamp!);

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        float w = Width;
        float h = Height;
        if (w <= 0 || h <= 0)
            return;

        EnsureCaches((int)w, (int)h);
        _basePaint.SetShader(_baseGradient);
        canvas.DrawRect(0, 0, w, h, _basePaint);

        float drift = Animated ? _phase : 0.35f;
        float dx = (float)Math.Sin(drift * Math.PI * 2) * UiKit.Dpf(22);
        float dy = (float)Math.Cos(drift * Math.PI * 2) * UiKit.Dpf(14) + _parallax;
        DrawBlob(canvas, _blobTealGradient, w * 0.82f + dx, -h * 0.02f + dy, w * 0.72f);
        DrawBlob(canvas, _blobSkyGradient, w * 0.08f - dx * 0.8f, h * 0.32f - dy, w * 0.62f);
        DrawBlob(canvas, _blobAmberGradient, w * 0.48f + dy, h * 1.02f + dx * 0.5f, w * 0.78f);

        if (_stars.Length > 0)
        {
            var starBase = Palette.AuroraStar;
            for (var i = 0; i < _stars.Length; i++)
            {
                var (sx, sy, r) = _stars[i];
                float pulse = Animated ? (float)(0.35 + 0.35 * Math.Sin(drift * Math.PI * 2 + i)) : 0.4f;
                _starPaint.Color = Color.Argb((int)(60 * pulse), starBase.R, starBase.G, starBase.B);
                canvas.DrawCircle(sx, sy, r, _starPaint);
            }
        }
    }

    private float _parallax;
    private int _scrollGeneration;

    /// <summary>滚动期间暂停极光动画，停止滚动约 160ms 后恢复。</summary>
    public void NotifyScrollActivity()
    {
        _scrollGeneration++;
        var generation = _scrollGeneration;
        ScrollPaused = true;
        PostDelayed(() =>
        {
            if (generation == _scrollGeneration)
                ScrollPaused = false;
        }, 160);
    }

    /// <summary>M13 滚动视差：背景以 0.08 系数缓慢上移，限幅 24dp。</summary>
    public void SetScrollParallax(int scrollY)
    {
        if (!_motionEnabled)
            return;
        var target = Math.Clamp(scrollY * 0.08f, 0f, UiKit.Dpf(24));
        if (Math.Abs(target - _parallax) < 0.5f)
            return;
        _parallax = target;
        if (!_scrollPaused)
            Invalidate();
    }

    private void DrawBlob(Canvas canvas, RadialGradient? gradient, float cx, float cy, float radius)
    {
        if (gradient == null)
            return;
        _shaderMatrix.SetTranslate(cx, cy);
        gradient.SetLocalMatrix(_shaderMatrix);
        _blobPaint.SetShader(gradient);
        canvas.DrawCircle(cx, cy, radius, _blobPaint);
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
    private readonly Paint _paint = new(PaintFlags.AntiAlias);
    private readonly Paint _textPaint = new(PaintFlags.AntiAlias);
    private PulseStats _stats = new(0, 0, 0, 0, 0);
    private bool _running;
    private float _ratio;
    private float _targetRatio;
    private float _displayedCount;
    private ValueAnimator? _ratioAnimator;
    private ValueAnimator? _orbitAnimator;
    private ValueAnimator? _stampAnimator;
    private float _orbit;
    private float _stampT;
    private float _stampAlpha;
    private bool _motionEnabled = true;
    private DaySignState[] _dayStates = new DaySignState[7];

    public PulseDeckView(Context context) : base(context)
    {
        LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(128));
    }

    public bool MotionEnabled
    {
        get => _motionEnabled;
        set
        {
            _motionEnabled = value;
            if (!value)
            {
                _ratio = _targetRatio;
                _displayedCount = _stats.Settled;
                _orbit = 0;
                StopOrbit();
                Invalidate();
            }
            else if (_running)
            {
                StartOrbit();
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
        UpdateDayDescription();
        _targetRatio = stats.Total == 0 ? 0f : Math.Clamp((float)stats.Settled / stats.Total, 0f, 1f);
        _ratioAnimator?.Cancel();
        if (!animate || !_motionEnabled)
        {
            _ratio = _targetRatio;
            _displayedCount = stats.Settled;
            Invalidate();
        }
        else
        {
            _ratioAnimator = ValueAnimator.OfFloat(_ratio, _targetRatio);
            _ratioAnimator.SetDuration(850);
            _ratioAnimator.SetInterpolator(new global::Android.Views.Animations.DecelerateInterpolator(1.8f));
            var startCount = _displayedCount;
            _ratioAnimator.Update += (_, e) =>
            {
                var t = (float)(e.Animation?.AnimatedValue ?? _targetRatio);
                _ratio = t;
                _displayedCount = startCount + (stats.Settled - startCount) * Math.Clamp(_targetRatio <= 0 ? 1f : t / _targetRatio, 0f, 1f);
                Invalidate();
            };
            _ratioAnimator.Start();
        }

        if (running && _motionEnabled)
            StartOrbit();
        else
            StopOrbit();
        Invalidate();
    }

    private void UpdateDayDescription()
    {
        var today = DateTime.Today;
        var parts = new List<string>(7);
        for (var i = 0; i < 7; i++)
        {
            var date = today.AddDays(i - 6);
            var label = i == 6 && _running
                ? "签到中"
                : _dayStates[i] switch
                {
                    DaySignState.Complete => "完成",
                    DaySignState.Incomplete => "未完成",
                    _ => "无记录",
                };
            parts.Add($"{date.Month}/{date.Day} {label}");
        }

        ContentDescription = "近七日签到：" + string.Join("，", parts);
    }

    public void PlayStamp()
    {
        if (!_motionEnabled)
        {
            _stampT = 1f;
            _stampAlpha = 1f;
            Invalidate();
            return;
        }

        _stampAnimator?.Cancel();
        _stampT = 0f;
        _stampAlpha = 0f;
        _stampAnimator = ValueAnimator.OfFloat(0f, 1f);
        _stampAnimator.SetDuration(560);
        _stampAnimator.SetInterpolator(new global::Android.Views.Animations.OvershootInterpolator(1.7f));
        _stampAnimator.Update += (_, e) =>
        {
            _stampT = (float)(e.Animation?.AnimatedValue ?? 1f);
            _stampAlpha = Math.Clamp(_stampT * 1.4f, 0f, 1f);
            Invalidate();
        };
        _stampAnimator.AnimationEnd += (_, _) =>
        {
            if (!_motionEnabled)
                return;
            PostDelayed(() =>
            {
                if (!_motionEnabled)
                    return;
                var fade = ValueAnimator.OfFloat(1f, 0f);
                fade.SetDuration(500);
                fade.Update += (_, e) =>
                {
                    _stampAlpha = (float)(e.Animation?.AnimatedValue ?? 0f);
                    Invalidate();
                };
                fade.AnimationEnd += (_, _) =>
                {
                    _stampT = 0f;
                    _stampAlpha = 0f;
                    fade.Dispose();
                    Invalidate();
                };
                fade.Start();
            }, 1500);
        };
        _stampAnimator.Start();
    }

    protected override void OnAttachedToWindow()
    {
        base.OnAttachedToWindow();
        if (_running && _motionEnabled)
            StartOrbit();
    }

    protected override void OnDetachedFromWindow()
    {
        StopOrbit();
        _ratioAnimator?.Cancel();
        _ratioAnimator?.Dispose();
        _stampAnimator?.Cancel();
        _stampAnimator?.Dispose();
        base.OnDetachedFromWindow();
    }

    private void StartOrbit()
    {
        if (_orbitAnimator != null)
            return;
        _orbitAnimator = ValueAnimator.OfFloat(0f, 360f);
        _orbitAnimator.SetDuration(3200);
        _orbitAnimator.RepeatCount = ValueAnimator.Infinite;
        _orbitAnimator.SetInterpolator(new global::Android.Views.Animations.LinearInterpolator());
        _orbitAnimator.Update += (_, e) =>
        {
            _orbit = (float)(e.Animation?.AnimatedValue ?? 0f);
            Invalidate();
        };
        _orbitAnimator.Start();
    }

    private void StopOrbit()
    {
        _orbitAnimator?.Cancel();
        _orbitAnimator?.Dispose();
        _orbitAnimator = null;
        _orbit = 0f;
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        float w = Width;
        float h = Height;
        if (w <= 0 || h <= 0)
            return;

        var card = new RectF(0, 0, w, h);
        using (var bg = new GradientDrawable())
        {
            bg.SetColor(Palette.Surface);
            bg.SetCornerRadius(UiKit.Dpf(16));
            bg.SetStroke(Math.Max(1, UiKit.Dp(1)), _running ? Palette.AccentTint(77) : Palette.Line);
            bg.SetBounds(0, 0, (int)w, (int)h);
            bg.Draw(canvas);
        }

        if (_running && _motionEnabled)
        {
            canvas.Save();
            using var clip = new Path();
            clip.AddRoundRect(card, UiKit.Dpf(16), UiKit.Dpf(16), Path.Direction.Cw!);
            canvas.ClipPath(clip);
            float sweep = (w + UiKit.Dpf(80)) * ((_orbit % 360f) / 360f) - UiKit.Dpf(80);
            using var shimmer = new LinearGradient(sweep, 0, sweep + UiKit.Dpf(80), 0,
                new[] { Color.Transparent.ToArgb(), Palette.AccentTint(22).ToArgb(), Color.Transparent.ToArgb() },
                new[] { 0f, 0.5f, 1f }, Shader.TileMode.Clamp!);
            using var shimPaint = new Paint(PaintFlags.AntiAlias);
            shimPaint.SetShader(shimmer);
            canvas.DrawRect(0, 0, w, h, shimPaint);
            canvas.Restore();
        }

        float pad = UiKit.Dpf(14);
        float ringLeft = pad;
        float ringTop = UiKit.Dpf(13);
        float cx = ringLeft + UiKit.Dpf(30);
        float cy = ringTop + UiKit.Dpf(30);
        float trackR = UiKit.Dpf(26);

        // 60dp 进度环
        _paint.SetStyle(Paint.Style.Stroke);
        _paint.StrokeCap = Paint.Cap.Round;
        _paint.StrokeWidth = UiKit.Dpf(4);
        _paint.SetShader(null);
        _paint.Color = Palette.InkAlpha(20);
        canvas.DrawCircle(cx, cy, trackR, _paint);

        _paint.StrokeWidth = UiKit.Dpf(1.2f);
        _paint.Color = _running ? Palette.AccentTint(115) : Palette.LineTint(48);
        _paint.SetPathEffect(new DashPathEffect(new[] { UiKit.Dpf(2f), UiKit.Dpf(5f) }, 0));
        canvas.Save();
        canvas.Rotate(_orbit, cx, cy);
        canvas.DrawCircle(cx, cy, trackR + UiKit.Dpf(5), _paint);
        canvas.Restore();
        _paint.SetPathEffect(null);

        if (_ratio > 0.001f)
        {
            var arcRect = new RectF(cx - trackR, cy - trackR, cx + trackR, cy + trackR);
            _paint.StrokeWidth = UiKit.Dpf(4);
            _paint.Color = Palette.Accent;
            _paint.SetShader(null);
            canvas.DrawArc(arcRect, -90, 360 * _ratio, false, _paint);
        }

        var count = (int)Math.Round(_displayedCount);
        DrawCenteredText(canvas, count.ToString(), cx, cy + UiKit.Dpf(1), 16f, Palette.Text, true, true);
        DrawCenteredText(canvas, "/" + _stats.Total, cx, cy + UiKit.Dpf(12), 8.5f, Palette.Text3, false, true);

        // 右侧七格日签
        float cellW = UiKit.Dpf(10);
        float cellH = UiKit.Dpf(18);
        float gap = UiKit.Dpf(2);
        float stampsWidth = 7 * cellW + 6 * gap;
        float stampsLeft = w - pad - stampsWidth;
        float stampsTop = ringTop + UiKit.Dpf(2);
        for (var i = 0; i < 7; i++)
        {
            float x = stampsLeft + i * (cellW + gap);
            var rect = new RectF(x, stampsTop, x + cellW, stampsTop + cellH);
            var isToday = i == 6;
            var state = _dayStates[i];
            Color fill;
            Color stroke;
            var showCheck = false;
            var showDash = false;
            var showDot = false;

            if (isToday && _running)
            {
                // 今日正在签到：不提前显示完成，用强调描边 + 圆点表示进行中。
                fill = Palette.Surface;
                stroke = Palette.Accent;
                showDot = true;
            }
            else if (state == DaySignState.Complete)
            {
                if (isToday)
                {
                    fill = Palette.Accent;
                    stroke = Palette.Accent;
                }
                else
                {
                    fill = Palette.AccentSoft;
                    stroke = Palette.Accent;
                }

                showCheck = true;
            }
            else if (state == DaySignState.Incomplete)
            {
                fill = Palette.WarningSoft;
                stroke = Palette.Warning;
                showDash = true;
            }
            else if (isToday)
            {
                // 今天尚无记录：空态 + 强调描边与圆点，只标记“今天”，不伪造完成。
                fill = Palette.Surface;
                stroke = Palette.Accent;
                showDot = true;
            }
            else
            {
                fill = Palette.Surface2;
                stroke = Palette.LineStrong;
            }

            _fillRound(canvas, rect, UiKit.Dpf(4.5f), fill, stroke, Math.Max(1f, UiKit.Dpf(1)));
            if (showCheck)
            {
                using var check = new Paint(PaintFlags.AntiAlias);
                check.Color = (isToday && state == DaySignState.Complete) ? Palette.AccentInk : Palette.Accent;
                check.SetStyle(Paint.Style.Stroke);
                check.StrokeWidth = UiKit.Dpf(1.6f);
                check.StrokeCap = Paint.Cap.Round;
                check.StrokeJoin = Paint.Join.Round;
                using var path = new Path();
                float mx = rect.Left + cellW * 0.24f;
                float my = rect.Top + cellH * 0.54f;
                path.MoveTo(mx, my);
                path.LineTo(rect.Left + cellW * 0.43f, my + cellH * 0.16f);
                path.LineTo(rect.Left + cellW * 0.77f, rect.Top + cellH * 0.33f);
                canvas.DrawPath(path, check);
            }
            else if (showDash)
            {
                using var dash = new Paint(PaintFlags.AntiAlias);
                dash.Color = Palette.Warning;
                dash.SetStyle(Paint.Style.Stroke);
                dash.StrokeWidth = UiKit.Dpf(1.6f);
                dash.StrokeCap = Paint.Cap.Round;
                canvas.DrawLine(rect.Left + cellW * 0.28f, rect.CenterY(), rect.Right - cellW * 0.28f, rect.CenterY(), dash);
            }
            else if (showDot)
            {
                using var dot = new Paint(PaintFlags.AntiAlias);
                dot.Color = Palette.Accent;
                dot.Alpha = _running && _motionEnabled
                    ? (int)(150 + 105 * (0.5f + 0.5f * (float)Math.Sin(_orbit / 30f)))
                    : 255;
                canvas.DrawCircle(rect.CenterX(), rect.CenterY(), UiKit.Dpf(1.5f), dot);
            }
        }

        // 标题 / 日期 / 副标题
        float textX = ringLeft + UiKit.Dpf(60) + UiKit.Dpf(11);
        float maxTextRight = stampsLeft - UiKit.Dpf(8);
        string title = _stats.Total == 0 ? "准备第一张日签" : (_running ? "签到进行中" : "今日日签");
        _textPaint.SetTypeface(UiKit.Sans(true));
        _textPaint.TextSize = UiKit.Dpf(15f);
        _textPaint.Color = Palette.Text;
        _textPaint.TextAlign = Paint.Align.Left;
        _textPaint.LetterSpacing = 0f;
        canvas.DrawText(title, textX, ringTop + UiKit.Dpf(17), _textPaint);

        var now = DateTimeOffset.Now;
        var dateText = $"{now.Month}月{now.Day}日 {WeekName(now.DayOfWeek)}";
        var titleW = _textPaint.MeasureText(title);
        _textPaint.SetTypeface(UiKit.Mono(false));
        _textPaint.TextSize = UiKit.Dpf(9f);
        _textPaint.Color = Palette.Text3;
        var dateX = textX + titleW + UiKit.Dpf(7);
        if (dateX + _textPaint.MeasureText(dateText) <= maxTextRight)
            canvas.DrawText(dateText, dateX, ringTop + UiKit.Dpf(16), _textPaint);

        var desc = BuildDescription();
        _textPaint.SetTypeface(UiKit.Sans(false));
        _textPaint.TextSize = UiKit.Dpf(11f);
        _textPaint.Color = Palette.Text2;
        canvas.Save();
        canvas.ClipRect(textX, ringTop + UiKit.Dpf(22), maxTextRight, ringTop + UiKit.Dpf(44));
        canvas.DrawText(desc, textX, ringTop + UiKit.Dpf(39), _textPaint);
        canvas.Restore();

        // 底部四态统计条
        float lineY = h - UiKit.Dpf(38);
        _paint.SetStyle(Paint.Style.Stroke);
        _paint.StrokeWidth = Math.Max(1f, UiKit.Dpf(1));
        _paint.Color = Palette.Line;
        _paint.SetPathEffect(null);
        _paint.SetShader(null);
        canvas.DrawLine(pad, lineY, w - pad, lineY, _paint);

        float innerW = w - pad * 2;
        float statW = innerW / 4f;
        float statCy = lineY + (h - lineY) / 2f;
        for (var i = 1; i < 4; i++)
        {
            float sx = pad + statW * i;
            _paint.Color = Palette.Line;
            canvas.DrawLine(sx, lineY + UiKit.Dpf(9), sx, h - UiKit.Dpf(9), _paint);
        }

        DrawStatItem(canvas, pad + statW * 0.5f, statCy, Palette.Success, "成功", _stats.Success);
        DrawStatItem(canvas, pad + statW * 1.5f, statCy, Palette.Info, "已签到", _stats.Already);
        DrawStatItem(canvas, pad + statW * 2.5f, statCy, Palette.Danger, "失败", _stats.Failed);
        DrawStatItem(canvas, pad + statW * 3.5f, statCy, Palette.Text4, "未签到", _stats.None);

        if (_stampT > 0f || _stampAlpha > 0f)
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
            return "添加账号，开始每日签到。";
        if (_running)
            return "正在签到，请稍候…";
        if (_stats.Failed > 0)
            return $"{_stats.Settled}/{total} 已落定 · {_stats.Failed} 个需处理";
        if (_stats.Settled >= total)
            return $"{total}/{total} 已落定 · 全部完成";
        if (_stats.Settled == 0)
            return $"还有 {total} 个账号待签到";
        return $"{_stats.Settled}/{total} 已落定 · 还有 {total - _stats.Settled} 个待处理";
    }

    private void DrawStatItem(Canvas canvas, float centerX, float cy, Color dotColor, string label, int value)
    {
        var valueText = value.ToString();
        _textPaint.SetTypeface(UiKit.Sans(false));
        _textPaint.TextSize = UiKit.Dpf(10f);
        var labelW = _textPaint.MeasureText(label);
        _textPaint.SetTypeface(UiKit.Mono(true));
        _textPaint.TextSize = UiKit.Dpf(11.5f);
        var valueW = _textPaint.MeasureText(valueText);
        float dotD = UiKit.Dpf(6);
        float gap = UiKit.Dpf(4);
        float totalW = dotD + gap + labelW + gap + valueW;
        float x = centerX - totalW / 2f;

        using (var dot = new Paint(PaintFlags.AntiAlias))
        {
            dot.Color = dotColor;
            canvas.DrawCircle(x + dotD / 2f, cy, dotD / 2f, dot);
        }

        float baseline = cy + UiKit.Dpf(3.5f);
        _textPaint.SetTypeface(UiKit.Sans(false));
        _textPaint.TextSize = UiKit.Dpf(10f);
        _textPaint.Color = Palette.Text3;
        _textPaint.TextAlign = Paint.Align.Left;
        canvas.DrawText(label, x + dotD + gap, baseline, _textPaint);

        _textPaint.SetTypeface(UiKit.Mono(true));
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
        float scale = 0.4f + 0.6f * _stampT;
        if (_stampT > 1f)
            scale = _stampT;
        float radius = UiKit.Dpf(30) * Math.Clamp(scale, 0.1f, 1.25f);
        canvas.Save();
        canvas.Rotate((1f - Math.Clamp(_stampT, 0f, 1f)) * -15f, cx, cy);
        using var paint = new Paint(PaintFlags.AntiAlias);
        paint.Alpha = (int)(255 * Math.Clamp(_stampAlpha, 0f, 1f));
        paint.SetShader(new RadialGradient(cx, cy, radius,
            new[] { Palette.AccentGradientStart.ToArgb(), Palette.AccentGradientMid.ToArgb(), Palette.AccentGradientEnd.ToArgb() },
            new[] { 0f, 0.55f, 1f }, Shader.TileMode.Clamp!));
        canvas.DrawCircle(cx, cy, radius, paint);
        paint.SetShader(null);
        paint.SetStyle(Paint.Style.Stroke);
        paint.StrokeWidth = UiKit.Dpf(2);
        paint.Color = Palette.Alpha(Color.White, 0.67f * Math.Clamp(_stampAlpha, 0f, 1f));
        canvas.DrawCircle(cx, cy, radius, paint);

        paint.SetStyle(Paint.Style.Stroke);
        paint.StrokeWidth = UiKit.Dpf(2.2f);
        paint.StrokeCap = Paint.Cap.Round;
        paint.StrokeJoin = Paint.Join.Round;
        paint.Color = Palette.Alpha(Palette.AccentInk, Math.Clamp(_stampAlpha, 0f, 1f));
        using var check = new Path();
        check.MoveTo(cx - radius * 0.34f, cy - radius * 0.04f);
        check.LineTo(cx - radius * 0.08f, cy + radius * 0.22f);
        check.LineTo(cx + radius * 0.38f, cy - radius * 0.26f);
        canvas.DrawPath(check, paint);

        _textPaint.SetTypeface(UiKit.Sans(true));
        _textPaint.TextSize = UiKit.Dpf(8.5f);
        _textPaint.Color = Palette.Alpha(Palette.AccentInk, Math.Clamp(_stampAlpha, 0f, 1f));
        _textPaint.TextAlign = Paint.Align.Center;
        canvas.DrawText("已落定", cx, cy + radius * 0.66f, _textPaint);
        _textPaint.TextAlign = Paint.Align.Left;
        canvas.Restore();
    }

    private void DrawCenteredText(Canvas canvas, string text, float cx, float baseline, float sizeSp, Color color, bool bold, bool mono)
    {
        _textPaint.SetTypeface(mono ? UiKit.Mono(bold) : UiKit.Sans(bold));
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
        _doneAnimator?.Cancel();
        if (!_motionEnabled)
        {
            _doneT = 1f;
            Invalidate();
            return;
        }

        _doneT = 0f;
        _doneAnimator = ValueAnimator.OfFloat(0f, 1f);
        _doneAnimator.SetDuration(450);
        _doneAnimator.SetInterpolator(new global::Android.Views.Animations.OvershootInterpolator(1.6f));
        _doneAnimator.Update += (_, e) =>
        {
            _doneT = (float)(e.Animation?.AnimatedValue ?? 1f);
            Invalidate();
        };
        _doneAnimator.Start();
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
        _doneAnimator?.Cancel();
        _doneAnimator?.Dispose();
        base.OnDetachedFromWindow();
    }

    private void StartLaser()
    {
        if (_laserAnimator != null)
            return;
        _laserAnimator = ValueAnimator.OfFloat(0f, 1f);
        _laserAnimator.SetDuration(2600);
        _laserAnimator.RepeatCount = ValueAnimator.Infinite;
        _laserAnimator.SetInterpolator(new global::Android.Views.Animations.AccelerateDecelerateInterpolator());
        _laserAnimator.Update += (_, e) =>
        {
            _laserT = (float)(e.Animation?.AnimatedValue ?? 0f);
            Invalidate();
        };
        _laserAnimator.Start();
    }

    private void StopLaser()
    {
        _laserAnimator?.Cancel();
        _laserAnimator?.Dispose();
        _laserAnimator = null;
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

/// <summary>进行中状态呼吸条（M09）：1400ms 周期透明度呼吸。</summary>
public sealed class PulseBarView : View
{
    private ValueAnimator? _animator;

    public PulseBarView(Context context) : base(context)
    {
        SetBackgroundColor(Palette.Accent);
    }

    protected override void OnAttachedToWindow()
    {
        base.OnAttachedToWindow();
        if (!UiKit.MotionEnabled)
        {
            Alpha = 1f;
            return;
        }

        _animator = ValueAnimator.OfFloat(0.4f, 1f);
        _animator.SetDuration(700);
        _animator.RepeatCount = ValueAnimator.Infinite;
        _animator.RepeatMode = ValueAnimatorRepeatMode.Reverse;
        _animator.SetInterpolator(new global::Android.Views.Animations.LinearInterpolator());
        _animator.Update += (_, e) => Alpha = (float)(e.Animation?.AnimatedValue ?? 1f);
        _animator.Start();
    }

    protected override void OnDetachedFromWindow()
    {
        _animator?.Cancel();
        _animator?.Dispose();
        _animator = null;
        base.OnDetachedFromWindow();
    }
}

/// <summary>下拉刷新容器（M12）：下拉阻尼 0.35、阈值 72dp、内容与指示器联动视差。</summary>
public sealed class PullRefreshLayout : FrameLayout
{
    private readonly PageScrollView _scroll;
    private readonly Func<Task> _onRefresh;
    private readonly LinearLayout _indicator;
    private readonly ImageView _arrow;
    private readonly SpinnerView _spinner;
    private readonly TextView _label;
    private float _downRawY;
    private float _pull;
    private bool _dragging;
    private bool _refreshing;

    private float IndicatorHeight => UiKit.Dpf(34);

    public PullRefreshLayout(Context context, PageScrollView scroll, Func<Task> onRefresh) : base(context)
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
        if (ev == null || _refreshing || !UiKit.MotionEnabled)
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
                    ResetPullAsync();
                return true;
        }

        return true;
    }

    private void ApplyPull()
    {
        _indicator.Alpha = Math.Clamp(_pull / UiKit.Dpf(28), 0f, 1f);
        _indicator.TranslationY = -UiKit.Dpf(52) + _pull;
        _scroll.TranslationY = _pull * 0.5f;
        _arrow.Rotation = _pull * 2.4f;
        var threshold = UiKit.Dpf(72);
        _label.Text = _pull >= threshold ? "松开刷新登录状态" : "下拉刷新登录状态";
    }

    private void ResetPullAsync()
    {
        var from = _pull;
        var anim = ValueAnimator.OfFloat(from, 0f);
        anim.SetDuration(180);
        anim.SetInterpolator(new global::Android.Views.Animations.DecelerateInterpolator(1.8f));
        anim.Update += (_, e) =>
        {
            _pull = (float)(e.Animation?.AnimatedValue ?? 0f);
            ApplyPull();
        };
        anim.AnimationEnd += (_, _) =>
        {
            _indicator.Alpha = 0f;
            _indicator.TranslationY = -UiKit.Dpf(52);
            _scroll.TranslationY = 0f;
            anim.Dispose();
        };
        anim.Start();
    }

    private async Task StartRefreshAsync()
    {
        if (_refreshing)
            return;
        _refreshing = true;
        _arrow.Visibility = ViewStates.Gone;
        _spinner.Visibility = ViewStates.Visible;
        _label.Text = "正在刷新登录状态…";
        var anim = ValueAnimator.OfFloat(_pull, UiKit.Dpf(34));
        anim.SetDuration(180);
        anim.SetInterpolator(new global::Android.Views.Animations.DecelerateInterpolator(1.8f));
        anim.Update += (_, e) =>
        {
            _pull = (float)(e.Animation?.AnimatedValue ?? UiKit.Dpf(34));
            _indicator.Alpha = 1f;
            _indicator.TranslationY = -UiKit.Dpf(52) + Math.Min(_pull, UiKit.Dpf(44));
            _scroll.TranslationY = Math.Min(_pull, UiKit.Dpf(26));
        };
        anim.Start();
        try
        {
            await _onRefresh();
        }
        catch
        {
            // 错误由页面状态条呈现
        }
        finally
        {
            _refreshing = false;
            var back = ValueAnimator.OfFloat(_pull, 0f);
            back.SetDuration(180);
            back.SetInterpolator(new global::Android.Views.Animations.DecelerateInterpolator(1.8f));
            back.Update += (_, e) =>
            {
                _pull = (float)(e.Animation?.AnimatedValue ?? 0f);
                _indicator.Alpha = Math.Clamp(_pull / UiKit.Dpf(28), 0f, 1f);
                _indicator.TranslationY = -UiKit.Dpf(52) + Math.Min(_pull, UiKit.Dpf(44));
                _scroll.TranslationY = Math.Min(_pull, UiKit.Dpf(26));
            };
            back.AnimationEnd += (_, _) =>
            {
                _arrow.Visibility = ViewStates.Visible;
                _spinner.Visibility = ViewStates.Gone;
                _scroll.TranslationY = 0f;
                _indicator.Alpha = 0f;
                _indicator.TranslationY = -UiKit.Dpf(52);
                back.Dispose();
            };
            back.Start();
        }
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
