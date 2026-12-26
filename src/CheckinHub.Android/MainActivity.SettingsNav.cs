using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using CheckinHub.Android.Ui;
using Orientation = Android.Widget.Orientation;

namespace CheckinHub.Android;

// 设置页顶部分类导航：只是滚动锚点，不引入第二套设置状态，复用当前页缓存视图。
public partial class MainActivity
{
    private View BuildSettingsQuickNav(params (string Label, int Icon, View Target)[] items)
    {
        var scroller = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
        var rail = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        rail.SetGravity(GravityFlags.CenterVertical);
        var chips = new List<LinearLayout>();
        var icons = new List<ImageView>();
        var labels = new List<TextView>();

        void Select(int selectedIndex)
        {
            for (var i = 0; i < chips.Count; i++)
            {
                var active = i == selectedIndex;
                var chip = chips[i];
                // 参考的分段胶囊：当前锚点深青实心白字，其余为暖纸描边；点击后立即在同一帧切换。
                chip.Background = UiKit.Ripple(active
                    ? UiKit.Gradient(Palette.PrimaryStart, Palette.PrimaryEnd, 999, Palette.Alpha(Color.White, 0.12f), 1)
                    : UiKit.RoundRect(Palette.InputBg, 999, Palette.LineTint(48), 1), Palette.InkAlpha(18), 999);
                icons[i].SetColorFilter(active ? Palette.AccentInk : Palette.Accent2, PorterDuff.Mode.SrcIn);
                labels[i].SetTextColor(active ? Palette.AccentInk : Palette.Text2);
                labels[i].PaintFlags = active ? (labels[i].PaintFlags | PaintFlags.FakeBoldText) : (labels[i].PaintFlags & ~PaintFlags.FakeBoldText);
                chip.ContentDescription = itemLabel(i) + (active ? "，当前分类" : "，滚动到此分类");
            }
        }
        string itemLabel(int i) => items[i].Label;

        for (var index = 0; index < items.Length; index++)
        {
            var item = items[index];
            var chip = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            chip.SetGravity(GravityFlags.CenterVertical);
            chip.SetPadding(UiKit.Dp(10), 0, UiKit.Dp(12), 0);
            chip.SetMinimumHeight(UiKit.Dp(38));
            chip.Background = UiKit.Ripple(UiKit.RoundRect(Palette.InputBg, 999, Palette.LineTint(44), 1), Palette.InkAlpha(18), 999);
            chip.Clickable = true;
            chip.Focusable = true;
            var glyph = UiKit.Icon(this, item.Icon, 15, Palette.Accent2);
            chip.AddView(glyph, new LinearLayout.LayoutParams(UiKit.Dp(15), UiKit.Dp(15)) { RightMargin = UiKit.Dp(5) });
            var caption = UiKit.Text(this, item.Label, 11.5f, Palette.Text2, bold: true);
            chip.AddView(caption);
            var target = item.Target;
            var targetIndex = index;
            chip.Click += (_, _) =>
            {
                UiKit.Haptic(chip);
                Select(targetIndex);
                JumpToSettingsGroup(target);
            };
            var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, UiKit.Dp(38));
            if (rail.ChildCount > 0) lp.LeftMargin = UiKit.Dp(6);
            rail.AddView(chip, lp);
            chips.Add(chip);
            icons.Add(glyph);
            labels.Add(caption);
        }
        if (chips.Count > 0)
            Select(0);
        scroller.AddView(rail, new HorizontalScrollView.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        return scroller;
    }

    private void JumpToSettingsGroup(View target)
    {
        var scroll = _pageScroll;
        if (scroll == null) return;
        scroll.Post(() =>
        {
            if (!ReferenceEquals(_pageScroll, scroll)) return;
            var content = scroll.GetChildAt(0);
            if (content == null || !ReferenceEquals(target.Parent, content)) return;
            var max = Math.Max(0, content.MeasuredHeight - scroll.Height);
            var y = Math.Clamp(target.Top - UiKit.Dp(8), 0, max);
            if (_motionEnabled && UiKit.MotionEnabled)
                scroll.SmoothScrollTo(0, y);
            else
                scroll.ScrollTo(0, y);
        });
    }
}
