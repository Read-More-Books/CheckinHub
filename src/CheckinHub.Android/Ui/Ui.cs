using Android.Animation;
using Android.Content;
using Android.Content.Res;
using Android.Graphics;
using Android.OS;
using Android.Graphics.Drawables;
using Android.Graphics.Drawables.Shapes;
using Android.Util;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;
using CheckinHub.Core.Models;
using Color = Android.Graphics.Color;
using Orientation = Android.Widget.Orientation;
using Path = Android.Graphics.Path;

namespace CheckinHub.Android.Ui;

/// <summary>青笺苔墨 / Mossletter 语义色板。浅色为暖米纸、深青墨与低饱和植物色；深色保留夜间森林底。</summary>
public static class Palette
{
    public static bool IsLight { get; private set; }

    /// <summary>v3.3 用户可调的板块不透明度（0 全透，1 不透明）。只作用于大块承载面、侧栏与日签底板；文字、输入与按钮保持可读。</summary>
    public static float PanelOpacity { get; private set; } = 1f;
    /// <summary>自定义背景上的主题柔和罩色；0 显示原图，越高越接近当前主题底纸/夜色。</summary>
    public static int BackdropSoftnessPercent { get; private set; } = 28;

    public static void SetTheme(bool light) => IsLight = light;

    public static void SetAppearance(int panelOpacityPercent, int backdropSoftnessPercent)
    {
        PanelOpacity = Math.Clamp(panelOpacityPercent, 0, 100) / 100f;
        BackdropSoftnessPercent = Math.Clamp(backdropSoftnessPercent, 0, 85);
    }

    private static Color WithPanelOpacity(Color color)
        => IsLight ? Color.Argb((int)Math.Round(color.A * PanelOpacity), color.R, color.G, color.B) : Color.Argb((int)Math.Round(color.A * PanelOpacity), color.R, color.G, color.B);

    private static Color Pick(string dark, string light) => Color.ParseColor(IsLight ? light : dark);

    public static Color Bg => Pick("#0B1715", "#F4EFE4");
    public static Color Bg2 => Pick("#0F211D", "#EDE7D8");
    public static Color Bg3 => Pick("#142C26", "#E4EBDD");
    public static Color Surface => Pick("#12241F", "#FFFDF8");
    public static Color Surface2 => Pick("#193029", "#F5F0E3");
    public static Color Surface3 => Pick("#203B32", "#E6EEE5");
    /// <summary>只给大卡片/侧栏/底板使用的可选透明表面；原始 Surface 仍供小控件与文字对比色使用。</summary>
    public static Color SurfaceGlass => Alpha(Surface, PanelOpacity);
    public static Color Surface2Glass => Alpha(Surface2, PanelOpacity);
    public static Color Line => IsLight ? Color.Argb(29, 45, 88, 74) : Color.Argb(34, 151, 203, 177);
    public static Color LineStrong => IsLight ? Color.Argb(48, 45, 88, 74) : Color.Argb(69, 151, 203, 177);
    public static Color LineBright => IsLight ? Color.Argb(92, 16, 111, 100) : Color.Argb(126, 119, 221, 197);
    public static Color BorderStrong => Pick("#66877C", "#789587");
    public static Color Text => Pick("#F1F5ED", "#1E302B");
    public static Color Text2 => Pick("#B8C9BE", "#405C54");
    public static Color Text3 => Pick("#9AAFA7", "#4F6A61");
    public static Color Text4 => Pick("#859E95", "#586F67");
    public static Color Accent => Pick("#82DCC8", "#0E6F65");
    public static Color Accent2 => Pick("#A1E9D8", "#178679");
    public static Color Accent3 => Pick("#54C5B0", "#0A5D54");
    public static Color AccentInk => Pick("#0A211C", "#FFFFFF");
    public static Color AccentSoft => IsLight ? Color.Argb(30, 14, 111, 101) : Color.Argb(32, 130, 220, 200);
    public static Color Sky => Pick("#8DCBDD", "#366E85");
    public static Color Violet => Pick("#B9B0E6", "#665894");
    public static Color Amber => Pick("#E7C783", "#8C5E1A");
    public static Color Coral => Pick("#F0A69D", "#A25258");
    /// <summary>四游戏书签的第四枚胭脂粉：仅示意卡面，不代替任何官方游戏图标。</summary>
    public static Color SageRose => Pick("#E6B1B9", "#9D5364");
    public static Color Success => Pick("#83DAB7", "#176D50");
    public static Color SuccessSoft => IsLight ? Color.Argb(26, 23, 109, 80) : Color.Argb(31, 131, 218, 183);
    public static Color Info => Pick("#8DCBDD", "#2A6D86");
    public static Color InfoSoft => IsLight ? Color.Argb(26, 42, 109, 134) : Color.Argb(31, 141, 203, 221);
    public static Color Warning => Pick("#EFD08D", "#94621C");
    public static Color WarningSoft => IsLight ? Color.Argb(30, 176, 119, 35) : Color.Argb(31, 239, 208, 141);
    public static Color Danger => Pick("#F39F99", "#A3453F");
    public static Color DangerSoft => IsLight ? Color.Argb(27, 163, 69, 63) : Color.Argb(31, 243, 159, 153);
    /// <summary>纸面上烘暖的叶脉金，只用于植物水印，不承担交互状态语义。</summary>
    public static Color WarmLeaf => Pick("#D9B76D", "#C6A35D");

