using Android.Animation;
using Android.Content;
using Android.Graphics;
using Android.Views;

namespace CheckinHub.Android.Ui;

/// <summary>启动首屏：LM01 日印落定 + LM03 静态同构骨架（容器轻微呼吸）。</summary>
public sealed class LaunchView : View
{
    private readonly Paint _fill = new(PaintFlags.AntiAlias);
    private readonly Paint _stroke = new(PaintFlags.AntiAlias);
    private readonly Paint _text = new(PaintFlags.AntiAlias);
    private readonly Paint _bitmapPaint = new(PaintFlags.AntiAlias | PaintFlags.FilterBitmap);
    private readonly Typeface _sansBold = UiKit.Sans(true);
    private readonly Typeface _sans = UiKit.Sans(false);
    private readonly Typeface _mono = UiKit.Mono(false);
    private readonly RectF _rect = new();
    private readonly RectF _auroraDst = new();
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
    private Bitmap? _auroraBitmap;
    private ValueAnimator? _brandAnim;
    private ValueAnimator? _skeletonAnim;
    private ValueAnimator? _fadeAnim;
    private float _t;
    private float _wordmarkAlpha = 1f;
    private float _skeletonBreath = 1f;
    private bool _skeleton;
    private bool _motionEnabled = true;
    private string _caption = "正在整理今日日签";

    private bool FullMotion => _motionEnabled && UiKit.MotionEnabled && !UiKit.LowEndDevice;
    private bool SettingOff => !_motionEnabled || !UiKit.MotionEnabled;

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

    /// <summary>三档品牌帧时长：完整 520ms；低端机 300ms；关闭动效 160ms 静态帧。</summary>
    public int BrandDurationMs => SettingOff ? 160 : UiKit.LowEndDevice ? 300 : 520;

    public void SetMotion(bool enabled)
    {
        _motionEnabled = enabled;
        if (SettingOff || UiKit.LowEndDevice)
        {
            StopAnimators();
            _t = 1f;
            _wordmarkAlpha = 1f;
            _skeletonBreath = 1f;
        }
        else if (!_skeleton && _brandAnim == null)
        {
            _t = 1f;
            _wordmarkAlpha = 1f;
        }

        Invalidate();
    }

    public void SetCaption(string text)
    {
        _caption = text;
        Invalidate();
    }

    /// <summary>LM01 冷启动品牌帧：极光亮起 → 日印落定 → 字标/日期 → 七格日签依次落定。</summary>
    public void ShowBrand()
    {
        _skeleton = false;
        Alpha = 1f;
        Visibility = ViewStates.Visible;
        StopAnimators();
        if (!FullMotion)
        {
            _t = 1f;
            _wordmarkAlpha = 1f;
            if (UiKit.MotionEnabled && _motionEnabled && UiKit.LowEndDevice)
            {
                // 低端机：静态品牌帧 + 仅字标 110ms alpha。
                _wordmarkAlpha = 0f;
                var word = ValueAnimator.OfFloat(0f, 1f);
                word.SetDuration(110);
                word.SetInterpolator(AnimatorUtil.Decel1);
                word.Update += (_, e) =>
                {
                    if (!ReferenceEquals(_brandAnim, word) || !IsAttachedToWindow)
                        return;
                    _wordmarkAlpha = (float)(e.Animation?.AnimatedValue ?? 1f);
                    Invalidate();
                };
                word.AnimationEnd += (_, _) =>
                {
                    if (_brandAnim == word)
                        _brandAnim = null;
                    AnimatorUtil.CancelAndDispose(word);
                };
                _brandAnim = word;
                AnimatorUtil.Start(word);
            }

            Invalidate();
            return;
        }

        _t = 0f;
        _wordmarkAlpha = 0f;
        var brand = ValueAnimator.OfFloat(0f, 1f);
        brand.SetDuration(520);
        brand.SetInterpolator(new global::Android.Views.Animations.LinearInterpolator());
        brand.Update += (_, e) =>
        {
            if (!ReferenceEquals(_brandAnim, brand) || !IsAttachedToWindow)
                return;
            _t = (float)(e.Animation?.AnimatedValue ?? 1f);
            Invalidate();
        };
        brand.AnimationEnd += (_, _) =>
        {
            if (_brandAnim == brand)
                _brandAnim = null;
            AnimatorUtil.CancelAndDispose(brand);
            if (Handle != IntPtr.Zero && _t < 1f)
            {
                _t = 1f;
                _wordmarkAlpha = 1f;
                Invalidate();
            }
        };
        _brandAnim = brand;
        AnimatorUtil.Start(brand);
    }

