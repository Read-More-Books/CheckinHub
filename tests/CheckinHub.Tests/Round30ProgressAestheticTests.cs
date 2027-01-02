namespace CheckinHub.Tests;

/// <summary>v3.6.03：进度条不搞一刀切。战绩用玉釉、资源用液面、抽卡用星轨、签到用珠串、下载用光栅；各自保真语义与无障碍。</summary>
internal static class Round30ProgressAestheticTests
{
    private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
    private static void Equal<T>(T expected, T actual, string what) { if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new InvalidOperationException(what + ": expected " + expected + ", got " + actual); }
    private static string Source(string relative) => File.ReadAllText(Path.Combine(Root(), relative.Replace('/', Path.DirectorySeparatorChar)));
    private static string Root()
    {
        var root = AppContext.BaseDirectory;
        for (var i = 0; i < 10 && !Directory.Exists(Path.Combine(root, "src", "CheckinHub.Android")); i++) root = Path.GetDirectoryName(root) ?? root;
        return root;
    }
    private static void Has(string source, string token, string what) { Check(source.Contains(token, StringComparison.Ordinal), what + " (missing: " + token + ")"); }
    private static void HasNot(string source, string token, string what) { Check(!source.Contains(token, StringComparison.Ordinal), what + " (unexpected: " + token + ")"); }