    public static Color PanelStart => WithPanelOpacity(IsLight ? Color.Argb(248, 255, 253, 246) : Color.Argb(230, 18, 36, 31));
    public static Color PanelEnd => WithPanelOpacity(IsLight ? Color.Argb(248, 252, 247, 235) : Color.Argb(232, 12, 27, 24));
    public static Color CardStart => WithPanelOpacity(IsLight ? Color.Argb(250, 255, 253, 248) : Color.Argb(213, 18, 36, 31));
    public static Color CardEnd => WithPanelOpacity(IsLight ? Color.Argb(250, 249, 244, 231) : Color.Argb(222, 12, 27, 24));
    public static Color ModalStart => Pick("#18332B", "#FFFDF8");
    public static Color ModalEnd => Pick("#0D1D19", "#F8F3E8");
    public static Color ModalBorder => IsLight ? Color.Argb(78, 14, 111, 101) : Color.Argb(107, 130, 220, 200);
    public static Color InputBg => IsLight ? Color.Argb(220, 255, 252, 243) : Color.Argb(185, 6, 18, 15);
    public static Color InputBgStrong => IsLight ? Color.Argb(240, 255, 253, 248) : Color.Argb(208, 6, 18, 15);
    public static Color CodeBg => IsLight ? Color.Argb(230, 237, 240, 228) : Color.Argb(140, 5, 13, 12);
    public static Color OverlayDim => IsLight ? Color.Argb(107, 24, 39, 34) : Color.Argb(179, 3, 8, 8);
    public static Color ButtonSecondaryBg => IsLight ? Color.Argb(238, 255, 252, 243) : Color.Argb(189, 24, 45, 38);
    public static Color ToastStart => IsLight ? Color.Argb(248, 255, 253, 246) : Color.Argb(242, 23, 44, 37);
    public static Color ToastEnd => IsLight ? Color.Argb(248, 245, 240, 226) : Color.Argb(242, 12, 27, 23);
    public static Color NavActiveText => Pick("#F4FFF9", "#FFFFFF");
    public static Color StatusBarBg => IsLight ? Color.Argb(170, 244, 239, 228) : Color.Argb(150, 8, 19, 16);
    public static Color PrimaryStart => Pick("#56D5BE", "#1B7D71");
    public static Color PrimaryMid => Pick("#32BCA7", "#0E6F65");
    public static Color PrimaryEnd => Pick("#2BB09D", "#0A5C54");
    public static Color DangerStart => Pick("#E99590", "#B4554F");
    public static Color DangerEnd => Pick("#C86A65", "#94423E");
    public static Color AccentGradientStart => Pick("#D7F7EC", "#D9F2E8");
    public static Color AccentGradientMid => Pick("#89DDCB", "#78CDB9");
    public static Color AccentGradientEnd => Pick("#36AF9B", "#258C7D");
    public static Color OnAccent => AccentInk;
    public static Color OnDanger => IsLight ? Color.White : Color.ParseColor("#2B0909");
    public static Color AuroraBase0 => Pick("#0B1715", "#F8F3E8");
    public static Color AuroraBase1 => Pick("#081310", "#F1ECDF");
    public static Color AuroraBase2 => Pick("#0B1916", "#F5F0E4");
    public static Color AuroraBlobTeal => IsLight ? Color.Argb(40, 105, 186, 162) : Color.Argb(32, 95, 190, 167);
    public static Color AuroraBlobSky => IsLight ? Color.Argb(30, 138, 181, 187) : Color.Argb(24, 108, 180, 195);
    public static Color AuroraBlobAmber => IsLight ? Color.Argb(44, 225, 181, 110) : Color.Argb(19, 225, 181, 105);
    public static Color AuroraStar => IsLight ? Color.Argb(64, 30, 110, 96) : Color.Argb(255, 205, 240, 232);
    public static Color PulseCardStart => WithPanelOpacity(IsLight ? Color.Argb(249, 255, 253, 246) : Color.Argb(228, 20, 40, 34));
    public static Color PulseCardEnd => WithPanelOpacity(IsLight ? Color.Argb(250, 248, 243, 228) : Color.Argb(232, 12, 28, 23));
    public static Color Scrim => IsLight ? Color.Argb(107, 24, 39, 34) : Color.Argb(163, 3, 8, 8);
    public static Color Skeleton => Pick("#152A24", "#E8E4D5");
    public static Color SkeletonHi => Pick("#203C32", "#F7F3E9");
    public static Color DockBg => IsLight ? Color.Argb(0, 244, 239, 228) : Color.Argb(0, 8, 19, 16);
    public static Color NavSelectedBg => AccentSoft;

    public static Color Alpha(Color color, float alpha)
        => Color.Argb((int)Math.Round(Math.Clamp(alpha, 0f, 1f) * 255), color.R, color.G, color.B);

    public static Color InkAlpha(int alpha) => IsLight ? Color.Argb(alpha, 44, 55, 45) : Color.Argb(alpha, 242, 248, 236);
    public static Color LineTint(int alpha) => IsLight ? Color.Argb(alpha, 45, 88, 74) : Color.Argb(alpha, 151, 203, 177);
    public static Color AccentTint(int alpha) => IsLight ? Color.Argb(alpha, 14, 111, 101) : Color.Argb(alpha, 130, 220, 200);
    public static Color CommunityColor(Community community) => IsLight
        ? community switch
        {
            Community.MiHoYo => Color.ParseColor("#176FA9"),
            Community.Kuro => Color.ParseColor("#5B43B0"),
            Community.Skland => Color.ParseColor("#8C5C08"),
            Community.Netease => Color.ParseColor("#A93B32"),
            _ => Text3,
        }
        : community switch
        {
            Community.MiHoYo => Color.ParseColor("#63C8FF"),
            Community.Kuro => Color.ParseColor("#B39BFF"),
            Community.Skland => Color.ParseColor("#F5C76A"),
            Community.Netease => Color.ParseColor("#FF8A7A"),
            _ => Text3,
        };

    public static Color CommunitySoft(Community community) => IsLight
        ? community switch
        {
            Community.MiHoYo => Color.ParseColor("#E4F1FA"),
            Community.Kuro => Color.ParseColor("#EFEAFA"),
            Community.Skland => Color.ParseColor("#FBF2DE"),
            Community.Netease => Color.ParseColor("#FBE7E5"),
            _ => Surface2,
        }
        : community switch
        {
            Community.MiHoYo => Color.ParseColor("#112A37"),
            Community.Kuro => Color.ParseColor("#211D3A"),
            Community.Skland => Color.ParseColor("#332912"),
            Community.Netease => Color.ParseColor("#351C1B"),
            _ => Surface2,
        };
}

public enum ButtonKind
{
    Primary,
    Secondary,
    Ghost,
    Danger,
    DangerFilled,
}

/// <summary>通用绘制与视图工厂。</summary>
public static class UiKit
{
    public static float Density { get; private set; } = 2f;
    public static float ScaledDensity { get; private set; } = 2f;
    public static bool HapticsEnabled { get; set; } = true;
    public static bool MotionEnabled { get; set; } = true;
    /// <summary>由 MainActivity 依据用户设置、系统动画倍率、低内存、省电模式解析后的唯一预算档位。</summary>
    public static MotionPolicy MotionMode { get; set; } = MotionPolicy.Full;

    /// <summary>低内存设备标记（ActivityManager.IsLowRamDevice）：关闭非必要的装饰动画与进度条过渡。</summary>
    public static bool LowEndDevice { get; set; }

    public enum HapticKind
    {
        Light,
        Success,
        Error,
    }

    /// <summary>轻量触感反馈：由设置项与减弱动效独立控制。</summary>
    public static void Haptic(View? view, HapticKind kind = HapticKind.Light)
    {
        if (!HapticsEnabled || view == null)
            return;
        try
        {
            FeedbackConstants constant;
            if (Build.VERSION.SdkInt >= BuildVersionCodes.R)
            {
                constant = kind switch
                {
                    HapticKind.Success => (FeedbackConstants)16,
                    HapticKind.Error => (FeedbackConstants)17,
                    _ => (FeedbackConstants)1,
                };
            }
            else
            {
                constant = kind == HapticKind.Success ? (FeedbackConstants)0 : (FeedbackConstants)1;
            }

            view.PerformHapticFeedback(constant);
        }
        catch
        {
            // 部分设备无马达时忽略
        }
    }

    /// <summary>
    /// Motion v3 入场：节奏取自 MotionSpec（200ms / 8dp / 0.985 / 步距 36ms，最多编排 4 项）。
    /// stagger=false 用于实时刷新：同一位置只做一次短淡入，不重新逐项排队。安全代次由 AnimatorUtil 持有。
    /// </summary>
    public static void StaggerIn(View view, int index, bool motion, int baseDelayMs = 0)
    {
        if (view == null) return;
        AnimatorUtil.PlayEntrance(view, !motion
            ? new EnterPlan(0, 0, 0f, 1f)
            : MotionSpec.EnterPlanFor(UiKit.MotionMode, index, stagger: true));
    }

