using Android.Graphics;
using Android.Views;
using Android.Widget;
using CheckinHub.Android.Ui;
using CheckinHub.Core.Models;
using CheckinHub.Core.Services;
using Color = Android.Graphics.Color;
using Path = System.IO.Path;

namespace CheckinHub.Android;

// 只有随包、已复核的完整角色立绘才开放点按查看。武器、图鉴头像、低星占位与半身预告保持静态显示，
// 不把普通图片放大后冒充角色立绘。
public partial class MainActivity
{
    private static bool HasGachaFullIllustration(string gameKey, string? itemName, string? resourceId)
    {
        var path = GachaOfficialIconCatalog.AssetPath(gameKey, itemName, resourceId);
        if (path == null) return false;
        var assetId = Path.GetFileNameWithoutExtension(path);
        return GachaPortraitCatalog.Has(assetId) && GachaPortraitCatalog.IsFullIllustration(assetId);
    }

    /// <summary>仅给确有完整立绘的角色图挂放大镜与点击；其他物品不显示可点击暗示。</summary>
    private void EnableGachaArtworkPreview(OfficialItemIconView art, string gameKey, string? itemName, string? resourceId, int rank)
    {
        if (!GachaDisplayRules.CanOpenLargeArtwork(gameKey, rank) || !HasGachaFullIllustration(gameKey, itemName, resourceId)) return;
        var displayName = string.IsNullOrWhiteSpace(itemName) ? "角色" : itemName!;
        art.ZoomAffordance = true;
        art.Clickable = true;
        art.Focusable = true;
        art.ContentDescription = $"{displayName}，{GachaDisplayRules.RankName(gameKey, rank)}。点按查看完整立绘";
        art.Click += (_, _) =>
        {
            UiKit.Haptic(art);
            ShowGachaArtworkPreview(gameKey, displayName, resourceId, rank);
        };
    }

    /// <summary>只解码完整透明立绘。普通头像、武器原画和未分类的预告图一律返回 null，不做放大替代。</summary>
    private Bitmap? DecodeGachaFullIllustration(string gameKey, string? itemName, string? resourceId)
    {
        var normalPath = GachaOfficialIconCatalog.AssetPath(gameKey, itemName, resourceId);
        if (normalPath == null) return null;
        var assetId = Path.GetFileNameWithoutExtension(normalPath);
        if (!GachaPortraitCatalog.Has(assetId) || !GachaPortraitCatalog.IsFullIllustration(assetId)) return null;
        return DecodePackagedBitmap("gacha-portraits/" + assetId + ".webp");
    }

    private Bitmap? DecodePackagedBitmap(string assetPath)
    {
        try
        {
            using var stream = Assets?.Open(assetPath);
            if (stream == null) return null;
            var bitmap = BitmapFactory.DecodeStream(stream);
            return bitmap != null && bitmap.Width > 0 && bitmap.Height > 0 ? bitmap : null;
        }
        catch
        {
            return null;
        }
    }

    private void ShowGachaArtworkPreview(string gameKey, string itemName, string? resourceId, int rank)
    {
        var rule = GachaGameCatalog.Get(gameKey);
        if (rule == null || !GachaDisplayRules.CanOpenLargeArtwork(gameKey, rank)) return;
        var bitmap = DecodeGachaFullIllustration(gameKey, itemName, resourceId);
        if (bitmap == null)
        {
            ShowToast("这张图暂未收录完整立绘");
            return;
        }
        var tone = GachaRankTone(gameKey, rank);
        OpenModal(card =>
        {
            card.AddView(BuildModalHeader(itemName, $"{rule.DisplayName} · {GachaDisplayRules.RankName(gameKey, rank)} · 完整立绘", iconRes: Resource.Drawable.ic_eye, iconColor: tone));
            var stage = new FrameLayout(this);
            // 透明底全身立绘需要浅纸底承托，深色底会吞掉深色服装与发丝。
            stage.Background = UiKit.RoundRect(Color.Argb(255, 247, 243, 234), 18, Palette.Alpha(tone, 0.30f), 1);
            stage.SetPadding(UiKit.Dp(8), UiKit.Dp(8), UiKit.Dp(8), UiKit.Dp(8));
            var metrics = Resources?.DisplayMetrics;
            var screenH = metrics == null ? UiKit.Dp(720) : metrics.HeightPixels;
            var maxWidth = UiKit.Dp(356);
            var maxHeight = Math.Min(UiKit.Dp(680), (int)(screenH * 0.70f));
            var scale = Math.Min(maxWidth / (float)bitmap.Width, maxHeight / (float)bitmap.Height);
            var width = Math.Max(1, (int)Math.Round(bitmap.Width * scale));
            var height = Math.Max(1, (int)Math.Round(bitmap.Height * scale));
            var image = new ImageView(this);
            image.SetImageBitmap(bitmap);
            image.SetScaleType(ImageView.ScaleType.FitCenter);
            image.ContentDescription = $"{itemName}，{GachaDisplayRules.RankName(gameKey, rank)}，完整角色立绘";
            stage.AddView(image, new FrameLayout.LayoutParams(width, height) { Gravity = GravityFlags.Center });
            card.AddView(stage, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            var close = new AuroraButton(this, "关闭", 0, ButtonKind.Primary, small: true);
            close.Click += (_, _) => CloseModal();
            card.AddView(BuildModalFooter(close));
        }, maxWidthDp: 392);
    }
}
