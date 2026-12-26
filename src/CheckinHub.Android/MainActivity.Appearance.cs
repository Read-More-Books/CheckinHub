using Android.App;
using Android.Content;
using Android.Content.Res;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using CheckinHub.Android.Ui;
using Color = Android.Graphics.Color;
using Orientation = Android.Widget.Orientation;
using Path = System.IO.Path;

namespace CheckinHub.Android;

// v3.3 本地外观：板块透明度、主题柔和罩色与纯本地背景。只读用户从系统选择器明确选中的图片，
// 归一化后复制到应用私有 data/appearance，不上传、不写日志/档案、不依赖外置存储权限。
public partial class MainActivity
{
    private const int LocalBackgroundRequestCode = 0x4233;
    private const int MaxLocalBackgroundBytes = 24 * 1024 * 1024;
    private const int MaxLocalBackgroundEdge = 2560;
    private int _panelOpacityPercent = 100;
    private int _backdropSoftnessPercent = 28;
    private bool _hasLocalBackdrop;
    private bool _appearanceBusy;
    private string _backgroundPath = string.Empty;
    private static bool _reopenSettingsAfterRecreate;

    private void LoadAppearancePreferences()
    {
        _panelOpacityPercent = Math.Clamp(_prefs.GetInt("panel_opacity", 100), 0, 100);
        _backdropSoftnessPercent = Math.Clamp(_prefs.GetInt("backdrop_softness", 28), 0, 85);
    }

    private void InitializeLocalBackgroundPath()
    {
        _backgroundPath = Path.Combine(_dataDirectory, "appearance", "wallpaper.jpg");
        try { _hasLocalBackdrop = File.Exists(_backgroundPath); }
        catch { _hasLocalBackdrop = false; }
    }

    private void PreviewAppearance(int panelPercent, int softnessPercent)
    {
        _panelOpacityPercent = Math.Clamp(panelPercent, 0, 100);
        _backdropSoftnessPercent = Math.Clamp(softnessPercent, 0, 85);
        Palette.SetAppearance(_panelOpacityPercent, _backdropSoftnessPercent);
        if (_aurora != null)
            _aurora.SetBackdrop(_hasLocalBackdrop ? _backgroundPath : null, _backdropSoftnessPercent);
    }

    private void CommitAppearanceFromControls()
    {
        PreviewAppearance(_panelOpacityPercent, _backdropSoftnessPercent);
        PersistPrefs();
        _settingsDirty = true;
        _reopenSettingsAfterRecreate = true;
        Recreate();
    }

    private void OpenLocalBackgroundPicker()
    {
        if (_appearanceBusy) return;
        try
        {
            var intent = new Intent(Intent.ActionOpenDocument);
            intent.AddCategory(Intent.CategoryOpenable);
            intent.SetType("image/*");
            intent.AddFlags(ActivityFlags.GrantReadUriPermission);
            StartActivityForResult(intent, LocalBackgroundRequestCode);
        }
        catch (Exception ex)
        {
            ShowToast("无法打开系统图片选择器：" + ex.Message);
        }
    }

