namespace CheckinHub.Core.Security;

/// <summary>凭据加密保护抽象。Windows 使用 DPAPI，Android 使用 Android Keystore（AES-GCM）。</summary>
public interface ISecretProtector
{
    byte[] Protect(byte[] plain);

    byte[] Unprotect(byte[] cipher);
}

/// <summary>Windows DPAPI 默认实现。</summary>
public sealed class DpapiSecretProtector : ISecretProtector
{
    public byte[] Protect(byte[] plain) => Dpapi.Protect(plain);

    public byte[] Unprotect(byte[] cipher) => Dpapi.Unprotect(cipher);
}
