using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using CheckinHub.Core.Adapters;
using CheckinHub.Core.Models;

namespace CheckinHub.Tests;

internal static class Program
{
    private static int _passed;
    private static readonly List<string> Failures = new();

    private static void Check(bool ok, string what)
    {
        if (!ok) throw new InvalidOperationException(what);
    }

    private static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what}: expected [{expected}], got [{actual}]");
    }

    internal static void Run(string name, Action test)
    {
        try
        {
            test();
            _passed++;
            Console.WriteLine("PASS " + name);
        }
        catch (Exception ex)
        {
            Failures.Add(name + ": " + ex.Message);
            Console.WriteLine("FAIL " + name + ": " + ex.Message);
            if (ex is not InvalidOperationException) Console.WriteLine(ex.StackTrace);
        }
    }

    private static ProgressStat Stat(ProgressKind kind, int cur, int max, RewardClaim reward = RewardClaim.NotApplicable, bool completed = false, bool claimed = false)
        => new() { Kind = kind, Current = cur, Max = max, Reward = reward, Completed = completed, Claimed = claimed };

    private static ProgressPresentation Show(ProgressStat stat, bool isEvent = false, bool upcoming = false)
        => ProgressStatusPresenter.Describe(stat, isEvent, upcoming);

    private static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        StatusTests();
        VisibilityTests();
        AdapterTests.Run();
        Round2Tests.Run();
        DiagnosticsTests.Run(Run);
        UpdateSignatureTests.Run(Run);
        Round3Tests.Run();
        Round4DataAvailabilityTests.Run();
        Round4IntegrationRegressionTests.Run();
        Round5UXTests.Run(Run);
        Round6UXTests.Run(Run);
        Round7SafetyTests.Run(Run);
        Round8UpdateTests.Run(Run);
        Round9GachaTests.Run(Run);
        Round10ReleaseTests.Run(Run);
        Round11GachaPolishTests.Run(Run);
        Round12ReliabilityTests.Run(Run);
        Round13IconSystemTests.Run(Run);
        Round14OfficialGachaTests.Run(Run);
        Round15UiRedesignTests.Run(Run);
        Round16RailArchiveTests.Run(Run);
        Round17RefreshSafetyTests.Run(Run);
        Round18AppearanceGuideTests.Run(Run);
        Round19WuwaCloudTests.Run(Run);
        Round20GachaArtAndTabsTests.Run(Run);
        Round21HsrGachaTests.Run(Run);
        Round22LaunchCenterHsrCloudTests.Run(Run);
        Round23WeChatHandoffTests.Run(Run);
        Round24HsrImportPreviewTests.Run(Run);
        Round25SettingsResetTests.Run(Run);
        Round26LoginFreshnessRiskTests.Run(Run);
        Round27AbyssAlignmentAndStartupRiskTests.Run(Run);
        Round28RiskGuardAndPacingTests.Run(Run);
        Round29UpdateScheduleAndBattleIconTests.Run(Run);
        Round30ProgressAestheticTests.Run(Run);
        Round31OfficialMetadataUiTests.Run(Run);
        Round32BannerRarityAndTimingTests.Run(Run);
        Round33SklandGachaTests.Run(Run);
        Round34OfficialCategoriesTests.Run(Run);
        Round34GachaDisplayTests.Run(Run);
        Round35PoolIdentityAndDiagnosticsTests.Run(Run);
        Round36UserRequestTests.Run(Run);
        Round37HsrWarpStatsTests.Run(Run);
        Round38UnifiedLoginTests.Run(Run);
        Round39GachaDisplaySettingsTests.Run(Run);
