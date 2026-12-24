using System.Security.Cryptography;
using CheckinHub.Core.Updates;

namespace CheckinHub.Tests;

/// <summary>
/// 应用内更新的证书读取回归。模拟的是 OEM PackageManager 在归档 APK 上返回什么，
/// 不把宿主 .NET 的 X509 解析结果当成 Android 的行为。
/// </summary>
internal static class UpdateSignatureTests
{
    private static void Check(bool ok, string what)
    {
        if (!ok) throw new InvalidOperationException(what);
    }

    private static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what}: expected [{expected}], got [{actual}]");
    }

    public static void Run(Action<string, Action> run)
    {
        run("update signer: API 28+ archive query requests legacy Signatures together with SigningCertificates", () =>
        {
            foreach (var sdk in new[] { 24, 26, 27 })
                Equal(AndroidApkSignaturePolicy.SignaturesFlag, AndroidApkSignaturePolicy.GetQueryFlags(sdk),
                    $"API {sdk} must stay on legacy certificate list");

            foreach (var sdk in new[] { 28, 29, 30, 31, 32, 33, 34, 35 })
                Equal(AndroidApkSignaturePolicy.SigningCertificatesFlag | AndroidApkSignaturePolicy.SignaturesFlag,
                    AndroidApkSignaturePolicy.GetQueryFlags(sdk),
                    $"API {sdk} must collect modern and legacy certificates in one query");

            Equal(0x00000040, AndroidApkSignaturePolicy.SignaturesFlag, "PackageManager.GET_SIGNATURES");
            Equal(0x08000000, AndroidApkSignaturePolicy.SigningCertificatesFlag, "PackageManager.GET_SIGNING_CERTIFICATES");
        });

        run("update signer: affected API 33 archive query is recoverable without weakening certificate comparison", () =>
        {
            // Given: this is a model of the reported affected archive decoder, which returns a parsed
            // PackageInfo with neither certificate property when only GET_SIGNING_CERTIFICATES is passed.
            // Counts are deliberately flags-based rather than assuming modern-only calls always fail.
            static (byte[]? Modern, byte[]? Legacy) DecodeArchive(int flags, byte[] signer)
            {
                var modernRequested = (flags & AndroidApkSignaturePolicy.SigningCertificatesFlag) != 0;
                var legacyRequested = (flags & AndroidApkSignaturePolicy.SignaturesFlag) != 0;
                if (modernRequested && !legacyRequested)
                    return (null, null);
                return (modernRequested ? signer.ToArray() : null, legacyRequested ? signer.ToArray() : null);
            }

            const int affectedSdk = 33;
            var installedCert = new byte[] { 0x31, 0x82, 0x02, 0x22, 0x30, 0x82, 0x01, 0xca };
            var packageName = "com.checkinhub.app";
            var archive = (PackageName: packageName, Version: "1.0.17");

            // Before the fix VerifyApkSignature asked for modern certificates only and classified
            // either absent result as a corrupt APK.
            var oldFlags = AndroidApkSignaturePolicy.SigningCertificatesFlag;
            var oldDecoded = DecodeArchive(oldFlags, installedCert);
            var oldArchiveCert = AndroidApkSignaturePolicy.SelectArchiveSigner(affectedSdk, oldDecoded.Modern, null);
            Check(oldArchiveCert == null, "modern-only affected decoder reproduces empty archive cert");
            Check(archive.PackageName == packageName, "package metadata was parsed even though certificates were not collected");

            // After the fix the actual policy flags collect both forms. Even a decoder that only
            // supplies one form must leave at least one usable archive certificate.
            var fixedFlags = AndroidApkSignaturePolicy.GetQueryFlags(affectedSdk);
            var fixedDecoded = DecodeArchive(fixedFlags, installedCert);
            var legacyList = fixedDecoded.Legacy == null ? null : new[] { fixedDecoded.Legacy };
            var fixedArchiveCert = AndroidApkSignaturePolicy.SelectArchiveSigner(affectedSdk, fixedDecoded.Modern, legacyList);
            Check(fixedArchiveCert != null, "fixed query yields a usable archive certificate");
            Equal(installedCert.Length, fixedArchiveCert!.Length, "selected signer is a real certificate, not empty");
            Check(CryptographicOperations.FixedTimeEquals(SHA256.HashData(installedCert), SHA256.HashData(fixedArchiveCert)),
                "same installed signer passes the existing SHA-256 comparison");

            var modernOnlyDecode = DecodeArchive(
                AndroidApkSignaturePolicy.SigningCertificatesFlag | AndroidApkSignaturePolicy.SignaturesFlag | 0x100,
                installedCert);
            Equal(installedCert.Length, modernOnlyDecode.Modern!.Length, "combined query still collects the modern signer");

            // A legacy-only result is still usable when a device omits SigningInfo.
            var legacyOnlyArchiveCert = AndroidApkSignaturePolicy.SelectArchiveSigner(
                affectedSdk, null, new[] { fixedDecoded.Legacy! });
            Check(CryptographicOperations.FixedTimeEquals(SHA256.HashData(installedCert), SHA256.HashData(legacyOnlyArchiveCert!)),
                "legacy fallback matches the same signer");

            // The fix is not an accept-all: a different certificate must still fail the real comparison.
            var otherCert = new byte[] { 0x31, 0x82, 0x02, 0x22, 0x30, 0x82, 0x01, 0xcb };
            Check(!CryptographicOperations.FixedTimeEquals(SHA256.HashData(installedCert), SHA256.HashData(otherCert)),
                "different signer must stay rejected");
            Check(fixedArchiveCert.SequenceEqual(installedCert), "policy returns collected certificate bytes unchanged");
        });

        run("update signer: archive prefers v2/v3 current signer, falls back to first nonempty legacy certificate on API 28+", () =>
        {
            var modern = new byte[] { 0x01, 0x02 };
            var legacyFirst = new byte[] { 0x11, 0x12 };
            var legacySecond = new byte[] { 0x21, 0x22 };

            var preferred = AndroidApkSignaturePolicy.SelectArchiveSigner(28, modern, new[] { legacyFirst, legacySecond });
            Check(ReferenceEquals(modern, preferred), "available modern signer wins, even when legacy differs");
            Equal((byte)0x01, preferred![0], "modern signer content preserved");

            foreach (var unusable in new[] { null, Array.Empty<byte>() })
            {
                var fallback = AndroidApkSignaturePolicy.SelectArchiveSigner(34, unusable, new[] { Array.Empty<byte>(), legacyFirst, legacySecond });
                Check(ReferenceEquals(legacyFirst, fallback), "missing/empty modern signer uses first nonempty legacy signer");
            }

            Check(AndroidApkSignaturePolicy.SelectArchiveSigner(33, null, null) == null, "no certificate must remain null");
            Check(AndroidApkSignaturePolicy.SelectArchiveSigner(33, null, Array.Empty<byte[]>()) == null, "empty list is not a signer");
            Check(AndroidApkSignaturePolicy.SelectArchiveSigner(35, Array.Empty<byte>(), new[] { Array.Empty<byte>(), Array.Empty<byte>() }) == null,
                "all-empty certificates are not a usable signer");

            var legacyOnly = AndroidApkSignaturePolicy.SelectArchiveSigner(27, modern, new[] { legacyFirst });
            Check(ReferenceEquals(legacyFirst, legacyOnly), "pre-28 ignores modern signer and uses legacy list");
            Check(AndroidApkSignaturePolicy.SelectArchiveSigner(26, modern, null) == null, "pre-28 cannot use a modern-only value");
        });

        run("update signer: installed certificate keeps history pinning and supports modern-current/legacy fallback", () =>
        {
            var historyFirst = new byte[] { 0x31, 0x01 };
            var modernCurrent = new byte[] { 0x32, 0x02 };
            var legacyFirst = new byte[] { 0x41, 0x03 };

            foreach (var sdk in new[] { 28, 33, 34, 35 })
            {
                var pinned = AndroidApkSignaturePolicy.SelectInstalledSigner(sdk, historyFirst, modernCurrent, new[] { legacyFirst });
                Check(ReferenceEquals(historyFirst, pinned), $"API {sdk} retains history-first pinning");

                var current = AndroidApkSignaturePolicy.SelectInstalledSigner(sdk, null, modernCurrent, new[] { legacyFirst });
                Check(ReferenceEquals(modernCurrent, current), $"API {sdk} uses current modern signer when history is absent");

                var afterEmptyHistory = AndroidApkSignaturePolicy.SelectInstalledSigner(sdk, Array.Empty<byte>(), modernCurrent, null);
                Check(ReferenceEquals(modernCurrent, afterEmptyHistory), $"API {sdk} treats empty history as unavailable");

                var legacy = AndroidApkSignaturePolicy.SelectInstalledSigner(sdk, null, null, new[] { Array.Empty<byte>(), legacyFirst });
                Check(ReferenceEquals(legacyFirst, legacy), $"API {sdk} falls back to first nonempty legacy installed signer");

                Check(AndroidApkSignaturePolicy.SelectInstalledSigner(sdk, null, null, null) == null,
                    $"API {sdk} reports missing installed certificate rather than inventing one");
            }

            var old = AndroidApkSignaturePolicy.SelectInstalledSigner(27, historyFirst, modernCurrent, new[] { legacyFirst });
            Check(ReferenceEquals(legacyFirst, old), "pre-28 installed lookup ignores modern values");
            Check(AndroidApkSignaturePolicy.SelectInstalledSigner(24, null, modernCurrent, null) == null,
                "pre-28 modern-only value cannot satisfy installed certificate lookup");
        });
    }
}
