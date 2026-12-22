using Android.Security.Keystore;
using CheckinHub.Core.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;
using Java.Security;

namespace CheckinHub.Android.Platform;

/// <summary>
/// Android 平台凭据保护：AES-256-GCM，密钥保存在 Android Keystore 中（不可导出），
/// 替代 Windows 专有的 DPAPI。密文格式：[1 字节版本][12 字节 IV][密文+认证标签]。
/// </summary>
public sealed class AndroidSecretProtector : ISecretProtector
{
    private const string Alias = "checkinhub_credentials_v1";
    private const byte FormatVersion = 1;
    private const string Transformation = "AES/GCM/NoPadding";

    public byte[] Protect(byte[] plain)
    {
        var key = GetOrCreateKey();
        var cipher = Javax.Crypto.Cipher.GetInstance(Transformation)
                     ?? throw new InvalidOperationException("无法创建 AES/GCM 加密器");
        cipher.Init(CipherMode.EncryptMode, key);
        var iv = cipher.GetIV() ?? throw new InvalidOperationException("无法生成 IV");
        var encrypted = cipher.DoFinal(plain) ?? throw new InvalidOperationException("凭据加密失败");
        var result = new byte[1 + iv.Length + encrypted.Length];
        result[0] = FormatVersion;
        Buffer.BlockCopy(iv, 0, result, 1, iv.Length);
        Buffer.BlockCopy(encrypted, 0, result, 1 + iv.Length, encrypted.Length);
        return result;
    }

    public byte[] Unprotect(byte[] cipher)
    {
        if (cipher.Length < 1 + 12 + 16 || cipher[0] != FormatVersion)
            throw new InvalidOperationException("凭据密文格式不受支持");

        var key = GetOrCreateKey();
        var iv = new byte[12];
        Buffer.BlockCopy(cipher, 1, iv, 0, iv.Length);
        var payload = new byte[cipher.Length - 1 - iv.Length];
        Buffer.BlockCopy(cipher, 1 + iv.Length, payload, 0, payload.Length);

        var engine = Javax.Crypto.Cipher.GetInstance(Transformation)
                     ?? throw new InvalidOperationException("无法创建 AES/GCM 解密器");
        engine.Init(CipherMode.DecryptMode, key, new GCMParameterSpec(128, iv));
        return engine.DoFinal(payload) ?? throw new InvalidOperationException("凭据解密失败");
    }

    private static IKey GetOrCreateKey()
    {
        var store = Java.Security.KeyStore.GetInstance("AndroidKeyStore")
                    ?? throw new InvalidOperationException("Android Keystore 不可用");
        store.Load(null, null);
        if (!store.ContainsAlias(Alias))
        {
            var generator = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, "AndroidKeyStore")
                            ?? throw new InvalidOperationException("无法创建 Android Keystore 密钥");
            var spec = new KeyGenParameterSpec.Builder(Alias, KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt)
                .SetBlockModes(KeyProperties.BlockModeGcm)!
                .SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone)!
                .SetKeySize(256)!
                .Build()!;
            generator.Init(spec);
            generator.GenerateKey();
        }

        return (IKey)(store.GetKey(Alias, null)
                      ?? throw new InvalidOperationException("无法读取 Android Keystore 密钥"));
    }
}
