using System.Text.Json;
using System.Text.Json.Serialization;
using CheckinHub.Core.Models;
using CheckinHub.Core.Security;

namespace CheckinHub.Core.Storage;

/// <summary>账号与设置的本地存储。凭据字段由 <see cref="ISecretProtector"/> 加密后落盘（Windows 默认 DPAPI）。</summary>
public sealed class ProfileStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly string _dataDirectory;
    private readonly ISecretProtector _protector;

    public ProfileStore(string? dataDirectory = null, ISecretProtector? protector = null)
    {
        _protector = protector ?? CreateDefaultProtector();
        _dataDirectory = dataDirectory ?? ResolveDataDirectory();
        Directory.CreateDirectory(_dataDirectory);
    }

    private static ISecretProtector CreateDefaultProtector()
        => OperatingSystem.IsWindows()
            ? new DpapiSecretProtector()
            : throw new PlatformNotSupportedException("非 Windows 平台需要注入 ISecretProtector 以安全保存凭据");

    public string DataDirectory => _dataDirectory;

    private string AccountsPath => Path.Combine(_dataDirectory, "accounts.json");

    private string SettingsPath => Path.Combine(_dataDirectory, "settings.json");

    public AppProfile Load()
    {
        var profile = new AppProfile();

        if (File.Exists(AccountsPath))
        {
            try
            {
                var stored = JsonSerializer.Deserialize<List<StoredAccount>>(
                    File.ReadAllText(AccountsPath), JsonOptions) ?? new List<StoredAccount>();
                foreach (var item in stored)
                {
                    var account = item.ToAccount(_protector);
                    if (account != null)
                        profile.Accounts.Add(account);
                }
            }
            catch (Exception ex)
            {
                TryBackup(AccountsPath, ex);
            }
        }

        if (File.Exists(SettingsPath))
        {
            try
            {
                profile.Settings = JsonSerializer.Deserialize<AppSettings>(
                    File.ReadAllText(SettingsPath), JsonOptions) ?? new AppSettings();
            }
            catch
            {
                profile.Settings = new AppSettings();
            }
        }

        if (string.IsNullOrWhiteSpace(profile.Settings.DeviceId))
            profile.Settings.DeviceId = Guid.NewGuid().ToString().ToUpperInvariant();

        Normalize(profile);
        return profile;
    }

    public void Save(AppProfile profile)
    {
        Normalize(profile);
        var stored = profile.Accounts.Select(account => StoredAccount.From(account, _protector)).ToList();
        WriteAtomic(AccountsPath, JsonSerializer.Serialize(stored, JsonOptions));
        WriteAtomic(SettingsPath, JsonSerializer.Serialize(profile.Settings, JsonOptions));
    }

    /// <summary>
    /// 合并同一社区中身份相同的重复账号（例如重复扫码登录产生的副本），
    /// 保留较新的凭据并合并角色勾选；同时修正旧版本留下的游戏显示名。
    /// </summary>
    private static void Normalize(AppProfile profile)
    {
        var merged = new List<AccountRecord>();
        foreach (var account in profile.Accounts)
        {
            foreach (var role in account.Roles)
            {
                if (account.Community == Community.MiHoYo && role.GameKey == "hyg_cn" && role.Game == "hyg_cn")
                    role.Game = "星布谷地";
            }

            var index = string.IsNullOrWhiteSpace(account.Identity)
                ? -1
                : merged.FindIndex(a => a.Community == account.Community && a.Identity == account.Identity);
            if (index < 0)
            {
                merged.Add(account);
                continue;
            }

            var existing = merged[index];
            AccountRecord primary;
            AccountRecord secondary;
            if (account.CreatedAt >= existing.CreatedAt)
            {
                primary = account;
                secondary = existing;
                merged[index] = primary;
            }
            else
            {
                primary = existing;
                secondary = account;
            }

            if (string.IsNullOrWhiteSpace(primary.DisplayName))
                primary.DisplayName = secondary.DisplayName;
            if (primary.Secrets.Count == 0 && secondary.Secrets.Count > 0)
                primary.Secrets = new Dictionary<string, string>(secondary.Secrets);
            foreach (var pair in secondary.Meta)
            {
                if (!primary.Meta.ContainsKey(pair.Key))
                    primary.Meta[pair.Key] = pair.Value;
            }
            if (secondary.LastCheckinAt.HasValue &&
                (!primary.LastCheckinAt.HasValue || secondary.LastCheckinAt > primary.LastCheckinAt))
            {
                primary.LastCheckinAt = secondary.LastCheckinAt;
                primary.LastCheckinSummary = secondary.LastCheckinSummary;
            }

            foreach (var role in secondary.Roles)
            {
                var same = primary.Roles.FirstOrDefault(r =>
                    (!string.IsNullOrEmpty(role.Uid) && r.Uid == role.Uid &&
                     (string.IsNullOrEmpty(r.GameKey) || string.IsNullOrEmpty(role.GameKey) || r.GameKey == role.GameKey))
                    || (r.Game == role.Game && r.Name == role.Name));
                if (same == null)
                {
                    primary.Roles.Add(role);
                    continue;
                }

                if (string.IsNullOrEmpty(same.GameKey))
                    same.GameKey = role.GameKey;
                if (string.IsNullOrEmpty(same.Region))
                    same.Region = role.Region;
                if (string.IsNullOrEmpty(same.Server))
                    same.Server = role.Server;
                if (string.IsNullOrEmpty(same.Name))
                    same.Name = role.Name;
                same.Selected = same.Selected && role.Selected;
            }
        }

        profile.Accounts = merged;
    }

    private static void WriteAtomic(string path, string content)
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, content);
        if (File.Exists(path))
        {
            try
            {
                File.Replace(temp, path, null, true);
            }
            catch
            {
                File.Move(temp, path, true);
            }
        }
        else
        {
            File.Move(temp, path);
        }
    }

    private static void TryBackup(string path, Exception ex)
    {
        try
        {
            File.Copy(path, path + ".broken-" + DateTime.Now.ToString("yyyyMMddHHmmss"), true);
            File.Delete(path);
            _ = ex;
        }
        catch
        {
            // 忽略：损坏文件无法备份时不影响程序启动
        }
    }

    private static string ResolveDataDirectory()
    {
        var exeDirectory = AppContext.BaseDirectory;
        try
        {
            var portable = Path.Combine(exeDirectory, "data");
            Directory.CreateDirectory(portable);
            var probe = Path.Combine(portable, ".writable");
            File.WriteAllText(probe, "1");
            File.Delete(probe);
            return portable;
        }
        catch
        {
            var fallback = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CheckinHub");
            Directory.CreateDirectory(fallback);
            return fallback;
        }
    }

    private sealed class StoredAccount
    {
        public string Id { get; set; } = string.Empty;

        public Community Community { get; set; }

        public string DisplayName { get; set; } = string.Empty;

        public string Identity { get; set; } = string.Empty;

        public DateTimeOffset CreatedAt { get; set; }

        public DateTimeOffset? LastCheckinAt { get; set; }

        public string LastCheckinSummary { get; set; } = string.Empty;

        public List<RoleInfo> Roles { get; set; } = new();

        /// <summary>加密后的 Base64 凭据（由 ISecretProtector 保护）。</summary>
        public string Secrets { get; set; } = string.Empty;

        public Dictionary<string, string> Meta { get; set; } = new();

        public static StoredAccount From(AccountRecord account, ISecretProtector protector)
        {
            var secretsJson = JsonSerializer.Serialize(account.Secrets, JsonOptions);
            var encrypted = protector.Protect(System.Text.Encoding.UTF8.GetBytes(secretsJson));
            return new StoredAccount
            {
                Id = account.Id,
                Community = account.Community,
                DisplayName = account.DisplayName,
                Identity = account.Identity,
                CreatedAt = account.CreatedAt,
                LastCheckinAt = account.LastCheckinAt,
                LastCheckinSummary = account.LastCheckinSummary,
                Roles = account.Roles,
                Secrets = Convert.ToBase64String(encrypted),
                Meta = account.Meta,
            };
        }

        public AccountRecord? ToAccount(ISecretProtector protector)
        {
            if (string.IsNullOrWhiteSpace(Id))
                return null;

            var account = new AccountRecord
            {
                Id = Id,
                Community = Community,
                DisplayName = DisplayName,
                Identity = Identity,
                CreatedAt = CreatedAt,
                LastCheckinAt = LastCheckinAt,
                LastCheckinSummary = LastCheckinSummary,
                Roles = Roles ?? new List<RoleInfo>(),
                Meta = Meta ?? new Dictionary<string, string>(),
            };

            if (!string.IsNullOrWhiteSpace(Secrets))
            {
                try
                {
                    var plain = protector.Unprotect(Convert.FromBase64String(Secrets));
                    var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(plain, JsonOptions);
                    if (dict != null)
                        account.Secrets = dict;
                }
                catch
                {
                    account.Secrets = new Dictionary<string, string>();
                }
            }

            return account;
        }
    }
}
