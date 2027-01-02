using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using CheckinHub.Core.Updates;
using Color = Android.Graphics.Color;
using Orientation = Android.Widget.Orientation;

namespace CheckinHub.Android.Ui;

/// <summary>
/// v3.15.01 更新下载遥测卡：大号真实百分比、分阶段状态胶囊、实时网速与预计剩余时间。
/// 速率只来自已经落盘的字节；等待重连/校验时明确显示破折号，不用历史速度冒充当前吞吐。
/// 数字每 250ms 从速率仪刷新一次，停止传输后自动衰减并切换到等待数据状态。
/// </summary>
public sealed class DownloadTelemetryView : LinearLayout
{
    private enum Phase { Connecting, Downloading, Waiting, Retrying, Restarting, Verifying }

    private const int TickIntervalMs = 250;
    private readonly DownloadRateMeter _meter = new();
    private readonly DownloadProgressView _bar;
    private readonly TextView _percent;
    private readonly TextView _chip;
    private readonly TextView _status;
    private readonly TextView _speed;
    private readonly TextView _downloaded;
    private readonly TextView _eta;
    private readonly Action _tick;
    private long _received;
    private long _total;
    private string _notice = string.Empty;
    private Phase _phase = Phase.Connecting;
    private DownloadRateSnapshot _lastSnapshot;
    private bool _hasUpdate;
    private bool _attached;
    private string _chipLabel = string.Empty;
    private Color _chipTone = Color.Transparent;