Round40GachaUnifiedUiTests.Run(Run);
        Round41ArtworkViewerAndCardLayoutTests.Run(Run);
        Round80FeedbackTests.Run(Run);
        Round81UpdateResumeTests.Run(Run);
        Round82DownloadTelemetryTests.Run(Run);
        Round83AuditTests.Run(Run);
        Round85RiskPreventionTests.Run(Run);
        Round87Release401Tests.Run(Run);
        Round88BannerTypographyTests.Run(Run);
        Round40LaunchUpdatePromptTests.Run(Run);
        Round41SignedTodayPulseTests.Run(Run);
        Console.WriteLine();
        Console.WriteLine($"RESULT passed={_passed} failed={Failures.Count}");
        foreach (var failure in Failures) Console.WriteLine("  FAILED " + failure);
        return Failures.Count == 0 ? 0 : 1;
    }

    private static void StatusTests()
    {
        Run("presenter: goal reached is not a finished/claimed reward", () =>
        {
            var stat = Stat(ProgressKind.Accumulation, 100, 100);
            var view = Show(stat);
            Equal("100/100", view.RightText, "right");
            Equal("已达标", view.DetailSuffix, "suffix");
            Equal(ProgressTone.Success, view.TextTone, "text tone");
            Check(!ProgressStatusPresenter.IsFinished(stat), "reached goal must remain actionable for rewards");
            Equal("", Show(stat, upcoming: true).DetailSuffix, "upcoming progress does not claim reached");
            Equal("", Show(Stat(ProgressKind.Accumulation, 50, 100)).DetailSuffix, "partial progress");
            Check(!ProgressStatusPresenter.IsFinished(Stat(ProgressKind.Accumulation, 100, 100, completed: true)), "legacy Completed flag ignored for accumulation");
            var claimable = Show(Stat(ProgressKind.Accumulation, 100, 100, RewardClaim.Claimable));
            Equal("已有可领取奖励", claimable.DetailSuffix, "reward is still claimable after points target");
            Check(!ProgressStatusPresenter.IsFinished(Stat(ProgressKind.Accumulation, 100, 100, RewardClaim.Claimable)), "claimable reward still needs attention");
        });
        Run("presenter: reward requires explicit claim state", () =>
        {
            var unknown = Stat(ProgressKind.Reward, 4, 4, RewardClaim.Unknown, completed: true);
            Equal("4/4", Show(unknown).RightText, "finished tasks do not prove claimed");
            Equal("", Show(unknown).DetailSuffix, "no guessed claim suffix");
            Check(!ProgressStatusPresenter.IsFinished(unknown), "unknown reward still attention-worthy");
            var claimable = Stat(ProgressKind.Reward, 4, 4, RewardClaim.Claimable, completed: true);
            var view = Show(claimable);
            Equal("可领取", view.RightText, "claimable right");
            Equal("奖励待领取", view.DetailSuffix, "claimable suffix");
            Equal(ProgressTone.Accent, view.TextTone, "claimable tone");
            Check(!ProgressStatusPresenter.IsFinished(claimable), "claimable not finished");
            Equal("", Show(claimable, upcoming: true).DetailSuffix, "upcoming reward does not show claim wording");
            var claimed = Stat(ProgressKind.Reward, 4, 4, RewardClaim.Claimed, completed: true, claimed: true);
            view = Show(claimed);
            Equal("已领取", view.RightText, "claimed right");
            Equal("奖励已领取", view.DetailSuffix, "claimed suffix");
            Equal(ProgressTone.Muted, view.BarTone, "claimed bar muted");
            Check(ProgressStatusPresenter.IsFinished(claimed), "claimed is finished");
        });
        Run("presenter: Echo of War remaining reward chances use dedicated neutral wording", () =>
        {
            var available = Show(Stat(ProgressKind.RewardChancesRemaining, 2, 3));
            Equal("剩余 2/3", available.RightText, "remaining right text");
            Equal("本周还可获取奖励 2 次", available.DetailSuffix, "remaining positive wording");
            Equal(ProgressTone.Neutral, available.TextTone, "remaining is neutral");
            Equal(ProgressTone.Accent, available.BarTone, "remaining bar stays accent");
            var zero = Stat(ProgressKind.RewardChancesRemaining, 0, 3, completed: true, claimed: true);
            var exhausted = Show(zero);
            Equal("剩余 0/3", exhausted.RightText, "zero still means remaining zero");
            Equal("本周已无可领取奖励", exhausted.DetailSuffix, "zero remaining wording");
            Equal(ProgressTone.Neutral, exhausted.TextTone, "exhausted is not success/claimed");
            Equal("", Show(zero, upcoming: true).DetailSuffix, "upcoming hides weekly claim wording");
            Check(!ProgressStatusPresenter.IsFinished(zero), "zero remaining never means already claimed/finished");
            Check(!Show(Stat(ProgressKind.RewardChancesRemaining, 3, 3)).DetailSuffix.Contains("已领取"), "available chances are not claimed records");
            Check(!ProgressStatusPresenter.Describe(zero).DetailSuffix.Contains("已领完"), "exhaustion never renders misleading claimed-out wording");
            var wrongDirection = Show(Stat(ProgressKind.RewardChancesRemaining, -1, 3));
            Equal("剩余 0/3", wrongDirection.RightText, "negative remaining clamped in presenter");
            Equal("本周已无可领取奖励", wrongDirection.DetailSuffix, "negative remaining exhausted");
        });
        Run("presenter: remaining discount budget is not a completion flag", () =>
        {
            var remain = Stat(ProgressKind.QuotaRemaining, 2, 3);
            Equal("2/3", Show(remain).RightText, "remaining ratio");
            Equal("本周还可享受减半 2 次", Show(remain).DetailSuffix, "remaining suffix");
            var zero = Stat(ProgressKind.QuotaRemaining, 0, 3, completed: true);
            Equal("本周减半次数已用完", Show(zero).DetailSuffix, "exhausted");
            Check(!ProgressStatusPresenter.IsFinished(zero), "discount exhausted does not finish dailies");
        });
        Run("presenter: counter never infers target/reward completion", () =>
        {
            foreach (var kind in new[] { ProgressKind.Counter, ProgressKind.Status })
            {
                var stat = Stat(kind, 9, 9, RewardClaim.Unknown, completed: true);
                var view = Show(stat);
                Equal(kind == ProgressKind.Counter ? "9/9" : "", view.RightText, "counter/status right");
                Equal("", view.DetailSuffix, "counter/status suffix");
                Equal(ProgressTone.Neutral, view.TextTone, "counter/status neutral");
                Check(!ProgressStatusPresenter.IsFinished(stat), "counter/status never inferred finished");
            }
        });
        Run("presenter: finished/cleared distinct from claimed reward", () =>
        {
            var done = Stat(ProgressKind.Finished, 1, 1, completed: true);
            Equal("已完成", Show(done).RightText, "finished right");
            Equal("已完成", Show(done).DetailSuffix, "finished suffix");
            Check(ProgressStatusPresenter.IsFinished(done), "finished done");
            Check(!ProgressStatusPresenter.IsFinished(Stat(ProgressKind.Finished, 1, 1, RewardClaim.Claimable)), "finished is not reward claimed");
            var notDone = Stat(ProgressKind.Finished, 0, 1);
            Equal("0/1", Show(notDone).RightText, "not done progress");
            var cleared = Stat(ProgressKind.Cleared, 6, 6, completed: true);
            Equal("已通关", Show(cleared).RightText, "cleared right");
            Equal("已通关", Show(cleared).DetailSuffix, "cleared suffix");
            Check(ProgressStatusPresenter.IsFinished(cleared), "cleared done");
            Equal("3/6", Show(Stat(ProgressKind.Cleared, 3, 6)).RightText, "partial clear");
            var legacy = Stat(ProgressKind.Unknown, 0, 0, claimed: true);
            Equal("已领取", Show(legacy).RightText, "legacy claimed compatibility");
        });
    }

    private static void VisibilityTests()
    {
        Run("visibility: filter only unopened, keep expired/ongoing/unknown and inputs intact", () =>
        {
            const long now = 1_800_000_000;
            var future = new ProgressStat { Label = "future", StartTimestamp = now + 60 };
            var exactlyNow = new ProgressStat { Label = "starts now", StartTimestamp = now };
            var ongoing = new ProgressStat { Label = "ongoing", StartTimestamp = now - 60, EndTimestamp = now + 60 };
            var expired = new ProgressStat { Label = "expired", StartTimestamp = now - 100, EndTimestamp = now - 60 };
            var unknown = new ProgressStat { Label = "unknown time" };
            var flagged = new ProgressStat { Label = "explicit unopened no timestamp", NotYetOpen = true };
            var items = new List<ProgressStat> { future, exactlyNow, ongoing, expired, unknown, flagged };
            Check(ProgressVisibility.DefaultShowUnopened, "default remains show");
            Check(ProgressVisibility.Filter(items, true, now).SequenceEqual(items), "default/on preserves all");
            var filtered = ProgressVisibility.Filter(items, false, now);
            Check(filtered.SequenceEqual(new[] { exactlyNow, ongoing, expired, unknown }), "only future + explicit unopened removed");
            Check(items.Count == 6 && items.Contains(future), "filter must not mutate snapshots");
            Check(ProgressVisibility.IsUnopened(future, now) && !ProgressVisibility.IsUnopened(expired, now), "classification");
            Check(!ProgressVisibility.Accepts(future, false, now) && ProgressVisibility.Accepts(future, false, now + 120), "clock changes classification when hiding");
            Check(!ProgressVisibility.Accepts(new ProgressStat { StartTimestamp = now + 5, NotYetOpen = false }, false, now), "future rejected");
            Check(!ProgressVisibility.Accepts(flagged, false, now), "explicit unopened rejected even without timestamp");
        });
    }
}
