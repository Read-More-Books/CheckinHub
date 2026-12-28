using System.Text.Json.Nodes;

namespace CheckinHub.Core.Models;

/// <summary>官方 wiki 条目的已核对信息：正式名称、官方稀有度与不带星级角标的官方原画；不是用户输入或猜测。</summary>
public sealed record OfficialWikiEntry(string Title, string CleanArtworkUrl, string Kind, int Rarity = 0);
