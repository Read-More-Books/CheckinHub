using System.Text;
using Android.App;
using Android.Content;
using Android.Views;
using Android.Widget;
using CheckinHub.Android.Ui;
using CheckinHub.Core.Models;
using CheckinHub.Core.Services;

namespace CheckinHub.Android;

// UIGF / SRGF 离线文件导入：使用系统文件选择器读取用户明确选择的 JSON，只写到本机既有抽卡记录目录。
public partial class MainActivity
{
    private const int GachaImportFileRequestCode = 0x4741;
    private const int GachaExportFileRequestCode = 0x4742;
    private const int GachaExportCsvRequestCode = 0x4743;
    private string? _gachaPendingExportJson;
    private string? _gachaPendingExportCsv;

    private void OpenGachaImportFilePicker()
    {
        if (_gachaFetching) return;
        try
        {
            var intent = new Intent(Intent.ActionOpenDocument);
            intent.AddCategory(Intent.CategoryOpenable);
            intent.SetType("*/*");
            intent.PutExtra(Intent.ExtraAllowMultiple, true);
            StartActivityForResult(intent, GachaImportFileRequestCode);
        }
        catch (Exception ex)
        {
            _gachaMessage = "无法打开系统文件选择器：" + ex.Message;
            _gachaMessageError = true;
            RenderPage();
        }
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode == LocalBackgroundRequestCode)
        {
            if (resultCode == Result.Ok && data?.Data != null)
                _ = ImportLocalBackgroundAsync(data.Data);
            return;
        }
        if (requestCode == GachaImportFileRequestCode)
        {
            if (resultCode == Result.Ok)
            {
                var uris = new List<global::Android.Net.Uri>();
                if (data?.Data != null) uris.Add(data.Data);
                if (data?.ClipData != null) for (var i = 0; i < data.ClipData.ItemCount; i++) { var u = data.ClipData.GetItemAt(i)?.Uri; if (u != null && !uris.Any(x => x.Equals(u))) uris.Add(u); }
                if (uris.Count > 0) _ = PreviewGachaFilesFromUrisAsync(uris);
            }
            return;
        }
        if (requestCode == GachaExportFileRequestCode)
        {
            var pending = _gachaPendingExportJson;
            _gachaPendingExportJson = null;
            if (resultCode == Result.Ok && data?.Data != null && pending != null)
                _ = WriteGachaArchiveToUriAsync(data.Data, pending);
            return;
        }
        if (requestCode == GachaExportCsvRequestCode)
        {
            var pendingCsv = _gachaPendingExportCsv;
            _gachaPendingExportCsv = null;
            if (resultCode == Result.Ok && data?.Data != null && pendingCsv != null)
                _ = WriteWuwaCsvToUriAsync(data.Data, pendingCsv);
            return;
        }
        base.OnActivityResult(requestCode, resultCode, data);
    }

    private static string GachaFileName(global::Android.Net.Uri uri)
    {
        try
        {
            using var cursor = Application.Context.ContentResolver?.Query(uri, new[] { global::Android.Provider.IOpenableColumns.DisplayName }, null, null, null);
            if (cursor != null && cursor.MoveToFirst()) { var i = cursor.GetColumnIndex(global::Android.Provider.IOpenableColumns.DisplayName); if (i >= 0) { var n = cursor.GetString(i); if (!string.IsNullOrWhiteSpace(n)) return n!; } }
        }
        catch { }
        return "所选文件";
    }

    /// <summary>多文件先完整解析、在内存预览，不写盘；任一文件失败则整批不导入。</summary>
    private async Task PreviewGachaFilesFromUrisAsync(IReadOnlyList<global::Android.Net.Uri> uris)
    {
        if (_gachaFetching) return;
        EnsureGachaService();
        _gachaFetching = true;
        _gachaInfoTab = GachaInfoTab.Read;
        _gachaMessage = string.Empty; _gachaMessageError = false;
        _gachaProgressText = $"正在读取并校验 {uris.Count} 个本地备份…";
        UiKit.HideSoftKeyboard(this); RenderPage();
        try
        {
            var (files, combined, problem) = await Task.Run(() =>
            {
                var parsedFiles = new List<GachaFileParseResult>();
                foreach (var uri in uris)
                {
                    var name = GachaFileName(uri);
                    try
                    {
                        var bytes = ReadSelectedGachaFile(uri);
                        if (bytes.Length == 0) return (parsedFiles, (GachaFileParseResult?)null, $"{name}：文件为空。");
                        var parsed = GachaFileImport.Parse(Encoding.UTF8.GetString(bytes));
                        if (!parsed.Ok) return (parsedFiles, (GachaFileParseResult?)null, $"{name}：{parsed.Error}");
                        parsedFiles.Add(parsed);
                    }
                    catch (Exception ex) { return (parsedFiles, (GachaFileParseResult?)null, $"{name}：{ex.Message}"); }
                }
                var all = GachaFileImport.Combine(parsedFiles);
                return (parsedFiles, all, all.Ok ? string.Empty : all.Error);
            });
            _gachaProgressText = string.Empty;
            if (!string.IsNullOrEmpty(problem) || combined == null || !combined.Ok)
            {
                _gachaMessage = "未导入任何文件：" + (problem ?? "没有可导入的记录。");
                _gachaMessageError = true; return;
            }
            var preview = await Task.Run(() => _gachaService!.PreviewExternal(combined));
            if (preview.Count == 0) { _gachaMessage = "没有找到可导入的抽卡记录，本机记录未改动。"; _gachaMessageError = true; return; }
            var body = new StringBuilder();
            body.Append($"已校验 {uris.Count} 个文件（{combined.Format}），保存前预览：\n");
            foreach (var o in preview)
                body.Append($"• {GachaGameCatalog.Get(o.GameKey)?.DisplayName ?? o.GameKey} UID {o.Uid}：新增 {o.AddedCount} 条，合并后共 {o.TotalCount} 条\n");
            if (combined.SkippedRecords > 0) body.Append($"注意：文件中有 {combined.SkippedRecords} 条字段不完整或不合规的条目，未计入预览，不会写入。\n");
            body.Append("这是保存前预览，本机记录还没有改动。确认后才按游戏和 UID 追加合并、按记录去重，不覆盖或删除已有历史。");
            new AlertDialog.Builder(this)!.SetTitle($"确认导入 {uris.Count} 个文件？")!.SetMessage(body.ToString())!
                .SetNegativeButton("取消", (_, _) => { _gachaMessage = "已取消导入，本机记录未改动。"; _gachaMessageError = false; RenderPage(); })!
                .SetPositiveButton("确认导入", (_, _) => { _ = CommitGachaFilesAsync(files, combined); })!.Show();
        }
        catch (Exception ex) { _gachaProgressText = string.Empty; _gachaMessage = "读取文件失败，本机记录未改动：" + ex.Message; _gachaMessageError = true; }
        finally { _gachaFetching = false; _gachaProgressText = string.Empty; _gachaProgressLabel = null; if (_page == AppPage.Gacha) { UpdateStatusBar(); RenderPage(); } }
    }

    private async Task CommitGachaFilesAsync(IReadOnlyList<GachaFileParseResult> files, GachaFileParseResult combined)
    {
        if (_gachaFetching) return;
        _gachaFetching = true; _gachaMessage = string.Empty; _gachaMessageError = false; _gachaProgressText = "正在确认并原子合并到本机长期档案…"; RenderPage();
        try
        {
            var outcomes = await Task.Run(() => { var all = new List<GachaImportOutcome>(); foreach (var f in files) all.AddRange(_gachaService!.ImportExternal(f)); return all; });
            _gachaProgressText = string.Empty;
            if (outcomes.Count == 0) { _gachaMessage = "没有找到可导入的记录，本机记录未改动。"; _gachaMessageError = true; return; }
            var sb = new StringBuilder(); sb.Append($"已导入 {files.Count} 个文件（{combined.Format}）：");
            sb.Append(string.Join("；", outcomes.Select(o => $"{GachaGameCatalog.Get(o.GameKey)?.DisplayName ?? o.GameKey} UID {o.Uid}：新增 {o.AddedCount}，共 {o.TotalCount}")));
            if (combined.SkippedRecords > 0) sb.Append($"；另有 {combined.SkippedRecords} 条不合规条目被跳过，未写入");
            sb.Append("。原有历史保留并已按记录去重；授权过期不影响本机记录，以后可继续导入合并。");
            _gachaMessage = sb.ToString(); _gachaMessageError = false;
            if (!outcomes.Any(o => o.GameKey == _gachaGame)) _gachaGame = outcomes[0].GameKey;
            _gachaShowAllGold = false; _gachaShowAllMonths = false; _gachaInfoTab = GachaInfoTab.Results; _gachaScrollToTop = true;
            SetStatus($"已从本地备份导入 {outcomes.Sum(o => o.AddedCount)} 条新记录"); UiKit.Haptic(_pageHost, UiKit.HapticKind.Success); ShowToast("已导入并保存在本机长期档案");
        }
        catch (Exception ex) { _gachaProgressText = string.Empty; _gachaMessage = "写入时出错，已有记录保留；请检查存储空间后重试：" + ex.Message; _gachaMessageError = true; }
        finally { _gachaFetching = false; _gachaProgressText = string.Empty; _gachaProgressLabel = null; if (_page == AppPage.Gacha) { UpdateStatusBar(); RenderPage(); } }
    }

    /// <summary>本机所有 UID 的真实记录 → 用户选择保存位置的独立 JSON；系统文件选择器负责写入授权，不请求存储权限。</summary>
    private void StartGachaArchiveExport()
    {
        if (_gachaFetching) return;
        EnsureGachaService();
        try
        {
            if (!_gachaService!.HasLocalArchive())
            {
                _gachaMessage = "本机还没有可导出的抽卡记录。";
                _gachaMessageError = true;
                RenderPage();
                return;
            }
            _gachaPendingExportJson = _gachaService.ExportArchiveJson(DateTimeOffset.Now);
            var intent = new Intent(Intent.ActionCreateDocument);
            intent.AddCategory(Intent.CategoryOpenable);
            intent.SetType("application/json");
            intent.PutExtra(Intent.ExtraTitle, "CheckinHub-gacha-archive-" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".json");
            StartActivityForResult(intent, GachaExportFileRequestCode);
        }
        catch (Exception ex)
        {
            _gachaPendingExportJson = null;
            _gachaMessage = "暂时无法导出本机档案：" + ex.Message;
            _gachaMessageError = true;
            RenderPage();
        }
    }

    /// <summary>鸣潮 CSV：只导出用户已确认保存在本机的记录，不参与网络同步，也不读取授权/网页状态。</summary>
    private void StartWuwaCsvExport()
    {
        if (_gachaFetching) return;
        EnsureGachaService();
        try
        {
            var csv = _gachaService!.ExportWuwaCsv();
            if (string.IsNullOrEmpty(csv))
            {
                _gachaMessage = "本机还没有已保存的鸣潮抽卡记录，确认保存同步预览后再导出。";
                _gachaMessageError = true;
                RenderPage();
                return;
            }
            _gachaPendingExportCsv = csv;
            var intent = new Intent(Intent.ActionCreateDocument);
            intent.AddCategory(Intent.CategoryOpenable);
            intent.SetType("text/csv");
            intent.PutExtra(Intent.ExtraTitle, "CheckinHub-wuwa-gacha-" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".csv");
            StartActivityForResult(intent, GachaExportCsvRequestCode);
        }
        catch (Exception ex)
        {
            _gachaPendingExportCsv = null;
            _gachaMessage = "暂时无法导出鸣潮记录：" + ex.Message;
            _gachaMessageError = true;
            RenderPage();
        }
    }

    private async Task WriteWuwaCsvToUriAsync(global::Android.Net.Uri uri, string csv)
    {
        if (_gachaFetching) return;
        _gachaFetching = true;
        _gachaMessage = string.Empty;
        _gachaMessageError = false;
        _gachaProgressText = "正在写出鸣潮记录 CSV…";
        RenderPage();
        try
        {
            var bytes = WuwaGachaCsv.ToUtf8Bytes(csv);
            await Task.Run(() => WriteBytesToSelectedFile(uri, bytes));
            _gachaProgressText = string.Empty;
            _gachaMessage = "已导出鸣潮记录 CSV。文件只包含本机已保存的抽卡字段与各池名称，不含临时链接、登录态或授权参数，可用表格软件打开。";
            _gachaMessageError = false;
            SetStatus("已导出鸣潮 CSV");
            UiKit.Haptic(_pageHost, UiKit.HapticKind.Success);
            ShowToast("鸣潮记录 CSV 已导出");
        }
        catch (Exception ex)
        {
            _gachaProgressText = string.Empty;
            _gachaMessage = "写出 CSV 失败：" + ex.Message;
            _gachaMessageError = true;
        }
        finally
        {
            _gachaFetching = false;
            _gachaProgressText = string.Empty;
            if (_page == AppPage.Gacha)
            {
                UpdateStatusBar();
                RenderPage();
            }
        }
    }

    private static void WriteBytesToSelectedFile(global::Android.Net.Uri uri, byte[] bytes)
    {
        using var stream = Application.Context.ContentResolver?.OpenOutputStream(uri, "wt")
                           ?? throw new InvalidOperationException("系统没有返回可写入的文件流");
        stream.Write(bytes, 0, bytes.Length);
        stream.Flush();
    }

    private async Task WriteGachaArchiveToUriAsync(global::Android.Net.Uri uri, string json)
    {
        if (_gachaFetching) return;
        _gachaFetching = true;
        _gachaMessage = string.Empty;
        _gachaMessageError = false;
        _gachaProgressText = "正在写出本机长期档案…";
        RenderPage();
        try
        {
            var bytes = new UTF8Encoding(false).GetBytes(json);
            await Task.Run(() =>
            {
                using var stream = Application.Context.ContentResolver?.OpenOutputStream(uri, "wt")
                                   ?? throw new InvalidOperationException("系统没有返回可写入的文件流");
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush();
            });
            _gachaProgressText = string.Empty;
            _gachaMessage = "已导出本机抽卡档案。以后可通过「导入抽卡档案」恢复并合并；文件不含授权链接或登录态，可长期保存。";
            _gachaMessageError = false;
            SetStatus("已导出抽卡长期档案");
            UiKit.Haptic(_pageHost, UiKit.HapticKind.Success);
            ShowToast("本机抽卡档案已导出");
        }
        catch (Exception ex)
        {
            _gachaProgressText = string.Empty;
            _gachaMessage = "写出档案失败：" + ex.Message;
            _gachaMessageError = true;
        }
        finally
        {
            _gachaFetching = false;
            _gachaProgressText = string.Empty;
            if (_page == AppPage.Gacha)
            {
                UpdateStatusBar();
                RenderPage();
            }
        }
    }

    private static byte[] ReadSelectedGachaFile(global::Android.Net.Uri uri)
    {
        using var stream = Application.Context.ContentResolver?.OpenInputStream(uri)
                           ?? throw new InvalidOperationException("系统没有返回可读取的文件流");
        using var memory = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (memory.Length + read > GachaFileImport.MaxFileBytes)
                throw new InvalidDataException($"文件超过 {GachaFileImport.MaxFileBytes / 1024 / 1024} MB 上限，未导入");
            memory.Write(buffer, 0, read);
        }
        return memory.ToArray();
    }
}