    public static void Init(Context context)
    {
        var metrics = context.Resources?.DisplayMetrics;
        if (metrics != null)
        {
            Density = metrics.Density;
            ScaledDensity = metrics.ScaledDensity;
        }
    }

    public static int Dp(float value) => (int)Math.Round(value * Density);
    public static float Dpf(float value) => value * Density;

    public static Typeface Sans(bool bold = false)
        => Typeface.Create("sans-serif", bold ? TypefaceStyle.Bold : TypefaceStyle.Normal)!;

    /// <summary>页面大标题与日签数字使用衬线字形，给纸面阅读一点书卷气；系统无衬线回退时仍保持可读。</summary>
    public static Typeface Serif(bool bold = true)
        => Typeface.Create("serif", bold ? TypefaceStyle.Bold : TypefaceStyle.Normal)!;

    public static Typeface Mono(bool bold = false)
        => Typeface.Create("monospace", bold ? TypefaceStyle.Bold : TypefaceStyle.Normal)!;

    public static GradientDrawable RoundRect(Color fill, float radiusDp, Color? stroke = null, float strokeDp = 1f)
    {
        var drawable = new GradientDrawable();
        drawable.SetCornerRadius(Dpf(radiusDp));
        drawable.SetColor(fill);
        if (stroke.HasValue)
            drawable.SetStroke(Math.Max(1, Dp(strokeDp)), stroke.Value);
        return drawable;
    }

    public static GradientDrawable Gradient(Color start, Color end, float radiusDp, Color? stroke = null, float strokeDp = 1f)
    {
        var drawable = new GradientDrawable(GradientDrawable.Orientation.TlBr, new[] { start.ToArgb(), end.ToArgb() });
        drawable.SetCornerRadius(Dpf(radiusDp));
        if (stroke.HasValue)
            drawable.SetStroke(Math.Max(1, Dp(strokeDp)), stroke.Value);
        return drawable;
    }

    public static GradientDrawable Gradient3(Color start, Color mid, Color end, float radiusDp, Color? stroke = null, float strokeDp = 1f)
    {
        var drawable = new GradientDrawable(GradientDrawable.Orientation.LeftRight, new[] { start.ToArgb(), mid.ToArgb(), end.ToArgb() });
        drawable.SetCornerRadius(Dpf(radiusDp));
        if (stroke.HasValue)
            drawable.SetStroke(Math.Max(1, Dp(strokeDp)), stroke.Value);
        return drawable;
    }

    public static Drawable Ripple(Drawable content, Color rippleColor, float radiusDp)
    {
        var mask = new GradientDrawable();
        mask.SetCornerRadius(Dpf(radiusDp));
        mask.SetColor(Color.White);
        return new RippleDrawable(ColorStateList.ValueOf(rippleColor), content, mask);
    }

    public static Drawable PanelBackground()
    {
        return RoundRect(Palette.SurfaceGlass, 18, Palette.LineTint(Palette.IsLight ? 33 : 38), 1.1f);
    }

    public static Drawable CardBackground()
    {
        return RoundRect(Palette.SurfaceGlass, 16, Palette.LineTint(Palette.IsLight ? 33 : 38), 1.1f);
    }

    public static TextView Text(Context context, string text, float sizeSp, Color color, bool bold = false, bool mono = false)
    {
        var view = new TextView(context)
        {
            Text = text,
            TextSize = sizeSp,
        };
        view.SetTextColor(color);
        view.Typeface = mono ? Mono(bold) : Sans(bold);
        view.SetIncludeFontPadding(false);
        return view;
    }

    public static ImageView Icon(Context context, int resId, float sizeDp, Color tint)
    {
        var view = new ImageView(context);
        view.SetImageResource(resId);
        view.SetColorFilter(tint, PorterDuff.Mode.SrcIn);
        view.LayoutParameters = new LinearLayout.LayoutParams(Dp(sizeDp), Dp(sizeDp));
        return view;
    }

    public static LinearLayout.LayoutParams Lp(int width, int height, float weight = 0, GravityFlags gravity = GravityFlags.NoGravity)
    {
        var lp = new LinearLayout.LayoutParams(width, height, weight);
        lp.Gravity = gravity;
        return lp;
    }

    public static LinearLayout.LayoutParams MatchWidth(int marginDp = 0)
    {
        var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        if (marginDp > 0)
            lp.SetMargins(Dp(marginDp), 0, Dp(marginDp), 0);
        return lp;
    }

    public static LinearLayout Layout(Context context, Orientation orientation = Orientation.Horizontal)
    {
        var layout = new LinearLayout(context) { Orientation = orientation };
        return layout;
    }

    public static View Divider(Context context, Color? color = null)
    {
        var view = new View(context);
        view.SetBackgroundColor(color ?? Palette.LineTint(24));
        view.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Math.Max(1, Dp(1)));
        return view;
    }

    public static View Spacer(Context context, int heightDp, int widthDp = 0)
    {
        var view = new View(context);
        if (widthDp > 0)
            view.LayoutParameters = new LinearLayout.LayoutParams(Dp(widthDp), Dp(heightDp));
        else
            view.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(heightDp));
        return view;
    }

    public static void SetMargins(View view, int left, int top, int right, int bottom)
    {
        if (view.LayoutParameters is ViewGroup.MarginLayoutParams lp)
        {
            lp.SetMargins(Dp(left), Dp(top), Dp(right), Dp(bottom));
            view.LayoutParameters = lp;
        }
    }

    public static LinearLayout GlassPanel(Context context, int paddingDp = 0)
    {
        var panel = new LinearLayout(context) { Orientation = Orientation.Vertical };
        panel.Background = PanelBackground();
        panel.SetPadding(Dp(paddingDp), Dp(paddingDp), Dp(paddingDp), Dp(paddingDp));
        panel.ClipToOutline = false;
        // 极轻的纸片投影只负责把卡片从纸面上托起；深色模式保持纯色平面，避免无意义的功耗。
        if (Palette.IsLight) panel.Elevation = Dpf(1.2f);
        return panel;
    }

    public static int DpToPxResource(Context context, int resId)
        => context.Resources?.GetDimensionPixelSize(resId) ?? 0;

    public static void HideSoftKeyboard(Activity? activity)
    {
        if (activity?.CurrentFocus == null)
            return;
        var input = activity.GetSystemService(Context.InputMethodService) as InputMethodManager;
        input?.HideSoftInputFromWindow(activity.CurrentFocus.WindowToken, 0);
    }
}

public sealed class AuroraButton : LinearLayout
{
    private readonly ImageView _icon;
    private readonly SpinnerView _spinner;
    private readonly TextView _label;
    private readonly ButtonKind _kind;
    private readonly bool _small;
    private bool _isLoading;
    private string _idleText;
    private bool _enabledBeforeLoading = true;
    private bool _iconOnly;

