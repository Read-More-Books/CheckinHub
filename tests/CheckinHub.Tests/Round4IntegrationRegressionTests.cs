using System.Reflection;
using System.Text.Json.Nodes;
using CheckinHub.Core.Adapters;
using CheckinHub.Core.Models;
using CheckinHub.Core.Net;

namespace CheckinHub.Tests;

/// <summary>
/// l-4 integration regressions: a field that is returned but cannot be read as a real number
/// must stay unavailable. No network, credentials or private account data are used.
/// </summary>
internal static class Round4IntegrationRegressionTests
{
    private static void Check(bool ok, string what)
    {
        if (!ok) throw new InvalidOperationException(what);
    }

    private static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what}: expected [{expected}], got [{actual}]");
    }

    private static void Invoke(Type type, string method, params object?[] args)
    {
        var info = type.GetMethod(method, BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("method not found: " + method);
        try { info.Invoke(null, args); }
        catch (TargetInvocationException ex) when (ex.InnerException != null)
        {
            throw new InvalidOperationException(method + " threw: " + ex.InnerException.Message, ex.InnerException);
        }
    }

    private static JsonObject Load(string name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", name);
        return JsonNode.Parse(File.ReadAllText(path))?.AsObject()
            ?? throw new InvalidOperationException("fixture is not an object: " + path);
    }

    private static ProgressStat Find(GameInfoSnapshot snapshot, string label)
    {
        var rows = snapshot.Activities.Where(a => a.Label == label).ToList();
        if (rows.Count != 1) throw new InvalidOperationException($"expected one row [{label}], got {rows.Count}");
        return rows[0];
    }

    private static GameInfoSnapshot Zzz(JsonObject data)
    {
        var snapshot = new GameInfoSnapshot();
        Invoke(typeof(MiHoYoAdapter), "ParseZzzNote", data, snapshot);
        return snapshot;
    }

    private static GameInfoSnapshot Arknights(JsonObject root)
    {
        var snapshot = new GameInfoSnapshot();
        Invoke(typeof(SklandAdapter), "ParseArknightsInfo", new ApiResponse { StatusCode = 200, Body = root.ToJsonString() }, snapshot);
        return snapshot;
    }

    private static void CheckOpaque(ProgressStat stat, string what)
    {
        var view = ProgressStatusPresenter.Describe(stat);
        Equal(ProgressKind.Status, stat.Kind, what + " kind");
        Equal(0, stat.Current, what + " current is not populated with a guessed number");
        Equal(0, stat.Max, what + " max is not populated with a guessed target");
        Equal("", view.RightText, what + " must not show a numeric ratio");
        Equal("", view.DetailSuffix, what + " must not infer a completion/action suffix");
        Check(!stat.Completed && !stat.Claimed && !ProgressStatusPresenter.IsFinished(stat), what + " must not be classified finished/claimed");
    }

    public static void Run()
    {
        Program.Run("ZZZ bounty: real numbers still render, but unreadable num/total can never become 0/8000", () =>
        {
            var partial = Load("zzz-note-uigf.json");
            partial["bounty_commission"]!.AsObject()["num"] = JsonValue.Create(4321);
            var partialRow = Find(Zzz(partial), "零号空洞悬赏");
            Equal(ProgressKind.Accumulation, partialRow.Kind, "nonzero numeric sample is a real ratio");
            Equal(4321, partialRow.Current, "current raw value");
            Equal(8000, partialRow.Max, "target raw value");
            Equal("4321/8000", ProgressStatusPresenter.Describe(partialRow).RightText, "partial ratio reaches presenter");
            Check(!ProgressStatusPresenter.IsFinished(partialRow) && !partialRow.Completed, "bounty target alone does not claim reward/completion");

            var invalid = new (string Name, Action<JsonObject> Apply)[]
            {
                ("num missing", b => b.Remove("num")),
                ("num null", b => b["num"] = null),
                ("num malformed", b => b["num"] = JsonValue.Create("not-a-number")),
                ("num negative", b => b["num"] = JsonValue.Create(-1)),
                ("num fractional", b => b["num"] = JsonValue.Create(0.5)),
                ("num above Int32", b => b["num"] = JsonValue.Create((long)int.MaxValue + 1)),
                ("total missing", b => b.Remove("total")),
                ("total null", b => b["total"] = null),
                ("total malformed", b => b["total"] = JsonValue.Create("bad")),
                ("total zero", b => b["total"] = JsonValue.Create(0)),
                ("total negative", b => b["total"] = JsonValue.Create(-8000)),
                ("total fractional", b => b["total"] = JsonValue.Create(8000.5)),
                ("total above Int32", b => b["total"] = JsonValue.Create((long)int.MaxValue + 1)),
                ("both missing", b => { b.Remove("num"); b.Remove("total"); }),
            };
            foreach (var (name, apply) in invalid)
            {
                var data = Load("zzz-note-uigf.json");
                apply(data["bounty_commission"]!.AsObject());
                var row = Find(Zzz(data), "零号空洞悬赏");
                CheckOpaque(row, "ZZZ bounty " + name);
                Check(row.Detail.Contains("num/total 不可用") && row.Detail.Contains("未推断悬赏进度"), name + ": names unavailable fields and refuses to infer");
                Check(!row.Detail.Contains("距刷新约") && !row.Detail.Contains("0/8000"), name + ": no real progress or refresh derived from invalid numeric fields");
            }
        });

        Program.Run("ZZZ bounty: non-object root shapes are named as returned, while explicit null stays null", () =>
        {
            foreach (var (shape, node) in new (string, JsonNode?)[]
            {
                ("array", new JsonArray()),
                ("string", JsonValue.Create("unavailable")),
                ("number", JsonValue.Create(7)),
                ("boolean", JsonValue.Create(false)),
                ("boolean", JsonValue.Create(true)),
            })
            {
                var data = Load("zzz-note-uigf.json");
                data["bounty_commission"] = node?.DeepClone();
                var row = Find(Zzz(data), "零号空洞悬赏");
                CheckOpaque(row, "ZZZ bounty root " + shape);
                Check(row.Detail.Contains("实际为 " + shape + " 而非对象") && row.Detail.Contains("未推断悬赏进度"), shape + ": reports the actual JSON kind, not null or a progress guess");
                Check(!row.Detail.Contains("=null"), shape + ": must not be mislabeled as a null bounty");
            }
            var actualNull = Load("zzz-note-uigf.json");
            actualNull["bounty_commission"] = null;
            var nullRow = Find(Zzz(actualNull), "零号空洞悬赏");
            CheckOpaque(nullRow, "ZZZ bounty explicit null");
            Check(nullRow.Detail.Contains("bounty_commission=null") && nullRow.Detail.Contains("不可用"), "explicit JSON null keeps its null wording");
        });

        Program.Run("Arknights hire: returned elapsed timestamp with unreadable count is stale, not absent", () =>
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            foreach (var (name, applyCount) in new (string, Action<JsonObject>)[]
            {
                ("missing", h => h.Remove("refreshCount")),
                ("null", h => h["refreshCount"] = null),
                ("malformed", h => h["refreshCount"] = JsonValue.Create("bad")),
                ("negative", h => h["refreshCount"] = JsonValue.Create(-1)),
            })
            {
                var root = Load("skland-arknights-state.json");
                var hire = root["data"]!.AsObject()["building"]!.AsObject()["hire"]!.AsObject();
                applyCount(hire);
                hire["completeWorkTime"] = JsonValue.Create(now - 120);
                var row = Find(Arknights(root), "公开招募 · 标签刷新");
                CheckOpaque(row, "Arknights hire count " + name + " with elapsed deadline");
                Check(row.Detail.Contains("接口未返回有效 refreshCount") && row.Detail.Contains("无法确认当前刷新次数"), name + ": unknown count is not fabricated as zero");
                Check(row.Detail.Contains("接口记录的 completeWorkTime=") && row.Detail.Contains("已到/已过") && row.Detail.Contains("待重新同步"), name + ": returned elapsed deadline reported stale/awaiting sync");
                Check(row.Detail.Contains("无法确认下次刷新/倒计时") && !row.Detail.Contains("未返回有效 completeWorkTime"), name + ": does not claim a returned timestamp was absent or unusable");
                Check(!row.Detail.Contains("下一次刷新 ") && !row.Detail.Contains("下次刷新 20") && !row.Detail.Contains("剩余 "), name + ": no synthesized future refresh or positive countdown");
                Equal("", ProgressStatusPresenter.Describe(row).RightText, name + ": no numeric progress reaches UI");
            }

            var absentRoot = Load("skland-arknights-state.json");
            var absentHire = absentRoot["data"]!.AsObject()["building"]!.AsObject()["hire"]!.AsObject();
            absentHire.Remove("refreshCount");
            absentHire.Remove("completeWorkTime");
            var absentRow = Find(Arknights(absentRoot), "公开招募 · 标签刷新");
            CheckOpaque(absentRow, "Arknights hire without count or deadline");
            Check(absentRow.Detail.Contains("接口未返回有效 completeWorkTime") && absentRow.Detail.Contains("无法确认下次刷新/倒计时"), "truly missing deadline keeps its distinct unknown wording");
            Check(!absentRow.Detail.Contains("已到/已过"), "missing deadline is not described as returned and elapsed");
        });
    }
}