    /// <summary>LM03 本地读取超过品牌帧仍未就绪：静态同构骨架，仅整块容器做 1.1s alpha 呼吸（完整模式）。</summary>
    public void ShowSkeleton()
    {
        _skeleton = true;
        _t = 1f;
        StopAnimators();
        if (FullMotion)
        {
            _skeletonBreath = 0.62f;
            var breath = ValueAnimator.OfFloat(0f, 1f);
            breath.SetDuration(1100);
            breath.RepeatCount = ValueAnimator.Infinite;
            breath.RepeatMode = ValueAnimatorRepeatMode.Reverse;
            breath.SetInterpolator(new global::Android.Views.Animations.LinearInterpolator());
            breath.Update += (_, e) =>
            {
                if (!ReferenceEquals(_skeletonAnim, breath) || !IsAttachedToWindow)
                    return;
                var p = (float)(e.Animation?.AnimatedValue ?? 0f);
                _skeletonBreath = 0.62f + 0.38f * p;
                Invalidate();
            };
            _skeletonAnim = breath;
            AnimatorUtil.Start(breath);
        }
        else
        {
            _skeletonBreath = 1f;
        }

        Invalidate();
    }

    /// <summary>LM02 启动页淡出：只动 alpha，由 BootAsync 用固定时长等待后移除。</summary>
    public void BeginFadeOut(int durationMs)
    {
        AnimatorUtil.CancelAndDispose(ref _fadeAnim);
        if (durationMs <= 0)
        {
            Alpha = 0f;
            return;
        }

        var from = Alpha;
        var fade = ValueAnimator.OfFloat(from, 0f);
        fade.SetDuration(durationMs);
        fade.SetInterpolator(AnimatorUtil.Decel1);
        fade.Update += (_, e) =>
        {
            if (ReferenceEquals(_fadeAnim, fade) && Handle != IntPtr.Zero)
                Alpha = (float)(e.Animation?.AnimatedValue ?? 0f);
        };
        fade.AnimationEnd += (_, _) =>
        {
            if (_fadeAnim == fade)
                _fadeAnim = null;
            AnimatorUtil.CancelAndDispose(fade);
        };
        _fadeAnim = fade;
        AnimatorUtil.Start(fade);
    }

    public void StopAnimators()
    {
        AnimatorUtil.CancelAndDispose(ref _brandAnim);
        AnimatorUtil.CancelAndDispose(ref _skeletonAnim);
        AnimatorUtil.CancelAndDispose(ref _fadeAnim);
    }

    protected override void OnAttachedToWindow()
    {
        base.OnAttachedToWindow();
        if (_auroraBitmap == null && Width > 0 && Height > 0)
            EnsureAuroraBitmap(Width, Height);
    }

    protected override void OnDetachedFromWindow()
    {
        StopAnimators();
        base.OnDetachedFromWindow();
    }

    protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
    {
        base.OnSizeChanged(w, h, oldw, oldh);
        if (w > 0 && h > 0)
            EnsureAuroraBitmap(w, h);
    }

    /// <summary>预渲染极光背景位图：每次尺寸变化只绘制一次，逐帧只画 bitmap（不再每帧 new Paint/Blur/Shader）。</summary>
    private void EnsureAuroraBitmap(int w, int h)
    {
        if (w <= 0 || h <= 0)
            return;
        var scale = Math.Min(1f, 360f / Math.Max(w, h));
        var bw = Math.Max(1, (int)(w * scale));
        var bh = Math.Max(1, (int)(h * scale));
        if (_auroraBitmap != null && _auroraBitmap.Width == bw && _auroraBitmap.Height == bh)
            return;
        try
        {
            var old = _auroraBitmap;
            _auroraBitmap = Bitmap.CreateBitmap(bw, bh, Bitmap.Config.Argb8888!);
            old?.Recycle();
            using var canvas = new Canvas(_auroraBitmap);
            using var paint = new Paint(PaintFlags.AntiAlias);
            float cx = bw / 2f;
            float cy = bh * 0.46f;

            DrawBlob(canvas, paint, cx - bw * 0.26f, cy - bh * 0.12f, bw * 0.62f,
                Palette.Alpha(Palette.AuroraBlobTeal, 0.16f));
            DrawBlob(canvas, paint, cx + bw * 0.32f, cy + bh * 0.03f, bw * 0.56f,
                Palette.Alpha(Palette.AuroraBlobSky, 0.11f));
            DrawBlob(canvas, paint, cx - bw * 0.06f, cy + bh * 0.24f, bw * 0.6f,
                Palette.Alpha(Palette.AuroraBlobAmber, 0.08f));

            // 预渲染静态光带（启动帧里只做 alpha 0→1 + scaleX .92→1）
            canvas.Save();
            canvas.Rotate(-14f, cx, cy);
            var half = bw * 0.54f;
            var band = new RectF(cx - half, cy - bh * 0.085f, cx + half, cy + bh * 0.085f);
            using (var bandPaint = new Paint(PaintFlags.AntiAlias))
            {
                bandPaint.SetShader(new LinearGradient(band.Left, 0, band.Right, 0,
                    new[]
                    {
                        Color.Transparent.ToArgb(),
                        Palette.Alpha(Palette.AuroraBlobTeal, 0.20f).ToArgb(),
                        Palette.Alpha(Palette.AuroraBlobSky, 0.14f).ToArgb(),
                        Color.Transparent.ToArgb(),
                    },
                    new[] { 0f, 0.35f, 0.68f, 1f }, Shader.TileMode.Clamp!));
                bandPaint.SetMaskFilter(new BlurMaskFilter(Math.Max(1f, bw * 0.03f), BlurMaskFilter.Blur.Normal));
                canvas.DrawRoundRect(band, bh * 0.085f, bh * 0.085f, bandPaint);
            }

            canvas.Restore();
            _auroraDst.Set(0, 0, w, h);
        }
        catch
        {
            _auroraBitmap = null;
        }
    }

