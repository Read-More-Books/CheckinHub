using CheckinHub.Core.Models;

namespace CheckinHub.Core.Adapters;

/// <summary>
/// 官方社区已提供的账号 + 密码登录能力。实现了该接口的社区在「添加账号」菜单里会出现「账号密码登录」。
/// 密码只用于本次官方登录请求，不写入账号记录、日志或任何本地偏好。
/// </summary>
public interface IPasswordLoginAdapter
{
    bool SupportsPasswordLogin { get; }

    /// <summary>用官方账号与密码登录，成功后返回可保存的账号（含官方下发的会话凭据）。</summary>
    Task<AccountRecord> LoginByPasswordAsync(string account, string password, CancellationToken cancellationToken);
}
