using Android.Graphics;
using Android.Views;
using Android.Widget;
using CheckinHub.Android.Ui;
using CheckinHub.Core.Models;
using CheckinHub.Core.Services;
using Color = Android.Graphics.Color;
using Path = System.IO.Path;

namespace CheckinHub.Android;

// v3.14：高星抽卡美术可点按查看完整立绘。只对随包已核验的角色整幅立绘或图鉴美术开放，不在点击时联网。
public partial class MainActivity
{
    /// <summary>给高星美术挂上放大镜提示与点击查看完整立绘；低星、未命中精确资产时保持普通显示。</summary>
    private void EnableGachaArtworkPreview(OfficialItemIconView art, string gameKey, string? itemName, string? resourceId, int rank)
    {
        if (!GachaDisplayRules.CanOpenLargeArtwork(gameKey, rank)) return;
        var displayName = string.IsNullOrWhiteSpace(itemName) ? "未命名物品" : itemName!;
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

    /// <summary>随包读取高清立绘；只有完整角色立绘才标记 portrait，其余高星物品回退到自己已核验的图鉴美术，绝不联网或借用相似图片。</summary>
    private Bitmap? DecodeGachaArtwork(string gameKey, string itemName, string? resourceId, out bool portrait)
    {
        portrait = false;
        var normalPath = GachaOfficialIconCatalog.AssetPath(gameKey, itemName, resourceId);
        if (normalPath == null) return null;
        var assetId = Path.GetFileNameWithoutExtension(normalPath);
        if (GachaPortraitCatalog.Has(assetId))
        {
            var full = DecodePackagedBitmap("gacha-portraits/" + assetId + ".webp");
            if (full != null) { portrait = GachaPortraitCatalog.IsFullIllustration(assetId); return full; }
        }
        return DecodePackagedBitmap(normalPath);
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
        var bitmap = DecodeGachaArtwork(gameKey, itemName, resourceId, out var portrait);
        if (bitmap == null)
        {
            ShowToast("这张图片暂未收录高清资源");
            return;
        }
        var tone = GachaRankTone(gameKey, rank);
        OpenModal(card =>
        {
            card.AddView(BuildModalHeader(itemName, portrait ? $"{rule.DisplayName} · {GachaDisplayRules.RankName(gameKey, rank)} · 完整立绘" : $"{rule.DisplayName} · {GachaDisplayRules.RankName(gameKey, rank)} · 图鉴美术", iconRes: Resource.Drawable.ic_eye, iconColor: tone));
            var stage = new FrameLayout(this);
            // 完整立绘多为透明底全身图：用暖纸浅底承托整个角色而非放在深色小方框里；普通图鉴美术保留深色画框。
            stage.Background = UiKit.RoundRect(portrait ? Color.Argb(255, 247, 243, 234) : Color.Argb(255, 24, 28, 38), 18, Palette.Alpha(tone, portrait ? 0.30f : 0.32f), 1);
            stage.SetPadding(UiKit.Dp(8), UiKit.Dp(8), UiKit.Dp(8), UiKit.Dp(8));
            var metrics = Resources?.DisplayMetrics;
            var screenH = metrics == null ? UiKit.Dp(720) : metrics.HeightPixels;
            var maxWidth = UiKit.Dp(portrait ? 356 : 328);
            var maxHeight = Math.Min(UiKit.Dp(portrait ? 640 : 560), (int)(screenH * (portrait ? 0.68f : 0.58f)));
            var scale = Math.Min(maxWidth / (float)bitmap.Width, maxHeight / (float)bitmap.Height);
            var width = Math.Max(1, (int)Math.Round(bitmap.Width * scale));
            var height = Math.Max(1, (int)Math.Round(bitmap.Height * scale));
            var image = new ImageView(this);
            image.SetImageBitmap(bitmap);
            image.SetScaleType(ImageView.ScaleType.FitCenter);
            image.ContentDescription = portrait ? $"{itemName}，{GachaDisplayRules.RankName(gameKey, rank)}，完整角色立绘" : $"{itemName}，{GachaDisplayRules.RankName(gameKey, rank)}，官方图鉴美术";
            stage.AddView(image, new FrameLayout.LayoutParams(width, height) { Gravity = GravityFlags.Center });
            card.AddView(stage, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            var note = UiKit.Text(this, portrait ? "角色完整立绘，离线随包显示。" : "官方图鉴美术，离线随包显示。", 10.5f, Palette.Text3);
            note.Gravity = GravityFlags.Center;
            note.SetPadding(0, UiKit.Dp(8), 0, 0);
            card.AddView(note, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            var close = new AuroraButton(this, "关闭", 0, ButtonKind.Primary, small: true);
            close.Click += (_, _) => CloseModal();
            card.AddView(BuildModalFooter(close));
        }, maxWidthDp: 392);
    }
}
