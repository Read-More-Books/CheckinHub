using Android.Content;
using Android.Graphics;
using Android.Text;
using Android.Views;
using Android.Widget;
using Orientation = Android.Widget.Orientation;

namespace CheckinHub.Android.Ui;

/// <summary>
/// 全局信息层级与样式规范（所有页面 / 区块 / 分组 / 弹窗共用同一套）：
///   页面标题 21sp Bold Text
///   弹窗标题 17sp Bold Text
///   区块标题 13sp Bold Text + 图标底色
///   分组标题 13.5sp Bold Text + 图标/分组色 + 说明
///   条目标题 14sp SemiBold Text
///   正文/说明 12sp / 11.5sp Text2（保证深浅主题对比度）
///   元信息 10.5sp Text3 + 等宽字体
/// 超长文本统一按“可用宽度 + 单行/两行截断 End”，不通过缩小字号硬塞。
/// </summary>
public static class Hierarchy
{
    public const float PageTitleSize = 21f;
    public const float ModalTitleSize = 17f;
    public const float SectionTitleSize = 14.5f;
    public const float GroupTitleSize = 13.5f;
    public const float ItemTitleSize = 14f;
    public const float BodySize = 12f;
    public const float DescriptionSize = 11.5f;
    public const float MetaSize = 10.5f;

    public static Color Soft(Color color) => Palette.Alpha(color, 0.16f);
    public static Color Border(Color color) => Palette.Alpha(color, 0.36f);

    public static (int Icon, Color Accent, string Subtitle) ThemeForGroup(string title)
    {
        return title switch
        {
            "签到" => (Resource.Drawable.ic_checkin, Palette.Accent, "启动签到、登录校验与完成提示"),
            "刷新" => (Resource.Drawable.ic_refresh, Palette.Sky, "自动刷新时机、后台周期与缓存"),
            "提醒与权限" => (Resource.Drawable.ic_alert_triangle, Palette.Warning, "体力 / 活动提醒、免打扰与系统权限"),
            "外观与动效" => (Resource.Drawable.ic_overview, Palette.Violet, "主题、动效、触感与角色排版"),
            "更新" => (Resource.Drawable.ic_info_circle, Palette.Info, "版本检查、下载方式与浏览器兜底"),
            "数据与安全" => (Resource.Drawable.ic_lock, Palette.Success, "本地数据、凭据与版本信息"),
            _ => (Resource.Drawable.ic_settings, Palette.Accent, string.Empty),
        };
    }

    /// <summary>设置分组标题：图标色块 + 标题 + 一句话说明。</summary>
    public static LinearLayout BuildGroupHeader(
        Context context, string title, string? subtitle, int iconRes, Color accent)
    {
        var header = new LinearLayout(context) { Orientation = Orientation.Horizontal };
        header.SetGravity(GravityFlags.CenterVertical);
        header.SetPadding(UiKit.Dp(14), UiKit.Dp(14), UiKit.Dp(14), UiKit.Dp(11));

        // R13：模块用一条细色标 + 更大的着色图标 + 主标题明确分区，扫一眼就知道自己在哪一组。
        var rail = new View(context);
        rail.SetBackgroundColor(accent);
        header.AddView(rail, new LinearLayout.LayoutParams(UiKit.Dp(3), UiKit.Dp(32)) { RightMargin = UiKit.Dp(10) });

        var box = new FrameLayout(context);
        box.Background = UiKit.RoundRect(Soft(accent), 12, Border(accent), 1);
        var icon = UiKit.Icon(context, iconRes, 26, accent);
        box.AddView(icon, new FrameLayout.LayoutParams(UiKit.Dp(26), UiKit.Dp(26)) { Gravity = GravityFlags.Center });
        header.AddView(box, new LinearLayout.LayoutParams(UiKit.Dp(44), UiKit.Dp(44)));

        var col = new LinearLayout(context) { Orientation = Orientation.Vertical };
        col.SetPadding(UiKit.Dp(11), 0, 0, 0);
        var titleView = UiKit.Text(context, title, 15f, Palette.Text, bold: true);
        titleView.Ellipsize = TextUtils.TruncateAt.End;
        col.AddView(titleView);
        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            var sub = UiKit.Text(context, subtitle!, 12f, Palette.Text2);
            sub.SetLineSpacing(0, 1.35f);
            sub.SetPadding(0, UiKit.Dp(3), 0, 0);
            col.AddView(sub);
        }

