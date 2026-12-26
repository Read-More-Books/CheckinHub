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
        if (requestCode == GachaImportFileRequestCode)
        {
            if (resultCode == Result.Ok && data?.Data != null)
                _ = ImportGachaFileFromUriAsync(data.Data);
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
            sb.Append("。");
            _gachaMessage = sb.ToString();
            _gachaMessageError = false;
            if (!outcomes.Any(o => o.GameKey == _gachaGame))
                _gachaGame = outcomes[0].GameKey;
            _gachaShowAllGold = false;
            _gachaShowAllMonths = false;
            SetStatus($"已从本地备份导入 {outcomes.Sum(o => o.AddedCount)} 条新记录");
            UiKit.Haptic(_pageHost, UiKit.HapticKind.Success);
            ShowToast("已导入，记录仅保存在本机");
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