    public AuroraButton(Context context, string text, int iconRes, ButtonKind kind = ButtonKind.Secondary, bool small = false)
        : base(context)
    {
        _kind = kind;
        _small = small;
        _idleText = text;
        Orientation = Orientation.Horizontal;
        SetGravity(GravityFlags.Center);
        Clickable = true;
        Focusable = true;
        SetPadding(UiKit.Dp(small ? 10 : 14), 0, UiKit.Dp(small ? 10 : 14), 0);
        LayoutParameters = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, UiKit.Dp(small ? 36 : 44));

        var iconSize = small ? 14f : 16f;
        _icon = UiKit.Icon(context, iconRes, iconSize, GetIconColor(kind, true));
        _icon.Visibility = iconRes == 0 ? ViewStates.Gone : ViewStates.Visible;
        AddView(_icon);

        _spinner = new SpinnerView(context)
        {
            Visibility = ViewStates.Gone,
        };
        _spinner.LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(iconSize), UiKit.Dp(iconSize));
        _spinner.SetColor(kind is ButtonKind.Primary or ButtonKind.DangerFilled ? Palette.AccentInk : Palette.Accent);
        AddView(_spinner);

        _label = UiKit.Text(context, text, small ? 11.5f : 13f, GetTextColor(kind, true), bold: true);
        _label.SetPadding(UiKit.Dp(iconRes == 0 ? 0 : 6), 0, 0, 0);
        AddView(_label);

        Click += (_, _) => UiKit.Haptic(this);
        RefreshVisual();
    }

    public override bool DispatchTouchEvent(MotionEvent? e)
    {
        if (e != null && Enabled && AnimatorUtil.FullMotion)
        {
            switch (e.ActionMasked)
            {
                case MotionEventActions.Down:
                    AnimatorUtil.CancelView(this);
                    Animate()?.ScaleX(MotionSpec.PressScale).ScaleY(MotionSpec.PressScale).SetDuration(MotionSpec.PressInMs)
                        .SetInterpolator(AnimatorUtil.StandardInterp).Start();
                    break;
                case MotionEventActions.Up:
                case MotionEventActions.Cancel:
                    AnimatorUtil.CancelView(this);
                    Animate()?.ScaleX(1f).ScaleY(1f).SetDuration(MotionSpec.PressOutMsFor(UiKit.MotionMode))
                        .SetInterpolator(AnimatorUtil.StandardInterp).Start();
                    break;
            }
        }
        else if (e != null && e.ActionMasked is MotionEventActions.Up or MotionEventActions.Cancel)
        {
            ScaleX = 1f;
            ScaleY = 1f;
        }

        return base.DispatchTouchEvent(e);
    }

    protected override void OnDetachedFromWindow()
    {
        AnimatorUtil.CancelView(this);
        ScaleX = 1f;
        ScaleY = 1f;
        base.OnDetachedFromWindow();
    }

    public string Text
    {
        get => _label.Text ?? string.Empty;
        set => _label.Text = value;
    }

    /// <summary>更新非加载态文案（如「全部签到 / 重新签到」），不影响当前加载状态。</summary>
    public void SetIdleText(string text)
    {
        _idleText = text;
        if (!_isLoading)
            _label.Text = text;
    }

    /// <summary>手机窄页头里的辅助动作只保留 44dp 圆形图标；内容描述仍完整，主按钮不使用此模式。</summary>
    public void SetIconOnly(bool iconOnly, string? description = null)
    {
        _iconOnly = iconOnly;
        _label.Visibility = iconOnly ? ViewStates.Gone : ViewStates.Visible;
        _label.SetPadding(UiKit.Dp(iconOnly || _icon.Drawable == null ? 0 : 6), 0, 0, 0);
        SetPadding(UiKit.Dp(iconOnly ? 12 : _small ? 10 : 14), 0, UiKit.Dp(iconOnly ? 12 : _small ? 10 : 14), 0);
        if (iconOnly)
        {
            LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(44), UiKit.Dp(44));
            ContentDescription = description ?? _idleText;
        }
        RefreshVisual();
    }

    public bool IconOnly => _iconOnly;

    public void SetIcon(int resId)
    {
        if (resId == 0)
        {
            _icon.Visibility = ViewStates.Gone;
            return;
        }

        _icon.SetImageResource(resId);
        _icon.SetColorFilter(GetIconColor(_kind, Enabled), PorterDuff.Mode.SrcIn);
        if (!_isLoading)
            _icon.Visibility = ViewStates.Visible;
    }

    public void SetLoading(bool loading, string? loadingText = null)
    {
        var targetText = loading ? loadingText ?? "处理中…" : _idleText;
        // 按钮宽度预留：切换图标/文案时不改变宽度、不跳动。
        try
        {
            var paint = _label.Paint;
            if (paint != null)
            {
                var textW = Math.Max(paint.MeasureText(_idleText), paint.MeasureText(targetText));
                var reserve = (int)Math.Ceiling(textW + PaddingLeft + PaddingRight
                                                + UiKit.Dpf(_small ? 14f : 16f) + UiKit.Dpf(6f));
                SetMinimumWidth(Math.Max(MinimumWidth, Math.Max(Width, reserve)));
            }
        }
        catch
        {
            if (Width > 0)
                SetMinimumWidth(Math.Max(MinimumWidth, Width));
        }

        _isLoading = loading;
        _spinner.Visibility = loading ? ViewStates.Visible : ViewStates.Gone;
        _icon.Visibility = loading || _icon.Drawable == null ? ViewStates.Gone : ViewStates.Visible;
        _label.Text = targetText;
        if (loading && AnimatorUtil.FullMotion)
            AnimatorUtil.FadeIn(_spinner, 140, 0f, 100);
        else
        {
            _spinner.Alpha = 1f;
            _spinner.TranslationY = 0f;
        }

        base.Enabled = loading ? false : _enabledBeforeLoading;
        RefreshVisual();
    }

    public new bool Enabled
    {
        get => base.Enabled;
        set
        {
            if (!_isLoading)
                _enabledBeforeLoading = value;
            base.Enabled = value;
            RefreshVisual();
        }
    }

    private void RefreshVisual()
    {
        var enabled = base.Enabled;
        var active = enabled || _isLoading;
        Drawable content;
        Color ripple;
        var radius = _iconOnly ? 22 : _small ? 12 : 14;
        switch (_kind)
        {
            case ButtonKind.Primary:
                if (active)
                {
                    content = UiKit.Gradient(Palette.PrimaryStart, Palette.PrimaryEnd,
                        radius, Palette.Alpha(Color.White, 0.14f), 1);
                    ripple = Palette.Alpha(Palette.AccentInk, 0.22f);
                }
                else
                {
                    content = UiKit.RoundRect(Palette.InkAlpha(15), radius, Palette.Line, 1);
                    ripple = Palette.InkAlpha(30);
                }

                break;
            case ButtonKind.Secondary:
                content = UiKit.RoundRect(Palette.ButtonSecondaryBg, radius, Palette.LineTint(86), 1.1f);
                ripple = Palette.InkAlpha(40);
                break;
            case ButtonKind.Ghost:
                content = UiKit.RoundRect(Color.Transparent, radius);
                ripple = Palette.InkAlpha(26);
                break;
            case ButtonKind.Danger:
                content = UiKit.RoundRect(Color.Transparent, radius);
                ripple = Palette.DangerSoft;
                break;
            default:
                if (active)
                {
                    content = UiKit.Gradient(Palette.DangerStart, Palette.DangerEnd, radius,
                        Palette.Alpha(Color.White, 0.2f), 1);
                    ripple = Palette.InkAlpha(50);
                }
                else
                {
                    content = UiKit.RoundRect(Palette.InkAlpha(15), radius, Palette.Line, 1);
                    ripple = Palette.InkAlpha(30);
                }

                break;
        }

        Background = UiKit.Ripple(content, ripple, radius);
        _label.SetTextColor(GetTextColor(_kind, active));
        _icon.SetColorFilter(GetIconColor(_kind, active), PorterDuff.Mode.SrcIn);
        _spinner.SetColor(_kind is ButtonKind.Primary or ButtonKind.DangerFilled ? Palette.AccentInk : Palette.Accent);
        Alpha = 1f;
    }

    private static Color GetTextColor(ButtonKind kind, bool enabled)
    {
        if (!enabled)
            return Palette.Text3;
        return kind switch
        {
            ButtonKind.Primary => Palette.AccentInk,
            ButtonKind.DangerFilled => Palette.OnDanger,
            ButtonKind.Ghost => Palette.Text2,
            ButtonKind.Danger => Palette.Danger,
            _ => Palette.Text,
        };
    }

    private static Color GetIconColor(ButtonKind kind, bool enabled)
    {
        if (!enabled)
            return Palette.Text3;
        return kind switch
        {
            ButtonKind.Primary => Palette.AccentInk,
            ButtonKind.DangerFilled => Palette.OnDanger,
            ButtonKind.Ghost => Palette.Text2,
            ButtonKind.Danger => Palette.Danger,
            _ => Palette.Text2,
        };
    }

}

