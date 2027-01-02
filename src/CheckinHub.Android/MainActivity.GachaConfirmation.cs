using Android.App;

namespace CheckinHub.Android;

// v3.15：直读接口会先保存本机；保存后不抢切页，先让用户确认读取结果，再进入「记录与分析」。
public partial class MainActivity
{
    private void ShowGachaReadResultConfirmation(string gameKey, string message, int addedCount, System.Action onConfirmed)
    {
        var rule = CheckinHub.Core.Models.GachaGameCatalog.Get(gameKey);
        var title = $"读取完成 · {rule?.DisplayName ?? gameKey}";
        var detail = string.IsNullOrWhiteSpace(message) ? "记录已保存在本机。" : message;
        detail += addedCount > 0 ? $"\n\n本次新增 {addedCount} 条。确认后将进入「记录与分析」。" : "\n\n确认后将进入「记录与分析」。";
        new AlertDialog.Builder(this)!
            .SetTitle(title)!
            .SetMessage(detail)!
            .SetNegativeButton("稍后再看", (_, _) => { })
            .SetPositiveButton("确认并查看分析", (_, _) => onConfirmed())
            .Show();
    }
}
