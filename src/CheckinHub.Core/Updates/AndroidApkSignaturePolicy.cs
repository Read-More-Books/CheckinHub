namespace CheckinHub.Core.Updates;

/// <summary>
/// 应用内更新读取 APK 证书时使用的 Android PackageManager 查询策略。
/// 纯策略放在 Core，Android 侧只负责把系统的签名结果传进来。
/// </summary>
public static class AndroidApkSignaturePolicy
{
    // android.content.pm.PackageManager 的公开常量。Core 不引用 Android，故在这里保存原始值。
    public const int SignaturesFlag = 0x00000040;
    public const int SigningCertificatesFlag = 0x08000000;
    public const int MinSdkForSigningInfo = 28;

    /// <summary>
    /// API 28+ 必须同时请求新旧两套证书。部分 OEM/AOSP build 在只请求
    /// SigningCertificates 时会跳过 APK 证书收集，返回可解析但 SigningInfo 为空的 PackageInfo。
    /// </summary>
    public static int GetQueryFlags(int sdkInt)
        => sdkInt >= MinSdkForSigningInfo
            ? SigningCertificatesFlag | SignaturesFlag
            : SignaturesFlag;

    /// <summary>
    /// 更新包优先取 v2/v3 的现用签名证书；取不到时回退到系统在该查询标志下返回的旧版证书列表。
    /// 空数组和空证书不是有效签名，不能拿来比较。
    /// </summary>
    public static byte[]? SelectArchiveSigner(int sdkInt, byte[]? modernSigner, IEnumerable<byte[]?>? legacySigners)
    {
        if (sdkInt >= MinSdkForSigningInfo)
        {
            var current = FirstUsable(modernSigner);
            if (current != null)
                return current;
        }

        return FirstUsable(legacySigners);
    }

    /// <summary>
    /// 已安装版本保留原先的钉选优先级（签名历史中的首张证书，其次当前证书），
    /// 仅增加同一查询结果中的旧版证书回退，不放宽后续的 SHA-256 固定时间比较。
    /// </summary>
    public static byte[]? SelectInstalledSigner(
        int sdkInt,
        byte[]? firstHistoryCertificate,
        byte[]? modernCurrentSigner,
        IEnumerable<byte[]?>? legacySigners)
    {
        if (sdkInt >= MinSdkForSigningInfo)
        {
            var pinned = FirstUsable(firstHistoryCertificate) ?? FirstUsable(modernCurrentSigner);
            if (pinned != null)
                return pinned;
        }

        return FirstUsable(legacySigners);
    }

    private static byte[]? FirstUsable(byte[]? certificate)
        => certificate is { Length: > 0 } ? certificate : null;

    private static byte[]? FirstUsable(IEnumerable<byte[]?>? certificates)
    {
        if (certificates == null)
            return null;

        foreach (var certificate in certificates)
        {
            if (certificate is { Length: > 0 })
                return certificate;
        }

        return null;
    }
}