public sealed class SpinnerView : View
{
    private readonly Paint _paint = new(PaintFlags.AntiAlias);
    private readonly RectF _rect = new();
    private Color _color = Palette.Accent;
    private float _angle;
    private ValueAnimator? _animator;
    private bool _windowVisible = true;
    private readonly MotionOwner _owner = new();

    public SpinnerView(Context context) : base(context)
    {
        _paint.SetStyle(Paint.Style.Stroke);
        _paint.StrokeCap = Paint.Cap.Round;
    }

    public void SetColor(Color color)
    {
        _color = color;
        Invalidate();
    }

    protected override void OnAttachedToWindow()
    {
        base.OnAttachedToWindow();
        if (AnimatorUtil.FullMotion && _windowVisible)
            Start();
        else
            Invalidate();
    }

    protected override void OnWindowVisibilityChanged(ViewStates visibility)
    {
        base.OnWindowVisibilityChanged(visibility);
        _windowVisible = visibility == ViewStates.Visible;
        if (!_windowVisible)
            AnimatorUtil.CancelAndDispose(ref _animator);
        else if (AnimatorUtil.FullMotion)
            Start();
        Invalidate();
    }

    protected override void OnDetachedFromWindow()
    {
        AnimatorUtil.CancelAndDispose(ref _animator);
        base.OnDetachedFromWindow();
    }

    private void Start()
    {
        if (_animator != null || !AnimatorUtil.FullMotion)
            return;
        var animator = ValueAnimator.OfFloat(0, 360);
        animator.SetDuration(780);
        animator.SetInterpolator(new global::Android.Views.Animations.LinearInterpolator());
        animator.RepeatCount = ValueAnimator.Infinite;
        var generation = _owner.Next();
        animator.Update += (_, e) =>
        {
            if (!ReferenceEquals(_animator, animator) || _owner.Generation != generation || !IsAttachedToWindow)
                return;
            _angle = (float)(e.Animation?.AnimatedValue ?? 0f);
            Invalidate();
        };
        _animator = animator;
        if (!AnimatorUtil.Start(animator, _owner, generation))
            _animator = null;
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        var size = Math.Min(Width, Height);
        if (size <= 0)
            return;
        var stroke = Math.Max(UiKit.Dpf(1.6f), size * 0.14f);
        _rect.Set(stroke, stroke, size - stroke, size - stroke);
        _paint.StrokeWidth = stroke;
        _paint.Color = Palette.Alpha(_color, 0.25f);
        canvas.DrawArc(_rect, 0, 360, false, _paint);
        var animate = AnimatorUtil.FullMotion;
        _paint.Color = animate ? _color : Palette.Alpha(_color, 0.55f);
        canvas.Save();
        if (animate)
            canvas.Rotate(_angle, size / 2f, size / 2f);
        canvas.DrawArc(_rect, -90, 100, false, _paint);
        canvas.Restore();
    }
}

/// <summary>自绘复选框：18dp 可见方块 + 40dp 触控热区，选中渐变发光 + 回弹。</summary>
public sealed class CheckBoxView : View
{
    private bool _checked;
    private bool _partial;
    private float _t;
    private ValueAnimator? _animator;
    private bool _motion = true;
    private readonly MotionOwner _owner = new();

