using CheckinHub.Core.Models;

namespace CheckinHub.Core.Services;

/// <summary>
/// 自动/活动缓存查询的唯一范围选择器：账号至少勾选一个角色才参与；传给适配器的账号只含已勾选角色。
/// 只克隆角色列表用于限定请求；凭据/元数据字典有意与已加载账号共享，使适配器正常的会话续期、设备标识仍能回到原账号，且不改变用户的角色勾选。
/// 网易大神为账号级角色绑定接口，不能按角色过滤，且不提供本应用的体力便笺，故自动范围不含它。
/// </summary>
public static class AccountRefreshScope
{
    public static IReadOnlyList<AccountRecord> Select(IReadOnlyList<AccountRecord> accounts, Community? visibleCommunity = null)
    {
        var result = new List<AccountRecord>();
        foreach (var account in accounts)
        {
            if (visibleCommunity.HasValue && account.Community != visibleCommunity.Value) continue;
            if (account.Community == Community.Netease) continue;
            var roles = account.Roles.Where(r => r.Selected).ToList();
            if (roles.Count == 0) continue;
            result.Add(new AccountRecord
            {
                Id = account.Id,
                Community = account.Community,
                DisplayName = account.DisplayName,
                Identity = account.Identity,
                CreatedAt = account.CreatedAt,
                LastCheckinAt = account.LastCheckinAt,
                LastCheckinSummary = account.LastCheckinSummary,
                Roles = roles,
                // 适配器可能续期 cookie 或记录设备标识；共享引用让这些正常副作用回写原账号而不把未选角色传给提供方。
                Secrets = account.Secrets,
                Meta = account.Meta,
            });
        }
        return result;
    }
}