    private static void DrawBlob(Canvas canvas, Paint paint, float cx, float cy, float radius, Color color)
    {
        paint.SetShader(new RadialGradient(cx, cy, Math.Max(1f, radius),
            new[] { color.ToArgb(), Palette.Alpha(color, 0f).ToArgb() },
            new[] { 0f, 1f }, Shader.TileMode.Clamp!));
        canvas.DrawCircle(cx, cy, radius, paint);
        paint.SetShader(null);
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        if (Width <= 0 || Height <= 0)
            return;
        canvas.DrawColor(_colBg);
        if (_auroraBitmap == null)
            EnsureAuroraBitmap(Width, Height);
        if (_skeleton)
            DrawSkeleton(canvas);
        else
            DrawBrand(canvas);
    }

    // ---------------- LM01 品牌帧 ----------------

    private void DrawBrand(Canvas canvas)
    {
        float w = Width;
        float h = Height;
        float cx = w / 2f;
        float cy = h * 0.46f;
        float elapsedMs = _t * 520f;

        // 0–180ms 极光亮起：静态位图 alpha 0→1 + scaleX .92→1
        float auroraT = FullMotion ? EaseOut(Local(elapsedMs, 0f, 180f)) : 1f;
        if (_auroraBitmap != null && _auroraBitmap.Width > 0)
        {
            if (_auroraDst.Width() <= 0)
                _auroraDst.Set(0, 0, w, h);
            _bitmapPaint.Alpha = (int)(255 * Math.Clamp(auroraT, 0f, 1f));
            var sx = 0.92f + 0.08f * auroraT;
            canvas.Save();
            canvas.Scale(sx, 1f, cx, cy);
            canvas.DrawBitmap(_auroraBitmap, null, _auroraDst, _bitmapPaint);
            canvas.Restore();
            _bitmapPaint.Alpha = 255;
        }

        // 80–280ms 日印落定：外框 alpha + scale .92→1；中横 180ms 描出；下格随后微亮
        float dayT = FullMotion ? EaseOut(Local(elapsedMs, 80f, 280f)) : 1f;
        float frameAlpha = FullMotion ? Local(elapsedMs, 80f, 280f) : 1f;
        float dayScale = 0.92f + 0.08f * dayT;
        float barProgress = FullMotion ? EaseOut(Local(elapsedMs, 80f, 260f)) : 1f;
        float settleProgress = FullMotion ? EaseOut(Local(elapsedMs, 120f, 300f)) : 1f;
        float dayAlpha = FullMotion ? Math.Clamp(Local(elapsedMs, 80f, 240f), 0f, 1f) : 1f;
        float dayCenterY = h * 0.40f;
        float dayVisible = UiKit.Dpf(94);
        DaymarkArt.Draw(canvas, cx, dayCenterY, dayVisible,
            alpha: dayAlpha,
            scale: dayScale,
            frameProgress: frameAlpha,
            barProgress: barProgress,
            settleProgress: settleProgress,
            bloomAlpha: FullMotion ? Local(elapsedMs, 80f, 280f) : 1f);

        // 140–320ms 字标 / 日期淡入上移 6dp
        float wordT;
        if (FullMotion)
            wordT = EaseOut(Local(elapsedMs, 140f, 320f));
        else if (UiKit.MotionEnabled && _motionEnabled && UiKit.LowEndDevice)
            wordT = _wordmarkAlpha;
        else
            wordT = 1f;

        float wordOffset = FullMotion ? (1f - wordT) * UiKit.Dpf(6) : 0f;
        float wordBaseline = dayCenterY + dayVisible * 0.30f + UiKit.Dpf(28) + wordOffset;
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

        // 260–520ms 七格日签依次落定（每格 scale .92→1 + 上移 4dp）
        float cellW = UiKit.Dpf(18);
        float cellH = UiKit.Dpf(24);
        float gap = UiKit.Dpf(6);
        float totalW = 7 * cellW + 6 * gap;
        float startX = cx - totalW / 2f;
        float top = captionBaseline + UiKit.Dpf(18);
        var todayIndex = ((int)DateTime.Today.DayOfWeek + 6) % 7;
        for (var i = 0; i < 7; i++)
        {
            float localT = FullMotion ? Local(elapsedMs, 240f + i * 24f, 100f) : 1f;
            if (localT <= 0f)
                continue;
            float eased = EaseOut(localT);
            float scale = 0.92f + 0.08f * eased;
            float x = startX + i * (cellW + gap) + cellW * (1f - scale) / 2f;
            float y = top + (1f - localT) * UiKit.Dpf(4) + cellH * (1f - scale) / 2f;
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

    private static float EaseOut(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return 1f - (1f - t) * (1f - t) * (1f - t);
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