    public DownloadTelemetryView(Context context) : base(context)
    {
        Orientation = Orientation.Vertical;
        SetPadding(UiKit.Dp(16), UiKit.Dp(15), UiKit.Dp(16), UiKit.Dp(14));
        Background = UiKit.Gradient(Palette.Surface2, Palette.Surface3, 18f,
            Palette.LineTint(Palette.IsLight ? 44 : 38), 1f);
        Elevation = UiKit.Dpf(2);
        _tick = OnTelemetryTick;

        // 第一层：百分比是唯一主角，阶段胶囊只说明现在处于哪一步，不重复展示百分比。
        var top = new LinearLayout(Context) { Orientation = Orientation.Horizontal };
        top.SetGravity(GravityFlags.CenterVertical);
        _percent = UiKit.Text(Context, "0%", 35f, Palette.Text, bold: true);
        _percent.Typeface = UiKit.Serif(true);
        _percent.SetIncludeFontPadding(false);
        top.AddView(_percent, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        _chip = UiKit.Text(Context, "连接中", 10.5f, Palette.Info, bold: true);
        _chip.SetPadding(UiKit.Dp(10), UiKit.Dp(5), UiKit.Dp(10), UiKit.Dp(5));
        _chip.SetIncludeFontPadding(false);
        top.AddView(_chip, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        AddView(top, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        _bar = new DownloadProgressView(Context)
        {
            Max = 100,
            Progress = 0,
            Indeterminate = false,
        };
        AddView(_bar, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(12))
        {
            TopMargin = UiKit.Dp(11),
        });

        // 状态预留两行高度：弱网重试提示换行时，弹层和取消按钮不会跟着上下跳动。
        _status = UiKit.Text(Context, "正在连接下载服务器…", 11.2f, Palette.Text2);
        _status.SetLineSpacing(0, 1.35f);
        _status.SetMinLines(2);
        _status.SetPadding(0, UiKit.Dp(8), 0, 0);
        AddView(_status, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        var rule = new View(Context) { Background = UiKit.RoundRect(Palette.LineTint(30), 999) };
        AddView(rule, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Math.Max(1, UiKit.Dp(1)))
        {
            TopMargin = UiKit.Dp(10),
            BottomMargin = UiKit.Dp(9),
        });

        // 第二层：实时网速单独一行，右侧对齐等宽数字，持续刷新时不推动左侧标签。
        var speedRow = new LinearLayout(Context) { Orientation = Orientation.Horizontal };
        speedRow.SetGravity(GravityFlags.CenterVertical);
        var speedLabel = UiKit.Text(Context, "实时网速", 10.5f, Palette.Text3, bold: true);
        speedRow.AddView(speedLabel, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        _speed = UiKit.Text(Context, "—", 21f, Palette.Accent, bold: true, mono: true);
        _speed.Gravity = GravityFlags.End | GravityFlags.CenterVertical;
        speedRow.AddView(_speed, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        AddView(speedRow, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        // 第三层：已下载与预计剩余做成两条读数，标签靠左、数值靠右。
        // 不再把两项塞进半宽等分栏：窄屏或大字号下“37.2 MB / 97.1 MB”也不会被省略号截断。
        var facts = new LinearLayout(Context) { Orientation = Orientation.Vertical };
        facts.SetPadding(0, UiKit.Dp(10), 0, 0);
        facts.AddView(BuildFactRow("已下载", "0 B / —", out _downloaded, mono: true),
            new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        var etaRow = BuildFactRow("预计剩余", "计算中…", out _eta, mono: false);
        facts.AddView(etaRow, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = UiKit.Dp(6),
        });
        AddView(facts, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        Render(Environment.TickCount64);
    }

    private LinearLayout BuildFactRow(string label, string initialValue, out TextView value, bool mono)
    {
        var row = new LinearLayout(Context) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        var caption = UiKit.Text(Context, label, 10.3f, Palette.Text4, bold: true);
        row.AddView(caption, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        value = UiKit.Text(Context, initialValue, 11.8f, Palette.Text, bold: true, mono: mono);
        value.Gravity = GravityFlags.End | GravityFlags.CenterVertical;
        value.SetMaxLines(1);
        value.Ellipsize = global::Android.Text.TextUtils.TruncateAt.End;
        row.AddView(value, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        return row;
    }

    /// <summary>接入真实下载进度；percent 不由调用方传入，统一按已收字节 / 官方清单大小计算。</summary>
    public void Update(long receivedBytes, long totalBytes, string? notice = null)
    {
        _received = Math.Max(0, receivedBytes);
        _total = Math.Max(0, totalBytes);
        _notice = notice ?? string.Empty;
        _hasUpdate = true;
        if (!string.IsNullOrWhiteSpace(_notice))
        {
            // 连接、倒计时与校验阶段没有数据流，立即停表；不能把上一段速度留在界面上。
            _meter.Pause();
            _lastSnapshot = default;
            _phase = ClassifyNotice(_notice);
        }
        else
        {
            _lastSnapshot = _meter.Observe(_received);
            _phase = _total > 0 && _received >= _total ? Phase.Verifying : Phase.Downloading;
        }
        Render(Environment.TickCount64);
    }

    private static Phase ClassifyNotice(string notice)
    {
        if (notice.Contains("校验值不符", StringComparison.Ordinal)
            || notice.Contains("从头", StringComparison.Ordinal)
            || notice.Contains("不支持断点续传", StringComparison.Ordinal))
            return Phase.Restarting;
        if (notice.Contains("校验", StringComparison.Ordinal))
            return Phase.Verifying;
        if (notice.Contains("自动续传", StringComparison.Ordinal)
            || notice.Contains("自动重试", StringComparison.Ordinal)
            || notice.Contains("连接中断", StringComparison.Ordinal))
            return Phase.Retrying;
        if (notice.Contains("正在连接", StringComparison.Ordinal)
            || notice.Contains("继续下载", StringComparison.Ordinal))
            return Phase.Connecting;
        return Phase.Connecting;
    }

    protected override void OnAttachedToWindow()
    {
        base.OnAttachedToWindow();
        _attached = true;
        ScheduleTick();
    }

    protected override void OnDetachedFromWindow()
    {
        _attached = false;
        RemoveCallbacks(_tick);
        base.OnDetachedFromWindow();
    }

    private void ScheduleTick()
    {
        RemoveCallbacks(_tick);
        if (_attached)
            PostDelayed(_tick, TickIntervalMs);
    }

    private void OnTelemetryTick()
    {
        if (!_attached)
            return;
        var now = Environment.TickCount64;
        if (_hasUpdate && string.IsNullOrWhiteSpace(_notice) && _phase == Phase.Downloading)
            _lastSnapshot = _meter.Snapshot(now);
        Render(now);
        ScheduleTick();
    }

    private void Render(long nowMs)
    {
        var totalKnown = _total > 0;
        var percent = totalKnown ? (int)Math.Clamp(_received * 100L / _total, 0L, 100L) : 0;
        _bar.Indeterminate = !totalKnown;
        if (totalKnown)
            _bar.Progress = percent;
        _percent.Text = totalKnown ? percent.ToString() + "%" : "—";

        var stalled = _phase == Phase.Downloading && _lastSnapshot.Stalled;
        var visiblePhase = stalled ? Phase.Waiting : _phase;
        var (chip, tone) = visiblePhase switch
        {
            Phase.Downloading => ("正在下载", Palette.Accent),
            Phase.Waiting => ("等待数据", Palette.Warning),
            Phase.Retrying => ("等待续传", Palette.Warning),
            Phase.Restarting => ("重新下载", Palette.Info),
            Phase.Verifying => ("正在校验", Palette.Info),
            _ => ("连接中", Palette.Info),
        };
        ApplyChip(chip, tone);

        string statusText;
        if (!string.IsNullOrWhiteSpace(_notice))
            statusText = _notice; // 重试原因、倒计时和校验阶段由下载引擎给出，原样展示不润色成乐观文案。
        else if (_phase == Phase.Verifying)
            statusText = $"下载完成（{DownloadTelemetryText.Size(_received)} / {DownloadTelemetryText.Size(_total)}），正在校验安装包…";
        else if (stalled)
            statusText = $"暂时没有新数据，已收到 {DownloadTelemetryText.Size(_received)}；网络恢复后会继续传输…";
        else if (totalKnown)
            statusText = $"已下载 {DownloadTelemetryText.Size(_received)} / {DownloadTelemetryText.Size(_total)} · {percent}%";
        else
            statusText = $"已收到 {DownloadTelemetryText.Size(_received)} · 总大小待确认";
        _status.Text = statusText;
        _status.SetTextColor(stalled || visiblePhase == Phase.Retrying || visiblePhase == Phase.Waiting ? Palette.Warning : Palette.Text2);

        var liveRate = _phase == Phase.Downloading && _lastSnapshot.HasRate;
        _speed.Text = liveRate ? (_lastSnapshot.Stalled ? "0 B/s" : DownloadTelemetryText.Speed(_lastSnapshot.BytesPerSecond)) : "—";
        _speed.SetTextColor(liveRate && !_lastSnapshot.Stalled ? Palette.Accent : Palette.Text3);
        _downloaded.Text = ProgressLabel();

        string etaText;
        if (_phase == Phase.Connecting)
            etaText = "计算中…";
        else if (_phase == Phase.Retrying)
            etaText = "等待网络恢复";
        else if (_phase == Phase.Restarting)
            etaText = "重新计算…";
        else if (!totalKnown)
            etaText = "总大小待确认";
        else if (_received >= _total)
            etaText = "即将完成";
        else if (_phase == Phase.Downloading && _lastSnapshot.HasRate && !_lastSnapshot.Stalled)
            etaText = DownloadTelemetryText.Eta(_received, _total, _lastSnapshot.BytesPerSecond);
        else
            etaText = "计算中…";
        _eta.Text = etaText;
    }

    private string ProgressLabel()
    {
        var got = DownloadTelemetryText.Size(_received);
        if (_total <= 0)
            return got + " / —";
        var all = DownloadTelemetryText.Size(_total);
        var gotSpace = got.LastIndexOf(' ');
        var allSpace = all.LastIndexOf(' ');
        if (gotSpace > 0 && allSpace > 0 && string.Equals(got[(gotSpace + 1)..], all[(allSpace + 1)..], StringComparison.Ordinal))
            return got[..gotSpace] + " / " + all; // 同单位只写一次：37.2 / 97.1 MB
        return got + " / " + all; // 断点很小或总额跨单位时保留各自单位，绝不擅自换单位
    }

    private void ApplyChip(string label, Color tone)
    {
        if (_chipLabel == label && _chipTone == tone)
            return;
        _chipLabel = label;
        _chipTone = tone;
        _chip.Text = label;
        _chip.SetTextColor(tone);
        _chip.Background = UiKit.RoundRect(Palette.Alpha(tone, Palette.IsLight ? 0.12f : 0.16f), 999);
    }
}