    private async Task ImportLocalBackgroundAsync(global::Android.Net.Uri uri)
    {
        if (_appearanceBusy) return;
        _appearanceBusy = true;
        _settingsDirty = true;
        RenderPage();
        var directory = Path.GetDirectoryName(_backgroundPath)!;
        var tmp = _backgroundPath + ".tmp";
        try
        {
            Directory.CreateDirectory(directory);
            await Task.Run(() => SaveNormalizedLocalBackground(uri, tmp));
            var wasCustom = _hasLocalBackdrop;
            File.Move(tmp, _backgroundPath, overwrite: true);
            _hasLocalBackdrop = true;
            // 首次选择背景给一个能看见背景、又保留文字对比的起点；之后尊重用户自己的滑块。
            if (!wasCustom && _panelOpacityPercent == 100) _panelOpacityPercent = 58;
            _appearanceBusy = false;
            PreviewAppearance(_panelOpacityPercent, _backdropSoftnessPercent);
            PersistPrefs();
            ShowToast("本地背景已应用，仅保存在本机");
            _settingsDirty = true;
            _reopenSettingsAfterRecreate = true;
            Recreate();
        }
        catch (Exception ex)
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            _appearanceBusy = false;
            _settingsDirty = true;
            var message = ex is OutOfMemoryException ? "图片过大，内存不足以处理这张图片"
                : ex is InvalidDataException ? ex.Message
                : ex is UnauthorizedAccessException ? "系统没有允许读取所选图片，请重新选择"
                : "图片无法读取或编码，请换一张常见格式的静态图片";
            ShowToast("无法设置背景：" + message);
            RenderPage();
        }
    }

    /// <summary>在工作线程读取、限流、降采样、剥掉 EXIF/透明通道并重编码到私有临时文件；不保留原始文件名或位置。</summary>
    private void SaveNormalizedLocalBackground(global::Android.Net.Uri uri, string outputPath)
    {
        var bytes = new byte[0];
        using (var input = ContentResolver?.OpenInputStream(uri) ?? throw new IOException("empty stream"))
        {
            using var memory = new MemoryStream();
            var buffer = new byte[32768];
            while (true)
            {
                var read = input.Read(buffer, 0, buffer.Length);
                if (read <= 0) break;
                if (memory.Length + read > MaxLocalBackgroundBytes)
                    throw new InvalidDataException("图片超过 24 MB，请先选择较小的静态图片");
                memory.Write(buffer, 0, read);
            }
            bytes = memory.ToArray();
        }
        if (bytes.Length < 16) throw new InvalidDataException("所选文件为空或不是有效图片");
        var bounds = new BitmapFactory.Options { InJustDecodeBounds = true };
        BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length, bounds);
        if (bounds.OutWidth <= 0 || bounds.OutHeight <= 0 || bounds.OutWidth > 16384 || bounds.OutHeight > 16384)
            throw new InvalidDataException("不是可识别的静态图片，或图片尺寸异常");
        var sample = 1;
        while (Math.Max(bounds.OutWidth, bounds.OutHeight) / sample > MaxLocalBackgroundEdge) sample *= 2;
        var options = new BitmapFactory.Options { InSampleSize = sample, InPreferredConfig = Bitmap.Config.Argb8888 };
        using var decoded = BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length, options)
            ?? throw new InvalidDataException("图片解码失败，请换一张 PNG / JPEG / WebP 图片");
        var w = Math.Max(1, decoded.Width);
        var h = Math.Max(1, decoded.Height);
        using var flattened = Bitmap.CreateBitmap(w, h, Bitmap.Config.Argb8888!)
            ?? throw new OutOfMemoryException();
        using (var canvas = new Canvas(flattened))
        {
            // 透明 PNG/WebP 铺当前主题的纸面色，避免透明像素在 JPEG 中变黑。
            canvas.DrawColor(Palette.IsLight ? Color.ParseColor("#F4EFE4") : Color.ParseColor("#0B1715"));
            using var paint = new Paint(PaintFlags.FilterBitmap | PaintFlags.Dither);
            canvas.DrawBitmap(decoded, null, new Rect(0, 0, w, h), paint);
        }
        using var output = File.Create(outputPath);
        if (!flattened.Compress(Bitmap.CompressFormat.Jpeg!, 92, output))
            throw new InvalidDataException("图片编码失败，请换一张静态图片");
        output.Flush();
    }

    private void ResetLocalBackground()
    {
        if (_appearanceBusy) return;
        try
        {
            if (File.Exists(_backgroundPath)) File.Delete(_backgroundPath);
        }
        catch (Exception ex)
        {
            ShowToast("无法恢复默认纸面：" + ex.Message);
            return;
        }
        _hasLocalBackdrop = false;
        _panelOpacityPercent = 100;
        _backdropSoftnessPercent = 28;
        PreviewAppearance(_panelOpacityPercent, _backdropSoftnessPercent);
        PersistPrefs();
        ShowToast("已恢复默认纸面与板块透明度；本地背景副本已删除");
        _settingsDirty = true;
        _reopenSettingsAfterRecreate = true;
        Recreate();
    }

    /// <summary>设置页「外观与动效」内的背景与板块控制；只在用户点击后动作，不请求存储权限。</summary>
    private View BuildBackgroundBoardSettings()
    {
        var block = new LinearLayout(this) { Orientation = Orientation.Vertical };
        block.SetPadding(UiKit.Dp(14), UiKit.Dp(12), UiKit.Dp(14), UiKit.Dp(12));
        block.AddView(UiKit.Text(this, "背景与板块透明度", 14f, Palette.Text, bold: true));
        var intro = UiKit.Text(this, _hasLocalBackdrop
            ? "当前使用本地背景。背景副本保存在应用私有 data/appearance，仅本机使用，不上传、不写日志或抽卡档案；同签名覆盖更新会继续保留，卸载或清除应用数据才会删除。"
            : "默认使用内置青笺苔墨纸面。可选择一张本地静态图片作背景，只复制到应用私有 data/appearance，不上传、不写日志或抽卡档案；同签名覆盖更新会继续保留，卸载或清除应用数据才会删除。", 11.5f, Palette.Text3);
        intro.SetLineSpacing(0, 1.42f);
        intro.SetPadding(0, UiKit.Dp(4), 0, UiKit.Dp(8));
        block.AddView(intro);
        var choose = new AuroraButton(this, _appearanceBusy ? "正在处理图片…" : _hasLocalBackdrop ? "更换本地背景…" : "选择本地背景…", Resource.Drawable.ic_folder_open, ButtonKind.Primary, small: true);
        choose.Enabled = !_appearanceBusy;
        choose.Click += (_, _) => OpenLocalBackgroundPicker();
        block.AddView(choose, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(42)));
        if (_hasLocalBackdrop || _panelOpacityPercent != 100 || _backdropSoftnessPercent != 28)
        {
            var reset = new AuroraButton(this, "恢复默认纸面与透明度", Resource.Drawable.ic_refresh, ButtonKind.Secondary, small: true);
            reset.Enabled = !_appearanceBusy;
            reset.Click += (_, _) => ResetLocalBackground();
            block.AddView(reset, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(40)) { TopMargin = UiKit.Dp(7) });
        }
        var privacy = UiKit.Text(this, "支持 PNG / JPEG / WebP 静态图，最大 24 MB、长边归一化到最多 2560 像素；不读取文件名或位置，也不接收外部路径。", 10f, Palette.Text4);
        privacy.SetLineSpacing(0, 1.36f);
        privacy.SetPadding(0, UiKit.Dp(6), 0, 0);
        block.AddView(privacy);
        block.AddView(UiKit.Divider(this), new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Math.Max(1, UiKit.Dp(1))) { TopMargin = UiKit.Dp(11) });

        var panelValue = UiKit.Text(this, $"{_panelOpacityPercent}%", 12f, Palette.Accent, bold: true, mono: true);
        panelValue.Gravity = GravityFlags.End;
        block.AddView(BuildSliderTitle("板块不透明度", panelValue));
        var panelDesc = UiKit.Text(this, "控制侧栏、主要卡片、日签底板、底部导航的填充。100% 为原纸面，数值越低越能看见背景；0% 完全透明。文字、输入框、按钮与弹窗不随之变淡，过低时请自行加强背景柔化。", 11f, Palette.Text3);
        panelDesc.SetLineSpacing(0, 1.4f);
        block.AddView(panelDesc);
        var panelBar = BuildAppearanceSeekBar(100, _panelOpacityPercent, progress =>
        {
            panelValue.Text = $"{progress}%";
            PreviewAppearance(progress, _backdropSoftnessPercent);
        });
        block.AddView(panelBar, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(44)));

        var softValue = UiKit.Text(this, $"{_backdropSoftnessPercent}%", 12f, Palette.Accent, bold: true, mono: true);
        softValue.Gravity = GravityFlags.End;
        block.AddView(BuildSliderTitle("背景柔化（仅自定义背景）", softValue));
        var softDesc = UiKit.Text(this, "在本地背景上叠当前主题的纸色或夜色。0% 保留原图，越高越接近内置纸面、文字越清晰；为避免文字被复杂背景淹没，自定义背景默认 28%。", 11f, Palette.Text3);
        softDesc.SetLineSpacing(0, 1.4f);
        block.AddView(softDesc);
        if (!_hasLocalBackdrop) softDesc.Alpha = 0.76f;
        var softBar = BuildAppearanceSeekBar(85, _backdropSoftnessPercent, progress =>
        {
            softValue.Text = $"{progress}%";
            PreviewAppearance(_panelOpacityPercent, progress);
        });
        block.AddView(softBar, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(44)));
        return block;
    }

    private LinearLayout BuildSliderTitle(string title, TextView value)
    {
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(0, UiKit.Dp(5), 0, UiKit.Dp(1));
        row.AddView(UiKit.Text(this, title, 12.5f, Palette.Text, bold: true), new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        row.AddView(value);
        return row;
    }

    private SeekBar BuildAppearanceSeekBar(int max, int value, Action<int> changed)
    {
        var bar = new SeekBar(this) { Max = max, Progress = Math.Clamp(value, 0, max) };
        bar.ProgressTintList = ColorStateList.ValueOf(Palette.Accent);
        bar.ThumbTintList = ColorStateList.ValueOf(Palette.Accent);
        bar.ProgressBackgroundTintList = ColorStateList.ValueOf(Palette.LineStrong);
        bar.SetPadding(UiKit.Dp(8), 0, UiKit.Dp(8), 0);
        bar.ProgressChanged += (_, e) =>
        {
            if (!e.FromUser) return;
            changed(Math.Clamp(e.Progress, 0, max));
        };
        bar.StopTrackingTouch += (_, _) => CommitAppearanceFromControls();
        return bar;
    }
}
