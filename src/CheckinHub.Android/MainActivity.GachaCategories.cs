using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using CheckinHub.Android.Ui;
using CheckinHub.Core.Models;
using Orientation = Android.Widget.Orientation;

namespace CheckinHub.Android;

// 森空岛两游戏按分类分区，再在分类内显示具体卡池的统计卡，不把分类名当作卡池标题。
public partial class MainActivity
{
    private void AppendSklandOfficialCategories(LinearLayout content, GachaSummary summary)
    {
        var tone = GachaGameTone(summary.GameKey);
        var grouped = summary.Pools
            .GroupBy(pool => string.IsNullOrWhiteSpace(pool.CategoryName) ? string.Empty : (string.IsNullOrWhiteSpace(pool.Category) ? pool.PoolType : pool.Category))
            .Select((group, index) => new
            {
                Index = index,
                Pools = group.ToList(),
                Name = group.Select(pool => pool.CategoryName).FirstOrDefault(name => !string.IsNullOrWhiteSpace(name)) ?? "其他寻访",
                Order = group.Where(pool => pool.CategoryOrder > 0).Select(pool => pool.CategoryOrder).DefaultIfEmpty(int.MaxValue).Min(),
            })
            .OrderBy(group => group.Order)
            .ThenBy(group => group.Index)
            .ToList();
        var head = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        head.SetGravity(GravityFlags.CenterVertical);
        head.SetPadding(UiKit.Dp(4), UiKit.Dp(18), UiKit.Dp(4), UiKit.Dp(6));
        head.AddView(UiKit.Text(this, "卡池分类", 15.5f, Palette.Text, bold: true), new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        head.AddView(UiKit.Text(this, $"{grouped.Count} 个分类 · {summary.Pools.Count} 个卡池", 10.5f, Palette.Text3));
        content.AddView(head);
        foreach (var category in grouped)
        {
            var categoryKey = summary.GameKey + "|" + category.Name;
            var collapsed = _gachaCollapsedCategories.Contains(categoryKey);
            var total = category.Pools.Sum(pool => pool.Total);
            var top = category.Pools.Sum(pool => pool.TopCount);
            var four = category.Pools.Sum(pool => pool.FourCount);
            var free = category.Pools.Sum(pool => pool.FreeCount);
            var freeTop = category.Pools.Sum(pool => pool.FreeTopCount);
            var header = new LinearLayout(this) { Orientation = Orientation.Vertical };
            header.SetPadding(UiKit.Dp(13), UiKit.Dp(11), UiKit.Dp(13), UiKit.Dp(10));
            header.Background = UiKit.RoundRect(Palette.Alpha(tone, 0.10f), 16, Palette.Alpha(tone, 0.30f), 1);
            header.ContentDescription = $"卡池分类 {category.Name}，{total} 抽，六星 {top}，五星 {four}";
            void ToggleCategory()
            {
                if (!_gachaCollapsedCategories.Add(categoryKey)) _gachaCollapsedCategories.Remove(categoryKey);
                PersistGachaUiSet("collapsed_categories", _gachaCollapsedCategories);
                RenderPage();
            }
            var titleRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            titleRow.SetGravity(GravityFlags.CenterVertical);
            var marker = new View(this);
            marker.Background = UiKit.RoundRect(tone, 999);
            titleRow.AddView(marker, new LinearLayout.LayoutParams(UiKit.Dp(4), UiKit.Dp(18)) { RightMargin = UiKit.Dp(8) });
            titleRow.AddView(UiKit.Text(this, category.Name, 16f, tone, bold: true), new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            titleRow.AddView(UiKit.Text(this, $"{total} 抽", 11.2f, Palette.Text2, bold: true, mono: true));
            header.AddView(titleRow);
            var detail = summary.GameKey == "endfield" && free > 0
                ? $"六星 {top} · 五星 {four} · 免费 {free} 抽（含六星 {freeTop} 次）"
                : $"六星 {top} · 五星 {four}";
            var sub = UiKit.Text(this, detail, 10.5f, Palette.Text2);
            sub.SetPadding(UiKit.Dp(12), UiKit.Dp(5), 0, 0);
            header.AddView(sub);
            header.AddView(BuildGachaFoldControl(!collapsed, $"展开该分类 · {total} 抽 ▼", "收起该分类 ▲", collapsed ? $"展开 {category.Name} 分类" : $"收起 {category.Name} 分类", ToggleCategory), new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(7) });
            AddWithTopMargin(content, header, 10);
            if (collapsed) continue;
            foreach (var pool in category.Pools)
                AddWithTopMargin(content, BuildGachaPoolCard(pool, "6★", summary.GameKey), 8);
        }
    }
}
