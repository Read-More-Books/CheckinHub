using Android.Content;
using Android.Graphics;
using Android.Views;
using CheckinHub.Core.Models;

namespace CheckinHub.Android.Ui;

/// <summary>
/// 月度抽卡柱形图。只负责把 GachaSummary.Months 的 Total / TopCount 画成竖向圆角柱；
/// 零值保留基线和标签，不画假柱；数据为空或宽度不足时安全返回。
/// </summary>
public sealed class GachaMonthChartView : View
{
    public const int HeightDp = 182;
    private IReadOnlyList<GachaMonthStats> _months = Array.Empty<GachaMonthStats>();
    private readonly Paint _fill = new(PaintFlags.AntiAlias);
    private readonly Paint _line = new(PaintFlags.AntiAlias);
    private readonly Paint _text = new(PaintFlags.AntiAlias);
    private readonly Typeface _bold = UiKit.Sans(true);
    private readonly Typeface _regular = UiKit.Sans(false);

    public GachaMonthChartView(Context context) : base(context)
    {
        LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(HeightDp));
        ImportantForAccessibility = ImportantForAccessibility.Yes;
    }

    public int MonthCount => _months.Count;

    public void SetData(IEnumerable<GachaMonthStats> months)
    {
        _months = months.Select(m => new GachaMonthStats { YearMonth = m.YearMonth, Total = Math.Max(0, m.Total), TopCount = Math.Max(0, m.TopCount) }).ToList();
        ContentDescription = _months.Count == 0
            ? "月度抽卡：暂无记录"
            : "月度抽卡柱形图：" + string.Join("；", _months.Select(m => $"{m.YearMonth}，共 {m.Total} 抽，出金 {m.TopCount} 次"));
        Invalidate();
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        float w = Width, h = Height;
        var count = _months.Count;
        if (w <= 0 || h <= 0 || count <= 0) return;

        float left = UiKit.Dpf(29);
        float right = w - UiKit.Dpf(4);
        float top = UiKit.Dpf(19);
        float bottom = h - UiKit.Dpf(45);
        float plotH = bottom - top;
        float plotW = right - left;
        if (plotH <= 0 || plotW <= 0) return;

        var max = Math.Max(1, _months.Max(m => m.Total));
        _line.SetStyle(Paint.Style.Stroke);
        _line.StrokeWidth = Math.Max(1f, UiKit.Dpf(1f));
        _line.SetPathEffect(new DashPathEffect(new[] { UiKit.Dpf(2.5f), UiKit.Dpf(4.5f) }, 0));
        _text.SetTypeface(_regular);
        _text.TextSize = UiKit.Dpf(9f);
        _text.Color = Palette.Text4;
        _text.TextAlign = Paint.Align.Right;

        for (var tick = 0; tick < 3; tick++)
        {
            var value = tick == 0 ? max : tick == 1 ? (max + 1) / 2 : 0;
            var y = bottom - plotH * value / max;
            _line.Color = Palette.LineTint(tick == 2 ? 72 : 42);
            _line.SetPathEffect(tick == 2 ? null : new DashPathEffect(new[] { UiKit.Dpf(2.5f), UiKit.Dpf(4.5f) }, 0));
            canvas.DrawLine(left, y, right, y, _line);
            var baseline = Math.Max(UiKit.Dpf(9f), y + UiKit.Dpf(3.1f));
            canvas.DrawText(value.ToString(System.Globalization.CultureInfo.InvariantCulture), left - UiKit.Dpf(5), baseline, _text);
        }
        _line.SetPathEffect(null);

        var slot = plotW / count;
        var barW = Math.Min(UiKit.Dpf(22f), slot * 0.55f);
        if (barW < UiKit.Dpf(3f)) barW = UiKit.Dpf(3f);
        var radius = Math.Min(UiKit.Dpf(8f), barW / 2f);
        for (var i = 0; i < count; i++)
        {
            var m = _months[i];
            var cx = left + slot * (i + 0.5f);
            var fraction = Math.Clamp(m.Total / (float)max, 0f, 1f);
            var barH = plotH * fraction;
            var barTop = bottom - barH;
            if (m.Total > 0)
            {
                var rect = new RectF(cx - barW / 2f, barTop, cx + barW / 2f, bottom);
                // 两色六参构造从 API 1 可用（不用 API 29 才有的多色位置重载），保持 minSdk 24 兼容。
                using var shader = new LinearGradient(0, barTop, 0, bottom,
                    Palette.Accent, Palette.Alpha(Palette.Info, Palette.IsLight ? 0.62f : 0.72f), Shader.TileMode.Clamp!);
                _fill.SetStyle(Paint.Style.Fill);
                _fill.SetShader(shader);
                canvas.DrawRoundRect(rect, radius, radius, _fill);
                _fill.SetShader(null);
                // 顶部一小段柔光，让水彩色块不是冷硬的 KPI 柱。
                _fill.Color = Palette.Alpha(Palette.Surface, Palette.IsLight ? 0.18f : 0.12f);
                var cap = new RectF(rect.Left + UiKit.Dpf(2), rect.Top + UiKit.Dpf(2), rect.Right - UiKit.Dpf(2), Math.Min(rect.Top + UiKit.Dpf(12), rect.Bottom - UiKit.Dpf(2)));
                if (cap.Height() > 0) canvas.DrawRoundRect(cap, radius * 0.7f, radius * 0.7f, _fill);
            }
            else
            {
                _fill.Color = Palette.LineTint(105);
                var zero = new RectF(cx - UiKit.Dpf(5), bottom - UiKit.Dpf(1.5f), cx + UiKit.Dpf(5), bottom + UiKit.Dpf(1.5f));
                canvas.DrawRoundRect(zero, UiKit.Dpf(1.5f), UiKit.Dpf(1.5f), _fill);
            }

            _text.SetTypeface(_bold);
            _text.TextSize = UiKit.Dpf(11.2f);
            _text.Color = m.Total > 0 ? Palette.Text : Palette.Text4;
            _text.TextAlign = Paint.Align.Center;
            var valueBaseline = Math.Max(UiKit.Dpf(11f), barTop - UiKit.Dpf(6f));
            canvas.DrawText(m.Total.ToString("N0", System.Globalization.CultureInfo.InvariantCulture), cx, valueBaseline, _text);

            _text.SetTypeface(_regular);
            _text.TextSize = UiKit.Dpf(9.2f);
            _text.Color = Palette.Text3;
            var monthLabel = m.YearMonth.Replace("-", ".");
            if (monthLabel.Length > 7) monthLabel = monthLabel[^7..];
            canvas.DrawText(monthLabel, cx, bottom + UiKit.Dpf(17f), _text);

            if (m.TopCount > 0)
            {
                _text.SetTypeface(_bold);
                _text.TextSize = UiKit.Dpf(8.8f);
                _text.Color = Palette.Amber;
                canvas.DrawText($"★{m.TopCount.ToString(System.Globalization.CultureInfo.InvariantCulture)}", cx, bottom + UiKit.Dpf(32f), _text);
            }
        }
    }
}