        header.AddView(col, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        return header;
    }

    /// <summary>区块标题行：图标色块 + 标题 + 状态标签 + 右侧动作；调用方可继续追加折叠箭头。</summary>
    public static LinearLayout BuildSectionHeaderRow(
        Context context, string title, string? badge, int iconRes, Color accent, params View[] trailing)
    {
        return BuildSectionHeaderRow(context, title, badge, iconRes, accent, out _, trailing);
    }

    /// <summary>可拿到 badge 文本视图的重载，便于增量更新区块标题计数/时间而不重建整行。</summary>
    public static LinearLayout BuildSectionHeaderRow(
        Context context, string title, string? badge, int iconRes, Color accent, out TextView? badgeView,
        params View[] trailing)
    {
        badgeView = null;
        var head = new LinearLayout(context) { Orientation = Orientation.Horizontal };
        head.SetGravity(GravityFlags.CenterVertical);
        head.SetPadding(UiKit.Dp(12), UiKit.Dp(8), UiKit.Dp(8), UiKit.Dp(8));
        head.SetMinimumHeight(UiKit.Dp(58));

        // R19/v3.3.01：统一44dp图标盒。手柄是宽扁轮廓（实际墨迹高度只占视口约六成），
        // 与圆形/方形图标同为28dp时视觉明显偏小；只给这个资源更高的方形绘制尺度，
        // 其他板块仍28dp。38dp手柄轮廓约36dp宽，仍完整落在44dp圆角盒内不裁边。
        var sectionGlyphDp = iconRes == Resource.Drawable.ic_gamepad ? 38 : 28;
        var box = new FrameLayout(context);
        box.Background = UiKit.RoundRect(Soft(accent), 12, Border(accent), 1);
        var icon = UiKit.Icon(context, iconRes, sectionGlyphDp, accent);
        box.AddView(icon, new FrameLayout.LayoutParams(UiKit.Dp(sectionGlyphDp), UiKit.Dp(sectionGlyphDp)) { Gravity = GravityFlags.Center });
        head.AddView(box, new LinearLayout.LayoutParams(UiKit.Dp(44), UiKit.Dp(44)) { RightMargin = UiKit.Dp(10) });

        var titleView = UiKit.Text(context, title, SectionTitleSize, Palette.Text, bold: true);
        titleView.Ellipsize = TextUtils.TruncateAt.End;
        head.AddView(titleView);

        if (!string.IsNullOrWhiteSpace(badge))
        {
            var pill = UiKit.Text(context, badge!, 9.5f, Palette.Text2, mono: true);
            pill.SetPadding(UiKit.Dp(7), UiKit.Dp(1), UiKit.Dp(7), UiKit.Dp(1));
            pill.Background = UiKit.RoundRect(Palette.InkAlpha(13), 999, Palette.LineStrong, 1);
            head.AddView(pill, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
            {
                LeftMargin = UiKit.Dp(7),
            });
            badgeView = pill;
        }

        head.AddView(new View(context), new LinearLayout.LayoutParams(0, 1, 1f));
        foreach (var view in trailing)
        {
            if (view.LayoutParameters is LinearLayout.LayoutParams existing)
            {
                existing.LeftMargin = Math.Max(existing.LeftMargin, UiKit.Dp(4));
                head.AddView(view, existing);
            }
            else
            {
                head.AddView(view, new LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
                {
                    LeftMargin = UiKit.Dp(4),
                });
            }
        }

        return head;
    }

    /// <summary>单行截断：按可用宽度省略末尾；不缩字号。</summary>
    public static TextView Truncate(TextView view, int maxLines = 1)
    {
        view.Ellipsize = TextUtils.TruncateAt.End;
        view.SetSingleLine(maxLines <= 1);
        if (maxLines > 1)
        {
            view.SetMaxLines(maxLines);
        }
        return view;
    }
}
