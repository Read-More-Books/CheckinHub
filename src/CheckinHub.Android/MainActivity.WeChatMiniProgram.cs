using Android.Content;
using CheckinHub.Android.Ui;

namespace CheckinHub.Android;

// 星铁官方小程序只做只读查询入口：用户给的是微信内小程序口令（#小程序://...），不是 Android/微信公开的
// URL Scheme 或 URL Link，外部应用无法直接落地到小程序页面。因此点按时把该口令原样写入剪贴板并打开微信，
// 由微信自己识别或用户粘贴一次；不读取微信数据、不截屏、不抓包，也不把统计摘要当作抽卡档案导入。
public partial class MainActivity
{
    private const string HsrOfficialWeChatMiniProgram = "崩坏星穹铁道官方";
    // 用户提供的微信内小程序分享口令；外部 App 无法保证直接落地，复制后由微信自行识别。
    private const string HsrOfficialWeChatShareCode = "#小程序://星穹铁道/LISjIvWkaQIFzwg";
    private const string WeChatPackageName = "com.tencent.mm";

    /// <summary>用户主动点击「去微信查询」才调用；只写公开小程序口令到剪贴板，不接触账号或授权参数。</summary>
    private void OpenHsrOfficialMiniProgramQuery()
    {
        if (_gachaFetching) return;
        try
        {
            var launch = PackageManager?.GetLaunchIntentForPackage(WeChatPackageName);
            if (launch == null)
            {
                _gachaMessage = "没有检测到微信。请先安装微信，再回来点这里查询；本机抽卡记录和已有备份不受影响。";
                _gachaMessageError = true;
                RenderPage();
                return;
            }
            var copied = TryCopyMiniProgramName();
            launch.AddFlags(ActivityFlags.NewTask);
            StartActivity(launch);
            UiKit.Haptic(_pageHost, UiKit.HapticKind.Success);
            ShowToast(copied ? "已复制官方小程序口令并打开微信，请在微信内粘贴打开；若未识别可搜索「崩坏星穹铁道官方」" : "已打开微信，请粘贴口令或搜索「崩坏星穹铁道官方」");
        }
        catch (Exception)
        {
            _gachaMessage = "暂时无法打开微信。请手动打开微信，搜索官方小程序「崩坏星穹铁道官方」；本机抽卡记录不受影响。";
            _gachaMessageError = true;
            if (_page == AppPage.Gacha) RenderPage();
        }
    }

    private bool TryCopyMiniProgramName()
    {
        try
        {
            if (GetSystemService(ClipboardService) is not ClipboardManager clipboard) return false;
            clipboard.PrimaryClip = ClipData.NewPlainText("星铁官方小程序口令", HsrOfficialWeChatShareCode);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