    public CheckBoxView(Context context) : base(context)
    {
        Clickable = true;
        Focusable = true;
        LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(40), UiKit.Dp(40));
        Click += (_, _) => UiKit.Haptic(this);
    }

    public bool Checked => _checked;
    public bool Partial => _partial;

    public void SetState(bool isChecked, bool partial = false, bool animate = false)
    {
        var target = isChecked ? 1f : 0f;
        _checked = isChecked;
        _partial = partial;
        AnimatorUtil.CancelAndDispose(ref _animator);
        var duration = AnimatorUtil.MotionAllowed ? MotionSpec.ControlMs(UiKit.MotionMode) : 0;
        if (!animate || !_motion || duration <= 0 || !IsAttachedToWindow || Math.Abs(_t - target) < 0.001f)
        {
            _t = target;
            Invalidate();
            return;
        }

        var animator = ValueAnimator.OfFloat(_t, target);
        animator.SetDuration(duration);
        animator.SetInterpolator(AnimatorUtil.StandardInterp);
        var generation = _owner.Next();
        animator.Update += (_, e) =>
        {
            if (!ReferenceEquals(_animator, animator) || _owner.Generation != generation || !IsAttachedToWindow)
                return;
            _t = (float)(e.Animation?.AnimatedValue ?? target);
            Invalidate();
        };
        _animator = animator;
        if (!AnimatorUtil.Start(animator, _owner, generation))
        {
            _animator = null;
            _t = target;
            Invalidate();
        }
    }

    public void SetMotion(bool enabled) => _motion = enabled;

    protected override void OnDetachedFromWindow()
    {
        // 与开关一致：离屏/缓存复用打断补间时收束到逻辑状态，不能悬在半选。
        AnimatorUtil.CancelAndDispose(ref _animator);
        _t = _checked ? 1f : 0f;
        Invalidate();
        base.OnDetachedFromWindow();
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        var size = UiKit.Dpf(18f);
        var left = (Width - size) / 2f;
        var top = (Height - size) / 2f;
        var rect = new RectF(left, top, left + size, top + size);
        var radius = UiKit.Dpf(4.5f);

        using var paint = new Paint(PaintFlags.AntiAlias);
        if (_checked || _partial)
        {
            using var gradient = new LinearGradient(left, top, left + size, top + size,
                new[] { Palette.PrimaryStart.ToArgb(), Palette.PrimaryEnd.ToArgb() },
                new[] { 0f, 1f }, Shader.TileMode.Clamp!);
            paint.SetShader(gradient);
            canvas.DrawRoundRect(rect, radius, radius, paint);
            paint.SetShader(null);
            paint.SetStyle(Paint.Style.Stroke);
            paint.StrokeWidth = UiKit.Dpf(1f);
            paint.Color = Palette.Alpha(Color.White, 0.38f);
            canvas.DrawRoundRect(rect, radius, radius, paint);

            paint.SetStyle(Paint.Style.Stroke);
            paint.StrokeWidth = UiKit.Dpf(1.9f);
            paint.StrokeCap = Paint.Cap.Round;
            paint.StrokeJoin = Paint.Join.Round;
            paint.Color = Palette.AccentInk;
            var cx = rect.CenterX();
            var cy = rect.CenterY();
            if (_partial && !_checked)
            {
                canvas.DrawLine(cx - size * 0.24f, cy, cx + size * 0.24f, cy, paint);
            }
            else
            {
                using var path = new Path();
                path.MoveTo(cx - size * 0.27f, cy + size * 0.02f);
                path.LineTo(cx - size * 0.06f, cy + size * 0.22f);
                path.LineTo(cx + size * 0.28f, cy - size * 0.20f);
                canvas.DrawPath(path, paint);
            }
        }
        else
        {
            paint.SetStyle(Paint.Style.Fill);
            paint.Color = Palette.InkAlpha(10);
            canvas.DrawRoundRect(rect, radius, radius, paint);
            paint.SetStyle(Paint.Style.Stroke);
            paint.StrokeWidth = UiKit.Dpf(1.5f);
            paint.Color = Palette.BorderStrong;
            canvas.DrawRoundRect(rect, radius, radius, paint);
        }
    }
}

public sealed class ToggleSwitch : View
{
    private bool _on;
    private float _knobT;
    private ValueAnimator? _animator;
    private bool _motion = true;
    private readonly MotionOwner _owner = new();

    public event EventHandler? Toggled;

    public ToggleSwitch(Context context) : base(context)
    {
        Clickable = true;
        Focusable = true;
        LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(52), UiKit.Dp(40));
        Click += (_, _) =>
        {
            UiKit.Haptic(this);
            SetOn(!_on, true);
            Toggled?.Invoke(this, EventArgs.Empty);
        };
    }

    public bool IsOn => _on;

    public void SetOn(bool value, bool animate = false)
    {
        _on = value;
        AnimatorUtil.CancelAndDispose(ref _animator);
        var target = value ? 1f : 0f;
        var duration = AnimatorUtil.MotionAllowed ? MotionSpec.ControlMs(UiKit.MotionMode) : 0;
        if (!animate || !_motion || duration <= 0 || !IsAttachedToWindow)
        {
            _knobT = target;
            Invalidate();
            return;
        }

        var animator = ValueAnimator.OfFloat(_knobT, target);
        animator.SetDuration(duration);
        animator.SetInterpolator(AnimatorUtil.StandardInterp);
        var generation = _owner.Next();
        animator.Update += (_, e) =>
        {
            if (!ReferenceEquals(_animator, animator) || _owner.Generation != generation || !IsAttachedToWindow)
                return;
            _knobT = (float)(e.Animation?.AnimatedValue ?? target);
            Invalidate();
        };
        _animator = animator;
        if (!AnimatorUtil.Start(animator, _owner, generation))
        {
            _animator = null;
            _knobT = target;
            Invalidate();
        }
    }

    public void SetMotion(bool enabled) => _motion = enabled;

    protected override void OnDetachedFromWindow()
    {
        // 动画被打断时必须落到逻辑状态，否则缓存页复用时旋钮会停在半中间。
        var wasAnimating = _animator != null;
        AnimatorUtil.CancelAndDispose(ref _animator);
        if (wasAnimating)
        {
            _knobT = _on ? 1f : 0f;
            Invalidate();
        }

        base.OnDetachedFromWindow();
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        var w = UiKit.Dpf(40);
        var h = UiKit.Dpf(24);
        var left = (Width - w) / 2f;
        var top = (Height - h) / 2f;
        var track = new RectF(left, top, left + w, top + h);

        using var paint = new Paint(PaintFlags.AntiAlias);
        if (_on || _knobT > 0.01f)
        {
            using var gradient = new LinearGradient(left, top, left + w, top + h,
                new[] { Palette.PrimaryStart.ToArgb(), Palette.PrimaryEnd.ToArgb() },
                new[] { 0f, 1f }, Shader.TileMode.Clamp!);
            paint.SetShader(gradient);
            canvas.DrawRoundRect(track, h / 2f, h / 2f, paint);
            paint.SetShader(null);
        }
        else
        {
            paint.Color = Palette.InkAlpha(22);
            canvas.DrawRoundRect(track, h / 2f, h / 2f, paint);
            paint.SetStyle(Paint.Style.Stroke);
            paint.StrokeWidth = UiKit.Dpf(1.4f);
            paint.Color = Palette.BorderStrong;
            canvas.DrawRoundRect(track, h / 2f, h / 2f, paint);
            paint.SetStyle(Paint.Style.Fill);
        }

        var knobSize = UiKit.Dpf(18);
        var startX = left + UiKit.Dpf(2);
        var endX = left + w - UiKit.Dpf(2) - knobSize;
        var kx = startX + (endX - startX) * Math.Clamp(_knobT, 0f, 1f);
        var knob = new RectF(kx, top + UiKit.Dpf(3), kx + knobSize, top + UiKit.Dpf(3) + knobSize);
        paint.Color = _knobT > 0.5f
            ? Palette.AccentInk
            : (Palette.IsLight ? Color.White : Color.ParseColor("#DCEBE6"));
        canvas.DrawRoundRect(knob, knobSize / 2f, knobSize / 2f, paint);
    }
}

/// <summary>自绘官方游戏图标：3px 安全边 + rx15/64 圆角遮罩，不叠加文字角标。</summary>
public sealed class GameIconView : View
{
    private static readonly Dictionary<string, Bitmap?> Cache = new();
    private readonly Paint _paint = new(PaintFlags.AntiAlias | PaintFlags.FilterBitmap);
    private readonly bool _flushToBounds;
    private Bitmap? _bitmap;

