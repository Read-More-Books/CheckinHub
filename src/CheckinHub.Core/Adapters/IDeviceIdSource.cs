namespace CheckinHub.Core.Adapters;

/// <summary>
/// 设备指纹（dId）来源。森空岛/鹰角通行证要求 dId 形如 B 开头的真实设备指纹，
/// 由社区参考实现可知可通过打开 https://www.skland.com/ 读取 window.SMSdk.getDeviceId() 获得。
/// </summary>
public interface IDeviceIdSource
{
    Task<string?> GetAsync(CancellationToken cancellationToken);

    void Invalidate();
}
