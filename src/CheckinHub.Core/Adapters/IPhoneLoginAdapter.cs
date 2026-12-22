using CheckinHub.Core.Models;

namespace CheckinHub.Core.Adapters;

/// <summary>
/// 手机号 + 短信验证码登录能力。实现了该接口的社区在「添加账号」菜单里会出现「手机号登录」。
/// </summary>
public interface IPhoneLoginAdapter
{
    /// <summary>发送短信前是否必须先完成极验滑块（库街区需要，森空岛不需要）。</summary>
    bool RequiresCaptcha { get; }

    /// <summary>发送短信验证码。captchaJson 仅当 <see cref="RequiresCaptcha"/> 为 true 时需要，
    /// 内容为极验 getValidate() 返回的 JSON：lot_number / captcha_output / pass_token / gen_time。</summary>
    Task<PhoneLoginSession> SendPhoneCodeAsync(string phone, string? captchaJson, CancellationToken cancellationToken);

    /// <summary>用短信验证码完成登录，返回已填充昵称与角色的账号。</summary>
    Task<AccountRecord> LoginByPhoneAsync(PhoneLoginSession session, string code, CancellationToken cancellationToken);
}

/// <summary>一次手机号登录会话：手机号 + 发送短信时使用的设备标识。</summary>
public sealed class PhoneLoginSession
{
    public string Phone { get; init; } = string.Empty;

    /// <summary>本次登录使用的设备码（库街区 devCode / 森空岛 dId）。</summary>
    public string DeviceCode { get; init; } = string.Empty;

    /// <summary>库街区网页端（H5）登录使用的 distinct_id；为空时退回 DeviceCode。</summary>
    public string DistinctId { get; init; } = string.Empty;

    /// <summary>米游社通行证发码返回的 action_type，登录时必须原样带回。</summary>
    public string ActionType { get; init; } = string.Empty;

    public DateTimeOffset ExpiresAt { get; init; } = DateTimeOffset.Now.AddMinutes(10);
}

/// <summary>
/// 平台返回的风控滑块挑战（例如米游社 X-Rpc-Aigis 响应头）。
/// 界面层拿到后弹出官方极验组件，完成后把验证结果 JSON 字符串返回给适配器。
/// </summary>
public sealed class PhoneCaptchaChallenge
{
    public string SessionId { get; init; } = string.Empty;

    public int MmtType { get; init; }

    /// <summary>极验初始化数据（JSON 字符串，v3 含 gt/challenge，v4 含 gt/risk_type）。</summary>
    public string DataJson { get; init; } = "{}";

    /// <summary>来源平台标识。</summary>
    public string Provider { get; init; } = string.Empty;
}
