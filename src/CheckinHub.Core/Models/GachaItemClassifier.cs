namespace CheckinHub.Core.Models;

/// <summary>
/// 抽卡展示语义词：仅根据官方池编号 / 物品类型归类，不按名称猜角色或武器。
/// UI 用 Character 冷蓝、Weapon/LightCone/WEngine 暖金；混合池返回 Unspecified，让单条记录按 ItemType 分类。
/// </summary>
public static class GachaItemClassifier
{
    public static BannerPoolType FromPool(string? gameKey, string? poolType)
    {
        var normalized = GachaGameCatalog.NormalizePoolType(gameKey ?? string.Empty, poolType ?? string.Empty);
        return gameKey switch
        {
            "genshin" => normalized switch
            {
                "301" => BannerPoolType.Character,
                "302" => BannerPoolType.Weapon,
                _ => BannerPoolType.Unspecified,
            },
            "hsr" => normalized switch
            {
                "11" => BannerPoolType.Character,
                "12" => BannerPoolType.LightCone,
                _ => BannerPoolType.Unspecified,
            },
            "zzz" => normalized switch
            {
                "2001" or "12001" => BannerPoolType.Character,
                "3001" or "13001" => BannerPoolType.WEngine,
                _ => BannerPoolType.Unspecified,
            },
            "wuwa" => normalized switch
            {
                "1" or "3" or "8" or "10" or "12" => BannerPoolType.Character,
                "2" or "4" or "9" or "11" or "13" => BannerPoolType.Weapon,
                _ => BannerPoolType.Unspecified,
            },
            // v3.7：方舟记录全部是干员；终末地角色/武器池可通过物品类型区分，池 ID 只作辅助。
            "arknights" => BannerPoolType.Character,
            "endfield" => normalized.StartsWith("weapon", StringComparison.OrdinalIgnoreCase)
                          || normalized.StartsWith("wepon", StringComparison.OrdinalIgnoreCase)
                          || normalized.StartsWith("rerun_wpn_", StringComparison.OrdinalIgnoreCase)
                ? BannerPoolType.Weapon
                : normalized.StartsWith("special", StringComparison.OrdinalIgnoreCase)
                  || normalized.StartsWith("standard", StringComparison.OrdinalIgnoreCase)
                  || normalized.StartsWith("beginner", StringComparison.OrdinalIgnoreCase)
                  || normalized.StartsWith("joint", StringComparison.OrdinalIgnoreCase)
                  || normalized.StartsWith("rerun_chr_", StringComparison.OrdinalIgnoreCase)
                  || normalized.StartsWith("char_", StringComparison.OrdinalIgnoreCase)
                    ? BannerPoolType.Character
                    : BannerPoolType.Unspecified,
            _ => BannerPoolType.Unspecified,
        };
    }

    public static bool IsCharacter(BannerPoolType kind) => kind == BannerPoolType.Character;

    public static bool IsWeapon(BannerPoolType kind)
        => kind is BannerPoolType.Weapon or BannerPoolType.LightCone or BannerPoolType.WEngine;

    public static BannerPoolType FromRecord(string? gameKey, string? poolType, string? itemType)
    {
        var byPool = FromPool(gameKey, poolType);
        if (byPool != BannerPoolType.Unspecified) return byPool;
        var type = (itemType ?? string.Empty).Trim().ToLowerInvariant();
        if (type.Length == 0) return BannerPoolType.Unspecified;
        if (type.Contains("武器", StringComparison.Ordinal) || type.Contains("光锥", StringComparison.Ordinal)
            || type.Contains("音擎", StringComparison.Ordinal) || type.Contains("weapon", StringComparison.Ordinal)
            || type.Contains("lightcone", StringComparison.Ordinal) || type.Contains("light cone", StringComparison.Ordinal)
            || type.Contains("w-engine", StringComparison.Ordinal) || type.Contains("wengine", StringComparison.Ordinal))
            return BannerPoolType.Weapon;
        if (type.Contains("角色", StringComparison.Ordinal) || type.Contains("人物", StringComparison.Ordinal)
            || type.Contains("代理", StringComparison.Ordinal) || type.Contains("character", StringComparison.Ordinal)
            || type.Contains("agent", StringComparison.Ordinal))
            return BannerPoolType.Character;
        return BannerPoolType.Unspecified;
    }
}