    public GameIconView(Context context) : base(context)
    {
        LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(28), UiKit.Dp(28));
    }

    /// <param name="flushToBounds">默认绘制时四周各内缩 3/64，给圆角描边留透明边。身份卡片要让头像的可见左缘与正文网格对齐时传 true，按整个视图尺寸绘制，不再被透明内缩推到右边。</param>
    public GameIconView(Context context, string gameKey, float sizeDp, bool flushToBounds = false) : this(context)
    {
        _flushToBounds = flushToBounds;
        LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(sizeDp), UiKit.Dp(sizeDp));
        SetGame(gameKey);
    }

    public void SetGame(string key)
    {
        if (!Cache.TryGetValue(key, out var bitmap))
        {
            var resId = GameCatalog.DrawableId(key);
            bitmap = resId == 0 ? null : BitmapFactory.DecodeResource(Resources, resId);
            Cache[key] = bitmap;
        }

        _bitmap = bitmap;
        Invalidate();
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        if (_bitmap == null)
            return;
        float s = Math.Min(Width, Height);
        float left = (Width - s) / 2f;
        float top = (Height - s) / 2f;
        // 普通图标保留透明内缩；flushToBounds 让位图与命中区域都占满 View，可见左缘正好落在父布局给它的起点。
        float inset = _flushToBounds ? 0f : s * 3f / 64f;
        float radius = s * 15f / 64f;
        var rect = new RectF(left + inset, top + inset, left + s - inset, top + s - inset);
        using var path = new Path();
        path.AddRoundRect(rect, radius, radius, Path.Direction.Cw!);
        canvas.Save();
        canvas.ClipPath(path);
        canvas.DrawBitmap(_bitmap, null, rect, _paint);
        canvas.Restore();

        using var border = new Paint(PaintFlags.AntiAlias);
        border.SetStyle(Paint.Style.Stroke);
        border.StrokeWidth = Math.Max(1f, UiKit.Dpf(1.1f));
        border.Color = Color.Argb(48, 255, 255, 255);
        if (_flushToBounds)
        {
            // 描边中心线内移半个线宽，避免在满幅视图边缘被裁掉一半，导致某一侧看起来更细。
            var borderRect = new RectF(rect);
            borderRect.Inset(border.StrokeWidth / 2f, border.StrokeWidth / 2f);
            canvas.DrawRoundRect(borderRect, Math.Max(0f, radius - border.StrokeWidth / 2f), Math.Max(0f, radius - border.StrokeWidth / 2f), border);
        }
        else
        {
            canvas.DrawRoundRect(rect, radius, radius, border);
        }
    }
}

/// <summary>空状态艺术：静态日印 + 虚线环；仅完整模式、可见空闲时 30s 慢转，缓存渐变与 Path，不每帧分配。</summary>
public sealed class EmptyArtView : View
{
    private readonly Paint _ring = new(PaintFlags.AntiAlias);
    private readonly Paint _glow = new(PaintFlags.AntiAlias);
    private readonly Paint _iconPaint = new(PaintFlags.AntiAlias);
    private readonly RectF _iconRect = new();
    private readonly Path _clipPath = new();
    private RadialGradient? _glowGradient;
    private int _cacheSize;
    private float _phase;
    private ValueAnimator? _animator;
    private Bitmap? _gameBitmap;
    private Drawable? _vector;
    private bool _motion = true;
    private bool _isDaymark;
    private bool _attached;
    private bool _windowVisible = true;
    private bool _scrollPaused;
    private int _pauseGeneration;

    public EmptyArtView(Context context) : base(context)
    {
        LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(72), UiKit.Dp(72));
        _ring.SetStyle(Paint.Style.Stroke);
        _ring.StrokeWidth = UiKit.Dpf(1.2f);
        _ring.Color = Color.Argb(72, 154, 214, 208);
        _ring.SetPathEffect(new DashPathEffect(new[] { UiKit.Dpf(2f), UiKit.Dpf(4.5f) }, 0));
        _glow.SetStyle(Paint.Style.Fill);
    }

    public void SetMotion(bool enabled)
    {
        _motion = enabled;
        UpdateAnimator();
        if (!enabled)
            _phase = 0f;
        Invalidate();
    }

    public bool MotionEnabled
    {
        get => _motion;
        set => SetMotion(value);
    }

    public void SetDaymark()
    {
        _isDaymark = true;
        _vector = null;
        _gameBitmap = null;
        Invalidate();
    }

    public void SetGame(string key)
    {
        _isDaymark = false;
        _vector = null;
        _gameBitmap = GameCatalog.GetBitmap(Resources, key);
        Invalidate();
    }

    public void SetCommunity(Community community)
    {
        _isDaymark = false;
        _vector = null;
        _gameBitmap = CommunityCatalog.GetBitmap(Resources, community);
        Invalidate();
    }

    public void SetIcon(int resId, Color tint)
    {
        _isDaymark = false;
        _gameBitmap = null;
        _vector = Resources?.GetDrawable(resId);
        if (_vector != null)
        {
            _vector.SetTint(tint);
            _vector.SetBounds(0, 0, UiKit.Dp(34), UiKit.Dp(34));
        }

        Invalidate();
    }

    /// <summary>滚动期间暂停慢转，停止滚动约 160ms 后恢复（仅完整模式）。</summary>
    public void PauseBriefly()
    {
        if (!AnimatorUtil.Ambient || !_attached)
            return;
        _scrollPaused = true;
        var generation = ++_pauseGeneration;
        UpdateAnimator();
        PostDelayed(() =>
        {
            if (generation == _pauseGeneration)
            {
                _scrollPaused = false;
                UpdateAnimator();
            }
        }, 160);
    }

    private bool ShouldRun => _motion && AnimatorUtil.Ambient && _attached && _windowVisible && !_scrollPaused;

    private void UpdateAnimator()
    {
        if (ShouldRun)
            StartLoop();
        else
            StopLoop();
    }

    private void StartLoop()
    {
        if (_animator != null)
            return;
        var animator = ValueAnimator.OfFloat(0, 360);
        animator.SetDuration(30000);
        animator.SetInterpolator(new global::Android.Views.Animations.LinearInterpolator());
        animator.RepeatCount = ValueAnimator.Infinite;
        animator.Update += (_, e) =>
        {
            if (!ReferenceEquals(_animator, animator) || !_attached)
                return;
            _phase = (float)(e.Animation?.AnimatedValue ?? 0f);
            Invalidate();
        };
        _animator = animator;
        AnimatorUtil.Start(animator);
    }

    private void StopLoop()
    {
        AnimatorUtil.CancelAndDispose(ref _animator);
        _phase = 0f;
    }

    protected override void OnAttachedToWindow()
    {
        base.OnAttachedToWindow();
        _attached = true;
        UpdateAnimator();
    }

    protected override void OnDetachedFromWindow()
    {
        _attached = false;
        _pauseGeneration++;
        StopLoop();
        base.OnDetachedFromWindow();
    }

    protected override void OnWindowVisibilityChanged(ViewStates visibility)
    {
        base.OnWindowVisibilityChanged(visibility);
        _windowVisible = visibility == ViewStates.Visible;
        UpdateAnimator();
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        float s = Math.Min(Width, Height);
        if (s <= 0)
            return;
        float cx = Width / 2f;
        float cy = Height / 2f;
        float radius = s / 2f - UiKit.Dpf(2);

        var sizeKey = (int)s;
        if (_glowGradient == null || _cacheSize != sizeKey)
        {
            _cacheSize = sizeKey;
            _glowGradient = new RadialGradient(cx, cy, Math.Max(1f, radius * 0.78f),
                new[] { Color.Argb(48, 95, 227, 206).ToArgb(), Color.Transparent.ToArgb() },
                new[] { 0f, 1f }, Shader.TileMode.Clamp!);
        }

        _glow.SetShader(_glowGradient);
        canvas.DrawCircle(cx, cy, radius, _glow);
        _glow.SetShader(null);

        canvas.Save();
        if (_phase != 0f)
            canvas.Rotate(_phase, cx, cy);
        canvas.DrawCircle(cx, cy, radius, _ring);
        canvas.Restore();

        if (_isDaymark)
        {
            // 空状态中间是静态日印（70dp 容器比例，不呼吸、只随虚线环慢转）。
            DaymarkArt.Draw(canvas, cx, cy, s * 0.97f, alpha: 1f, scale: 1f, bloomAlpha: 0.8f);
        }
        else if (_gameBitmap != null)
        {
            float size = s * 44f / 72f;
            float left = cx - size / 2f;
            float top = cy - size / 2f;
            float inset = size * 3f / 64f;
            float r = size * 15f / 64f;
            _iconRect.Set(left + inset, top + inset, left + size - inset, top + size - inset);
            _clipPath.Reset();
            _clipPath.AddRoundRect(_iconRect, r, r, Path.Direction.Cw!);
            canvas.Save();
            canvas.ClipPath(_clipPath);
            canvas.DrawBitmap(_gameBitmap, null, _iconRect, _iconPaint);
            canvas.Restore();
        }
        else if (_vector != null)
        {
            int w = _vector.Bounds.Width();
            int h = _vector.Bounds.Height();
            canvas.Save();
            canvas.Translate(cx - w / 2f, cy - h / 2f);
            _vector.Draw(canvas);
            canvas.Restore();
        }
    }
}

