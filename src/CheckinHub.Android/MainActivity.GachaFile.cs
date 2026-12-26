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
    private string? _gachaPendingExportJson;

    private void OpenGachaImportFilePicker()
    {
        if (_gachaFetching) return;
        try
        {
            var intent = new Intent(Intent.ActionOpenDocument);
            intent.AddCategory(Intent.CategoryOpenable);
            intent.SetType("*/*");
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
            if (resultCode == Result.Ok && data?.Data != null)
                _ = ImportGachaFileFromUriAsync(data.Data);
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
        base.OnActivityResult(requestCode, resultCode, data);
    }

    private async Task ImportGachaFileFromUriAsync(global::Android.Net.Uri uri)
    {
        if (_gachaFetching) return;
        EnsureGachaService();
        _gachaFetching = true;
        _gachaMessage = string.Empty;
        _gachaMessageError = false;
        _gachaProgressText = "正在读取所选本地备份…";
        UiKit.HideSoftKeyboard(this);
        RenderPage();
        try
        {
            var bytes = await Task.Run(() => ReadSelectedGachaFile(uri));
            if (bytes.Length == 0)
            {
                _gachaProgressText = string.Empty;
                _gachaMessage = "文件为空，没有可导入的记录。";
                _gachaMessageError = true;
                return;
            }
            var raw = Encoding.UTF8.GetString(bytes);
            var parsed = GachaFileImport.Parse(raw);
            if (!parsed.Ok)
            {
                _gachaProgressText = string.Empty;
                _gachaMessage = parsed.Error + (parsed.SkippedRecords > 0 ? $"（跳过 {parsed.SkippedRecords} 条不完整记录）" : string.Empty);
                _gachaMessageError = true;
                return;
            }
            var outcomes = await Task.Run(() => _gachaService!.ImportExternal(parsed));
            _gachaProgressText = string.Empty;
            if (outcomes.Count == 0)
            {
                _gachaMessage = "没有找到可导入的抽卡记录。";
                _gachaMessageError = true;
                return;
            }
            var sb = new StringBuilder();
            sb.Append($"已导入 {parsed.Format}：");
            sb.Append(string.Join("；", outcomes.Select(o =>
                $"{GachaGameCatalog.Get(o.GameKey)?.DisplayName ?? o.GameKey} UID {o.Uid}：新增 {o.AddedCount}，共 {o.TotalCount}")));
            if (parsed.SkippedRecords > 0)
                sb.Append($"；跳过 {parsed.SkippedRecords} 条不完整记录");
            sb.Append("。记录已写入本机长期档案，来源授权过期不影响查看；以后新增的记录可再次导入合并。");
            _gachaMessage = sb.ToString();
            _gachaMessageError = false;
            if (!outcomes.Any(o => o.GameKey == _gachaGame))
                _gachaGame = outcomes[0].GameKey;
            _gachaShowAllGold = false;
            _gachaShowAllMonths = false;
            SetStatus($"已从本地备份导入 {outcomes.Sum(o => o.AddedCount)} 条新记录");
            UiKit.Haptic(_pageHost, UiKit.HapticKind.Success);
            ShowToast("已导入并保存在本机长期档案");
        }
        catch (Exception ex)
        {
            _gachaProgressText = string.Empty;
            _gachaMessage = "读取文件失败：" + ex.Message;
            _gachaMessageError = true;
        }
        finally
        {
            _gachaFetching = false;
            _gachaProgressText = string.Empty;
            _gachaProgressLabel = null;
            if (_page == AppPage.Gacha)
            {
                UpdateStatusBar();
                RenderPage();
            }
        }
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
