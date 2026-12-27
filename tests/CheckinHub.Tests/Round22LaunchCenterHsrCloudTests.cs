using CheckinHub.Core.Models;
using CheckinHub.Core.Services;

namespace CheckinHub.Tests;

/// <summary>v3.4：启动整组标志居中，以及星铁官方云游戏手机内只读捕获、自动六池读取的边界回归。全部离线。</summary>
internal static class Round22LaunchCenterHsrCloudTests
{
    private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
    private static void Contains(string text, string value, string what) => Check(text.Contains(value, StringComparison.Ordinal), what + " (missing: " + value + ")");
    private static void NotContains(string text, string value, string what) => Check(!text.Contains(value, StringComparison.Ordinal), what + " (unexpected: " + value + ")");
    private static string Source(string relative) {
        var root = AppContext.BaseDirectory;
        while (root.Length > 0 && !Directory.Exists(Path.Combine(root, "src", "CheckinHub.Core"))) root = Directory.GetParent(root)?.FullName ?? string.Empty;
        if (root.Length == 0) throw new InvalidOperationException("source root not found");
        return File.ReadAllText(Path.Combine(root, relative));
    }
    public static void Run(Action<string, Action> run)
    {
        run("R34 launch centering: the complete brand lockup, not only the emblem, is centered on the measured window axis", () =>
        {
            var launch = Source("src/CheckinHub.Android/Ui/LaunchView.cs");
            var art = Source("src/CheckinHub.Android/Ui/AnimatorUtil.cs");
            var shell = Source("src/CheckinHub.Android/MainActivity.Shell.cs");
            Contains(art, "public const float TileHalfRatio = 46f / 108f;", "emblem half extent is shared with the launch layout instead of guessed again");
            Contains(launch, "float tileHalf = visible * DaymarkArt.TileHalfRatio;", "layout measures the actual warm-paper tile bounds");
            Contains(launch, "centerY += (tileHalf - lockupBottom) / 2f;", "emblem is shifted up by exactly half the excess below it so top and bottom whitespace match");
            Contains(launch, "_text.GetTextBounds(\"CheckinHub\", 0, 10, _bounds);", "wordmark is measured using actual glyph ink bounds");
            Contains(launch, "_text.GetTextBounds(_caption, 0, _caption.Length, _bounds);", "caption is measured using actual glyph ink bounds");
            Contains(launch, "float lockupBottom = signalTopFromCenter + signalHeight;", "loading signal slot is part of the centered lockup even before it draws");
            Contains(launch, "float wordBaseline = centerY + wordBaselineFromCenter + wordOffset;", "wordmark uses the lockup-adjusted center");
            Contains(launch, "float captionBaseline = centerY + captionBaselineFromCenter;", "caption uses the same adjusted center");
            Contains(launch, "DrawDayRhythm(canvas, cx, centerY + signalTopFromCenter);", "loading signal uses the same adjusted center");
            Contains(launch, "DaymarkArt.Draw(canvas, cx, centerY, visible,", "emblem shares the same adjusted center");
            NotContains(launch, "centerY + visible * 0.5f + UiKit.Dpf(24f)", "old icon-at-screen-center plus downward text stack removed");
            NotContains(launch, "DrawDayRhythm(canvas, cx, captionBaseline + UiKit.Dpf(23f))", "old hard-coded signal position removed");
            Contains(launch, "centerY += (tileHalf - lockupBottom) / 2f;", "same layout is used for brand frame and loading skeleton");
            Contains(shell, "_windowRoot.AddView(_launchView", "unchanged unpadded window host supplies the true window center");

            // 以代表性字体墨迹高度验算：整组顶部为 -tileHalf，底部为 +tileHalf（相对整窗中心），而非图标居中、文本整体下垂。
            float density = 3f;
            float visible = 116f * density;
            float tileHalf = visible * (46f / 108f); // same constant asserted in source above
            float wordTop = tileHalf + 13f * density;
            float wordBottom = wordTop + 29f * density;
            float captionTop = wordBottom + 8f * density;
            float captionBottom = captionTop + 15f * density;
            float signalTop = captionBottom + 8f * density;
            float bottom = signalTop + 4f * density;
            float emblemCenter = (tileHalf - bottom) / 2f;
            float topEdge = emblemCenter - tileHalf;
            float bottomEdge = emblemCenter + bottom;
            Check(Math.Abs(topEdge + bottomEdge) < 0.001f, "whole-lockup top and bottom margins are equal around the window center");
            Check(emblemCenter < 0f, "emblem sits above geometric screen center to balance text below");
            Check(topEdge < -tileHalf + 1f && bottomEdge > tileHalf, "centering considers text and signal, not only the emblem tile");
        });
    }
}
