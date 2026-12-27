using CheckinHub.Core.Services;
namespace CheckinHub.Tests;
internal static class Round24HsrImportPreviewTests
{
    public static void Run(Action<string, Action> run)
    {
        run("R36 HSR UIGF/SRGF multi-file preview is read-only, then confirmed merge deduplicates and preserves history", () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "checkinhub-r36-import-" + Guid.NewGuid().ToString("N"));
            try
            {
                var svc = new GachaService(new GachaRecordStore(dir));
                var srgf = GachaFileImport.Parse("{\"info\":{\"srgf_version\":\"v1.0\",\"uid\":\"100000001\"},\"list\":[{\"id\":\"1001\",\"item_id\":\"1308\",\"item_type\":\"角色\",\"name\":\"银狼\",\"rank_type\":\"5\",\"gacha_type\":\"11\",\"time\":\"2026-01-01 10:00:00\"},{\"id\":\"1002\",\"item_id\":\"20001\",\"item_type\":\"光锥\",\"name\":\"测试光锥\",\"rank_type\":\"4\",\"gacha_type\":\"12\",\"time\":\"2026-01-01 10:00:01\"}]}");
                var uigf = GachaFileImport.Parse("{\"info\":{\"version\":\"4.2\"},\"hkrpg\":[{\"uid\":\"100000001\",\"list\":[{\"id\":\"1002\",\"item_id\":\"20001\",\"item_type\":\"光锥\",\"name\":\"测试光锥\",\"rank_type\":\"4\",\"gacha_type\":\"12\",\"time\":\"2026-01-01 10:00:01\"},{\"id\":\"1003\",\"item_id\":\"1308\",\"item_type\":\"角色\",\"name\":\"银狼\",\"rank_type\":\"5\",\"gacha_type\":\"21\",\"time\":\"2026-01-02 10:00:00\"}]}]}");
                if (!srgf.Ok || !uigf.Ok) throw new Exception("fixtures parse " + srgf.Error + uigf.Error);
                var combined = GachaFileImport.Combine(new[] { srgf, uigf });
                if (!combined.Ok || combined.Sets.Count != 1) throw new Exception("same UID sets combined");
                var preview = svc.PreviewExternal(combined);
                if (preview.Count != 1 || preview[0].AddedCount != 3 || preview[0].TotalCount != 3) throw new Exception("preview expected 3 unique incoming records");
                if (Directory.Exists(dir) && Directory.EnumerateFiles(dir).Any()) throw new Exception("preview wrote to disk");
                var first = svc.ImportExternal(combined);
                if (first[0].AddedCount != 3 || first[0].TotalCount != 3) throw new Exception("first confirmed import");
                var again = svc.PreviewExternal(combined);
                if (again[0].AddedCount != 0 || again[0].TotalCount != 3) throw new Exception("duplicate preview");
                var second = svc.ImportExternal(srgf);
                if (second[0].AddedCount != 0 || second[0].TotalCount != 3) throw new Exception("duplicate import added rows");
                var saved = svc.Store.Load("hsr", "100000001");
                if (saved == null || saved.Records.Count != 3 || saved.Records.Select(r => r.Id).Distinct().Count() != 3 || saved.Records.Single(r => r.Id == "1003").PoolType != "21") throw new Exception("deduplicated saved history");
            }
            finally { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { } }
        });
    }
}
