using CheckinHub.Core.Adapters;
using CheckinHub.Core.Models;

namespace CheckinHub.Core.Services;

public sealed class CheckinService
{
    private readonly AdapterRegistry _registry;

    public CheckinService(AdapterRegistry registry)
    {
        _registry = registry;
    }

    public async Task<IReadOnlyList<CheckinOutcome>> RunAccountAsync(
        AccountRecord account, CancellationToken cancellationToken)
    {
        ICommunityAdapter adapter;
        try
        {
            adapter = _registry.Get(account.Community);
        }
        catch (Exception ex)
        {
            return new[]
            {
                new CheckinOutcome
                {
                    AccountId = account.Id,
                    Community = account.Community,
                    AccountName = account.DisplayName,
                    Success = false,
                    Message = ex.Message,
                },
            };
        }

        try
        {
            var outcomes = await adapter.CheckinAsync(account, cancellationToken);
            account.LastCheckinAt = DateTimeOffset.Now;
            account.LastCheckinSummary = Summarize(outcomes);
            return outcomes;
        }
        catch (Exception ex)
        {
            account.LastCheckinAt = DateTimeOffset.Now;
            account.LastCheckinSummary = "签到异常：" + ex.Message;
            return new[]
            {
                new CheckinOutcome
                {
                    AccountId = account.Id,
                    Community = account.Community,
                    AccountName = account.DisplayName,
                    Success = false,
                    Message = "签到异常：" + ex.Message,
                },
            };
        }
    }

    public static string Summarize(IReadOnlyList<CheckinOutcome> outcomes)
    {
        if (outcomes.Count == 0)
            return "无签到结果";

        var success = outcomes.Count(o => o.Success);
        var already = outcomes.Count(o => o.AlreadySigned);
        if (success == outcomes.Count)
            return already == outcomes.Count ? $"{success} 项已签到" : $"{success} 项成功";

        var failed = outcomes.Count - success;
        return $"{success} 成功 / {failed} 失败";
    }
}