public static class GameCatalog
{
    public sealed record GameEntry(string Name, string IconKey);

    public static readonly GameEntry[] MiHoYoGames =
    {
        new("原神", "genshin"),
        new("崩坏：星穹铁道", "hsr"),
        new("绝区零", "zzz"),
        new("崩坏3", "hi3"),
        new("未定事件簿", "tot"),
        new("崩坏学园2", "ggz"),
        new("星布谷地", "starvalley"),
    };

    public static readonly GameEntry[] KuroGames =
    {
        new("战双帕弥什", "pgr"),
        new("鸣潮", "wuwa"),
    };

    public static readonly GameEntry[] SklandGames =
    {
        new("明日方舟", "arknights"),
        new("明日方舟：终末地", "endfield"),
    };

    public static readonly GameEntry[] NeteaseGames =
    {
        new("阴阳师", "onmyoji"),
    };

    public static IReadOnlyList<GameEntry> SupportedGames(Community community) => community switch
    {
        Community.MiHoYo => MiHoYoGames,
        Community.Kuro => KuroGames,
        Community.Skland => SklandGames,
        Community.Netease => NeteaseGames,
        _ => Array.Empty<GameEntry>(),
    };

    public static string RepresentativeKey(Community community) => community switch
    {
        Community.MiHoYo => "genshin",
        Community.Kuro => "wuwa",
        Community.Skland => "arknights",
        Community.Netease => "onmyoji",
        _ => "genshin",
    };

    public static int DrawableId(string key) => key switch
    {
        "genshin" => Resource.Drawable.g_genshin,
        "hsr" => Resource.Drawable.g_hsr,
        "zzz" => Resource.Drawable.g_zzz,
        "hi3" => Resource.Drawable.g_hi3,
        "tot" => Resource.Drawable.g_tot,
        "ggz" => Resource.Drawable.g_ggz,
        "starvalley" => Resource.Drawable.g_starvalley,
        "pgr" => Resource.Drawable.g_pgr,
        "wuwa" => Resource.Drawable.g_wuwa,
        "arknights" => Resource.Drawable.g_arknights,
        "endfield" => Resource.Drawable.g_endfield,
        "onmyoji" => Resource.Drawable.g_onmyoji,
        _ => 0,
    };

    public static Bitmap? GetBitmap(Resources? resources, string key)
    {
        var id = DrawableId(key);
        return resources == null || id == 0 ? null : BitmapFactory.DecodeResource(resources, id);
    }

    public static string IconKeyFor(string gameName, string gameKey)
    {
        var name = gameName ?? string.Empty;
        var key = (gameKey ?? string.Empty).Trim().ToLowerInvariant();
        switch (key)
        {
            case "hk4e_cn": return "genshin";
            case "hkrpg_cn": return "hsr";
            case "nap_cn": return "zzz";
            case "bh3_cn": return "hi3";
            case "nxx_cn": return "tot";
            case "bh2_cn": return "ggz";
            case "hyg_cn": return "starvalley";
            // 库街区 role.GameKey 使用数字游戏 ID
            case "2": return "pgr";
            case "3": return "wuwa";
        }

        if (key is "genshin" or "hsr" or "zzz" or "hi3" or "tot" or "ggz" or "starvalley"
            or "wuwa" or "pgr" or "arknights" or "endfield" or "onmyoji")
            return key;

        if (name.Contains("星穹", StringComparison.Ordinal)) return "hsr";
        if (name.Contains("绝区", StringComparison.Ordinal)) return "zzz";
        if (name.Contains("原神", StringComparison.Ordinal)) return "genshin";
        if (name.Contains("崩坏3", StringComparison.Ordinal) || name.Contains("崩坏三", StringComparison.Ordinal)) return "hi3";
        if (name.Contains("未定", StringComparison.Ordinal)) return "tot";
        if (name.Contains("学园2", StringComparison.Ordinal) || name.Contains("学园二", StringComparison.Ordinal)) return "ggz";
        if (name.Contains("星布", StringComparison.Ordinal)) return "starvalley";
        if (name.Contains("终末地", StringComparison.Ordinal)) return "endfield";
        if (name.Contains("明日方舟", StringComparison.Ordinal) || name.Contains("方舟", StringComparison.Ordinal)) return "arknights";
        if (name.Contains("战双", StringComparison.Ordinal) || name.Contains("Punishing", StringComparison.OrdinalIgnoreCase)) return "pgr";
        if (name.Contains("鸣潮", StringComparison.Ordinal) || name.Contains("Wuthering", StringComparison.OrdinalIgnoreCase)) return "wuwa";
        if (name.Contains("阴阳师", StringComparison.Ordinal) || name.Contains("网易大神", StringComparison.Ordinal)) return "onmyoji";
        return "genshin";
    }

    public static string IconKeyFor(AccountRecord account)
    {
        if (account.Community == Community.Netease)
            return "onmyoji";
        var role = account.Roles.FirstOrDefault();
        if (role != null)
            return IconKeyFor(role.Game, role.GameKey);
        return RepresentativeKey(account.Community);
    }
}