    public static void Run(Action<string, Action> run)
    {
        run("R40 context-specific design: battle jade gloss, resource liquid dew, gacha star trail, run beads and download data-stream are separate widgets, not one skin", () =>
        {
            var battle = Source("src/CheckinHub.Android/Ui/BattleProgressView.cs");
            var resource = Source("src/CheckinHub.Android/Ui/ResourceGaugeView.cs");
            var gacha = Source("src/CheckinHub.Android/Ui/GachaMeterView.cs");
            var runBar = Source("src/CheckinHub.Android/Ui/RunProgressView.cs");
            var download = Source("src/CheckinHub.Android/Ui/DownloadProgressView.cs");
            var rail = Source("src/CheckinHub.Android/Ui/ProgressRailView.cs");
            var info = Source("src/CheckinHub.Android/MainActivity.Info.cs");
            var records = Source("src/CheckinHub.Android/MainActivity.GameRecords.cs");
            var checkin = Source("src/CheckinHub.Android/MainActivity.Checkin.cs");
            var update = Source("src/CheckinHub.Android/MainActivity.Update.cs");
            var members = new[] { battle, resource, gacha, runBar, download, rail };
            foreach (var forbidden in new[] { "AuroraProgressView", "MeterRenderer", "internal static class MeterRenderer" })
                foreach (var member in members) HasNot(member, forbidden, "no shared one-size-fits-all progress skin");
            foreach (var (name, source) in new[] { ("battle", battle), ("resource", resource), ("gacha", gacha), ("run", runBar), ("download", download), ("rail", rail) })
            {
                Check(!source.Contains("using static CheckinHub.Android.Ui", StringComparison.Ordinal), name + " is self-contained");
                Check(Source("src/CheckinHub.Android/Ui/" + (name == "run" ? "RunProgressView" : name == "download" ? "DownloadProgressView" : name == "rail" ? "ProgressRailView" : name == "gacha" ? "GachaMeterView" : name == "battle" ? "BattleProgressView" : "ResourceGaugeView") + ".cs").Length > 1000, name + " has real drawing implementation");
            }
            // 深渊/终局：横向三停玉色渐变 + 上半部釉光 + 同色细边。
            Has(battle, "public sealed class BattleProgressView : View", "battle gets own widget");
            Has(battle, "_start = Mix(tint, Color.Black, Palette.IsLight ? 0.10f : 0.05f);", "jade deep end");
            Has(battle, "_end = Mix(tint, Color.White, Palette.IsLight ? 0.34f : 0.32f);", "jade bright end");
            Has(battle, "new LinearGradient(0f, 0f, w, 0f, new[] { _start.ToArgb(), mid.ToArgb(), _end.ToArgb() }", "battle fill travels horizontally through three jade stops");
            Has(battle, "_glossShader = new LinearGradient(0f, 0f, 0f, h,", "battle has its own top-light gloss pass");
            Has(battle, "Color.Argb(78, 255, 255, 255)", "restrained glass/jade highlight");
            HasNot(battle, "DrawOval", "battle is not resource dew");
            HasNot(battle, "Indeterminate", "battle achievement bars are always determinate");
            // 资源：竖向液面 + 凝胶露珠，颜色仍来自原 ResourceAccent / full Warning。
            Has(resource, "public sealed class ResourceGaugeView : View", "resource gets own liquid widget");
            Has(resource, "new LinearGradient(0f, 0f, 0f, h, new[] { top.ToArgb(), middle.ToArgb(), bottom.ToArgb() }", "resource fill is vertical liquid: bright surface to deeper bottom");
            Has(resource, "canvas.DrawOval(_dewRect, _dew);", "resource front has a dew highlight instead of gloss overlay");
            Has(resource, "if (_fillRect.Width() >= h * 1.75f)", "dew only appears safely inside a substantial liquid fill");
            Has(resource, "_dewRect.Set(right - h * 0.86f, h * 0.17f, right - h * 0.44f, h * 0.47f);", "dew stays inside rounded right cap");
            HasNot(resource, "_gloss", "liquid uses its own vertical shading, no shared gloss paint");
            HasNot(resource, "Indeterminate", "resource amount is always known; unknown never shows a fake fluid bar");
            // 抽卡：保留每处 start/end，星轨细光线和星点高光，绝不套玉釉或液面。
            Has(gacha, "public sealed class GachaMeterView : View", "gacha keeps its established own widget");
            Has(gacha, "new LinearGradient(0, 0, right, 0, _start, _end, Shader.TileMode.Clamp!);", "each gacha role keeps its original two-color probability identity");
            Has(gacha, "private readonly Paint _sheen", "gacha has a star-trail sheen");
            Has(gacha, "private readonly Paint _glint", "gacha has a star glint");
            Has(gacha, "canvas.DrawLine(h * 0.92f, h * 0.29f, right - h * 0.92f, h * 0.29f, _sheen);", "fine bright trail stays inside fill");
            Has(gacha, "canvas.DrawCircle(right - h * 0.52f, h * 0.36f, Math.Max(1f, h * 0.135f), _glint);", "spark near leading edge is material, not a milestone");
            HasNot(gacha, "_gloss", "gacha is not the battle gloss design");
            HasNot(gacha, "DrawOval", "gacha is not resource dew");
            // 签到：小批量珠串、较多步骤细玉线，与数据进度语义分离。
            Has(runBar, "public sealed class RunProgressView : View", "check-in run gets an activity indicator, not a data bar");
            Has(runBar, "private const int MaxBeads = 6;", "short batches use a bounded number of beads");
            Has(runBar, "if (_max >= 2 && _max <= MaxBeads)\n            DrawBeads(canvas, w, h);", "2–6 steps choose bead trail");
            Has(runBar, "if (i < _progress)", "beads illuminate only by actual step position, not success inference");
            Has(runBar, "if (active && slot > h * 1.45f)", "only current bead gets tiny position glint");
            Has(runBar, "private void DrawThread(Canvas canvas, float w, float h)", "long batches fall back to a compact thread so pips never become unreadable");
            HasNot(runBar, "ShowCheckmarks", "run position is not a completed reward checkmark");
            // 下载：冷色数据通道 + 斜向光栅，支持未知总长单向光带。
            Has(download, "public sealed class DownloadProgressView : View", "download gets a transfer-specific widget");
            Has(download, "private readonly Paint _stripe", "download has its own data-stream raster");
            Has(download, "canvas.DrawLine(x, band.Bottom + UiKit.Dpf(1f), x + slope, band.Top - UiKit.Dpf(1f), _stripe);", "diagonal raster drawn inside transfer band");
            Has(download, "canvas.ClipPath(_clip);", "stripes cannot bleed outside rounded band");
            Has(download, "public bool Indeterminate", "download alone exposes unknown-length state");
            Has(download, "if (_indeterminate)\n        {", "unknown length takes a separate moving-band path");
            // 接线必须把不同语境送往不同组件。
            Has(info, "var progress = new ResourceGaugeView(this, color) { Max = safeMax };", "resource card uses liquid gauge");
            Has(records, "private BattleProgressView BuildBattleProgress(int current, int max, Color color)", "battle owns its own builder");
            Equal(2, System.Text.RegularExpressions.Regex.Matches(records, @"BuildBattleProgress\(mode\.").Count, "stars and scores both use the jade battle view, not the resource gauge");
            Has(checkin, "var progress = new RunProgressView(this);", "running strip uses bead/trail indicator");
            var telemetry = Source("src/CheckinHub.Android/Ui/DownloadTelemetryView.cs");
            Has(update, "telemetry = new DownloadTelemetryView(this);", "download modal uses the layered telemetry card");
            Has(telemetry, "_bar.Progress = percent;", "known content length still shows only real percent");
            Has(update, "telemetry?.Update(p.Received, p.Total, p.Notice);", "telemetry consumes real persisted bytes and engine notices");
            HasNot(info, "new BattleProgressView", "real-time resources never borrow the achievement design");
            HasNot(records, "ResourceGaugeView", "battle records never borrow stamina-liquid design");
            HasNot(checkin, "ResourceGaugeView", "check-in never reuses resource gauge");
            HasNot(update, "BattleProgressView", "download never reuses achievements bar");
            Has(rail, "public const int SegmentedHeightDp = 20;", "existing ordinary info rail remains distinct and untouched");
            Has(rail, "public const int ContinuousHeightDp = 12;", "existing continuous rail height remains");
            Has(rail, "_fill.Color = Palette.Info;", "existing ordinary rail quota color remains");
            Has(rail, "_fill.Color = Color.White;", "continuous task rails restore an opaque paint before applying their own gradient; the old gray-wash bug is fixed inside this widget only");
            Has(rail, "否则整条渐变会被底色 alpha 压成灰绿", "root cause is documented next to the rail-specific fix");
            var appearance = Source("src/CheckinHub.Android/MainActivity.Appearance.cs");
            Has(appearance, "private SeekBar BuildAppearanceSeekBar", "drag sliders in settings are input controls, not restyled as progress bars");
        });

        run("R40 coverage and material quality: all plain native data bars are replaced with readable, themed vector finishes; no network or API>24 graphics", () =>
        {
            foreach (var relative in new[] { "MainActivity.Info.cs", "MainActivity.GameRecords.cs", "MainActivity.Checkin.cs", "MainActivity.Update.cs" })
            {
                var text = Source("src/CheckinHub.Android/" + relative);
                HasNot(text, "ProgressBarStyleHorizontal", relative + " has no native Material data bar left");
                HasNot(text, "new ProgressBar(", relative + " no longer instantiates native progress bars");
                HasNot(text, "ProgressTintList", relative + " no longer tints native bars");
            }
            var info = Source("src/CheckinHub.Android/MainActivity.Info.cs");
            var records = Source("src/CheckinHub.Android/MainActivity.GameRecords.cs");
            var gacha = Source("src/CheckinHub.Android/MainActivity.Gacha.cs");
            var telemetry = Source("src/CheckinHub.Android/Ui/DownloadTelemetryView.cs");
            var checkin = Source("src/CheckinHub.Android/MainActivity.Checkin.cs");
            var update = Source("src/CheckinHub.Android/MainActivity.Update.cs");
            Has(info, "new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(10))", "resource gauge gets 10dp body under the large value");
            Equal(2, System.Text.RegularExpressions.Regex.Matches(records, @"new LinearLayout\.LayoutParams\(ViewGroup\.LayoutParams\.MatchParent, UiKit\.Dp\(8\)\)").Count, "battle stars and score rows get readable 8dp bars");
            Has(checkin, "new LinearLayout.LayoutParams(UiKit.Dp(82), UiKit.Dp(8))", "check-in indicator stays compact beside spinner and live label");
            Has(checkin, "progressAnim.Update += (_, e) => progress.Progress = (int)(e.Animation?.AnimatedValue ?? _runIndex);", "existing short one-shot step animation still drives real position");
            Has(telemetry, "new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(12))", "download bar is prominent 12dp inside the telemetry card");
            Has(telemetry, "_bar.Indeterminate = !totalKnown;", "unknown total still switches to indeterminate");
            foreach (var token in new[] {
                "new GachaMeterView(this, Palette.Violet, Palette.Accent, Palette.InkAlpha(18), 8)",
                "new GachaMeterView(this, Palette.Violet, Palette.Accent, Palette.InkAlpha(20), 8)",
                "new GachaMeterView(this, Palette.Violet, Palette.Info, Palette.InkAlpha(17), 10)",
                "new GachaMeterView(this, Palette.Violet, Palette.Info, Palette.InkAlpha(15), 6)" }) Has(gacha, token, "gacha role keeps its own color pair at refined thickness: " + token);
            Equal(1, System.Text.RegularExpressions.Regex.Matches(gacha, "new GachaMeterView\\(this, barStart, barEnd, Palette.InkAlpha\\(19\\), 10\\)").Count, "pity star trail uses role-specific warning/neutral colors at 10dp");
            foreach (var name in new[] { "BattleProgressView.cs", "ResourceGaugeView.cs", "RunProgressView.cs", "DownloadProgressView.cs", "GachaMeterView.cs" })
            {
                var source = Source("src/CheckinHub.Android/Ui/" + name);
                Has(source, "PaintFlags.AntiAlias", name + " vector anti-aliasing on");
                Has(source, "canvas.DrawRoundRect(", name + " capsule geometry");
                HasNot(source, "RuntimeShader", name + " is API24 safe");
                HasNot(source, "SetImageResource", name + " needs no bitmap skin assets");
                HasNot(source, "http://", name + " needs no network assets");
                HasNot(source, "BlurMaskFilter", name + " avoids software blur");
            }
        });

        run("R40 truth & resilience: every finish is presentational only; zero stays zero, fractions clamp, unknown download is not a percent, reduced motion/low-end settle statically", () =>
        {
            var battle = Source("src/CheckinHub.Android/Ui/BattleProgressView.cs");
            var resource = Source("src/CheckinHub.Android/Ui/ResourceGaugeView.cs");
            var gacha = Source("src/CheckinHub.Android/Ui/GachaMeterView.cs");
            var runBar = Source("src/CheckinHub.Android/Ui/RunProgressView.cs");
            var download = Source("src/CheckinHub.Android/Ui/DownloadProgressView.cs");
            foreach (var (name, source) in new[] { ("battle", battle), ("resource", resource) })
            {
                Has(source, "var next = Math.Clamp(value, 0, _max);", name + " progress clamps to real range");
                Has(source, "var next = Math.Max(1, value);", name + " max cannot divide by zero");
                Has(source, "if (_progress <= 0) return;", name + " zero draws only track, no fake fill");
                Has(source, "var fraction = Math.Clamp(_progress / (float)_max, 0f, 1f);", name + " fill proportion is actual Progress/Max");
                Has(source, "var fillWidth = Math.Max(w * fraction, Math.Min(UiKit.Dpf(", name + " nonzero tiny sample stays visible only as hairline");
                HasNot(source, "DrawCircle", name + " invents no decorative endpoint circles");
            }
            Has(gacha, "Fraction = max > 0 ? Math.Clamp(value / (float)max, 0f, 1f) : 0f;", "gacha fraction remains clamped");
            Has(gacha, "if (Fraction <= 0f) return;", "gacha zero remains empty");
            Has(gacha, "var right = Math.Max(h, w * Fraction);", "existing minimum visible gacha endpoint retained");
            Check(gacha.IndexOf("if (right >= h * 1.25f)", StringComparison.Ordinal) > gacha.IndexOf("var right = Math.Max(h, w * Fraction);", StringComparison.Ordinal), "gacha glint is inside fill region after truthful width is computed");
            Has(runBar, "var next = Math.Max(1, value);", "run step count positive");
            Has(runBar, "var next = Math.Clamp(value, 0, _max);", "run position clamps to steps");
            Has(runBar, "var fraction = Math.Clamp(_progress / (float)_max, 0f, 1f);", "long-batch thread follows actual step fraction");
            Has(runBar, "if (_progress <= 0) return;", "run thread draws no filled progress before start");
            // 下载：确定态只走真实比例；不确定态在读取比例前 return；动画只服务不确定光带。
            Has(download, "var next = Math.Max(1, value);", "download max positive");
            Has(download, "var next = Math.Clamp(value, 0, _max);", "download percent clamps");
            Has(download, "if (_progress <= 0) return;", "known zero download draws empty groove");
            Has(download, "var fraction = Math.Clamp(_progress / (float)_max, 0f, 1f);", "known download fill uses actual fraction");
            var unknown = download.Substring(download.IndexOf("if (_indeterminate)\n        {", StringComparison.Ordinal));
            var untilReturn = unknown.Substring(0, unknown.IndexOf("return;", StringComparison.Ordinal));
            Check(unknown.StartsWith("if (_indeterminate)", StringComparison.Ordinal), "download unknown branch identified in OnDraw");
            Check(untilReturn.IndexOf("_progress", StringComparison.Ordinal) < 0, "indeterminate band never draws a claimed percent");
            Has(unknown, "var band = Math.Min(w, Math.Max(h * 3.2f, w * 0.34f));", "unknown is a bounded light band, not a nearly-full bar");
            Has(download, "if (!UiKit.MotionEnabled || UiKit.LowEndDevice)", "reduced motion / low-end shows static unknown band");
            Has(download, "RepeatCount = ValueAnimator.Infinite;", "only the indeterminate download band loops");
            Has(download, "if (value) StartMarquee(); else StopMarquee();", "switching to known length or cancelling stops marquee");
            Has(download, "StopMarquee();\n        base.OnDetachedFromWindow();", "detach stops and releases animator");
            Has(download, "_band.Set(left, 0f, left + band, h);", "unknown band travels through actual view bounds");
        });
    }
}
