using Android.Content;
using Android.Database;
using Android.OS;

namespace CheckinHub.Android.Platform;

/// <summary>
/// 极简 FileProvider：只向系统安装器开放缓存目录 updates/ 下的更新 APK，供自动更新安装使用。
/// authority 与 Update 流程中的常量保持一致。
/// </summary>
[ContentProvider(new[] { ApkFileProvider.Authority }, Exported = false, GrantUriPermissions = true)]
public sealed class ApkFileProvider : ContentProvider
{
    public const string Authority = "com.checkinhub.app.fileprovider";

    public static global::Android.Net.Uri UriFor(string fileName)
        => global::Android.Net.Uri.Parse($"content://{Authority}/updates/{fileName}")!;

    /// <summary>只读共享 CacheDir/diagnostics/ 下的导出的诊断日志。</summary>
    public static global::Android.Net.Uri DiagnosticsUriFor(string fileName)
        => global::Android.Net.Uri.Parse($"content://{Authority}/diagnostics/{fileName}")!;

    public override bool OnCreate() => true;

    public override string? GetType(global::Android.Net.Uri uri)
    {
        var path = uri.Path ?? string.Empty;
        if (path.StartsWith("/diagnostics/", StringComparison.Ordinal))
            return "text/plain";
        return "application/vnd.android.package-archive";
    }

    public override ICursor? Query(global::Android.Net.Uri uri, string[]? projection, string? selection,
        string[]? selectionArgs, string? sortOrder) => null;

    public override global::Android.Net.Uri? Insert(global::Android.Net.Uri uri, ContentValues? values) => null;

    public override int Delete(global::Android.Net.Uri uri, string? selection, string[]? selectionArgs) => 0;

    public override int Update(global::Android.Net.Uri uri, ContentValues? values, string? selection, string[]? selectionArgs) => 0;

    public override ParcelFileDescriptor? OpenFile(global::Android.Net.Uri uri, string mode)
    {
        var name = Path.GetFileName(uri.LastPathSegment ?? string.Empty);
        if (string.IsNullOrWhiteSpace(name))
            throw new Java.IO.FileNotFoundException("无效的文件路径");
        var path = uri.Path ?? string.Empty;
        var isDiagnostics = path.StartsWith("/diagnostics/", StringComparison.Ordinal);
        var folder = isDiagnostics ? "diagnostics" : "updates";
        var file = new Java.IO.File(Context!.CacheDir, Path.Combine(folder, name));
        if (!file.Exists())
            throw new Java.IO.FileNotFoundException(isDiagnostics ? "诊断日志文件不存在" : "更新包不存在");
        return ParcelFileDescriptor.Open(file, ParcelFileMode.ReadOnly);
    }
}
