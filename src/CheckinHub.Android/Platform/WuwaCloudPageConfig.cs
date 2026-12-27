using System.Text.Json;
using System.Text.Json.Serialization;
using Android.Content;
using CheckinHub.Core.Services;

namespace CheckinHub.Android.Platform;

/// <summary>
/// 官方云工具页 DOM 的可变配置（只含公开的选择器/文案/节奏，不含账号或授权）。
/// 2026-12-22 匿名下载到的 tools-940c4e54.js 中，竖屏卡片实际是 div.tool-item（onClick）内含 span.item-name；
/// 登录由官方的 iframe.kr-sdk-iframe 承担。页面改版只改随包 JSON；无法猜测时可落回手动点击与手动粘贴。
/// </summary>
internal sealed class WuwaCloudPageConfig
{
    public int Schema { get; set; } = 1;
    public string EntryUrl { get; set; } = WuwaCloudDefaults.Current.EntryUrl;
    public int PollIntervalMs { get; set; } = 900;
    public int AutoClickWindowMs { get; set; } = 30000;
    public List<WuwaCloudTargetCandidate> TargetCandidates { get; set; } = new();
    public string FallbackLeafSelector { get; set; } = "button, a, [role='button'], div, span, p";
    public string FallbackClickableAncestorSelector { get; set; } = "button, a, [role='button'], div.tool-item";
    public List<string> LoginFrameSelectors { get; set; } = new();

    public static WuwaCloudPageConfig Load(Context context)
    {
        try
        {
            using var stream = context.Assets?.Open("wuwa-cloud-page-config.json");
            if (stream == null) return new WuwaCloudPageConfig();
            using var reader = new StreamReader(stream);
            var parsed = JsonSerializer.Deserialize<WuwaCloudPageConfig>(reader.ReadToEnd(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (parsed == null || parsed.Schema != 1) return new WuwaCloudPageConfig();
            parsed.PollIntervalMs = Math.Clamp(parsed.PollIntervalMs, 500, 5000);
            parsed.AutoClickWindowMs = Math.Clamp(parsed.AutoClickWindowMs, 5000, 120000);
            parsed.TargetCandidates ??= new();
            parsed.LoginFrameSelectors ??= new();
            return parsed;
        }
        catch
        {
            // 随包配置损坏时仍允许用户手动查看官方页面并点击；不放开任意选择器/脚本，也不崩溃。
            return new WuwaCloudPageConfig();
        }
    }
}

internal sealed class WuwaCloudTargetCandidate
{
    public string ContainerSelector { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
}

/// <summary>只读探测 + 点击可见的“唤取记录”卡片；脚本不读取输入框、Cookie、凭据或跨源 iframe 内容。</summary>
internal static class WuwaCloudPageScripts
{
    public static string Probe(WuwaCloudPageConfig config)
    {
        var targets = JsonSerializer.Serialize(config.TargetCandidates);
        var login = JsonSerializer.Serialize(config.LoginFrameSelectors);
        var leaf = JsonSerializer.Serialize(config.FallbackLeafSelector);
        return @"(function(){try{
if(location.protocol!=='https:'||location.hostname!=='mc.kurogames.com')return 0;
if(location.pathname.indexOf('/cloud/')!==0)return 0;
var targets=" + targets + @",login=" + login + @",leaf=" + leaf + @";
function visible(e){if(!e||!e.getBoundingClientRect)return false;var s=getComputedStyle(e);if(!s||s.display==='none'||s.visibility==='hidden'||parseFloat(s.opacity||'1')===0)return false;var r=e.getBoundingClientRect();return r.width>0&&r.height>0;}
function norm(e){return ((e.innerText||e.textContent||'')+'').replace(/\s+/g,' ').trim();}
var logged=false;for(var i=0;i<login.length;i++){try{var f=document.querySelector(login[i]);if(f&&visible(f)){logged=true;break;}}catch(e){}}
var found=false;for(var i=0;i<targets.length&&!found;i++){try{var list=document.querySelectorAll(targets[i].containerSelector);for(var j=0;j<list.length;j++){if(visible(list[j])&&norm(list[j])===targets[i].text){found=true;break;}}}catch(e){}}
if(!found){try{var nodes=document.querySelectorAll(leaf);for(var j=0;j<nodes.length;j++){if(norm(nodes[j])==='唤取记录'&&visible(nodes[j])){found=true;break;}}}catch(e){}}
return 1|(found?2:0)|(logged?4:0);
}catch(e){return 0;}})()";
    }

    public static string Click(WuwaCloudPageConfig config)
    {
        var targets = JsonSerializer.Serialize(config.TargetCandidates);
        var leaf = JsonSerializer.Serialize(config.FallbackLeafSelector);
        var ancestor = JsonSerializer.Serialize(config.FallbackClickableAncestorSelector);
        return @"(function(){try{
if(location.protocol!=='https:'||location.hostname!=='mc.kurogames.com')return false;
var targets=" + targets + @",leaf=" + leaf + @",ancestor=" + ancestor + @";
function visible(e){if(!e||!e.getBoundingClientRect)return false;var s=getComputedStyle(e);if(!s||s.display==='none'||s.visibility==='hidden'||parseFloat(s.opacity||'1')===0)return false;var r=e.getBoundingClientRect();return r.width>0&&r.height>0;}
function norm(e){return ((e.innerText||e.textContent||'')+'').replace(/\s+/g,' ').trim();}
for(var i=0;i<targets.length;i++){try{var list=document.querySelectorAll(targets[i].containerSelector);for(var j=0;j<list.length;j++){var c=list[j];if(visible(c)&&norm(c)===targets[i].text){c.click();return true;}}}catch(e){}}
var best=null;try{var nodes=document.querySelectorAll(leaf);for(var j=0;j<nodes.length;j++){var n=nodes[j];if(norm(n)==='唤取记录'&&visible(n)){if(!best||best.contains(n))best=n;}}}catch(e){}
if(!best)return false;var clickable=null;try{clickable=best.closest(ancestor)}catch(e){}if(!clickable)clickable=best;clickable.click();return true;
}catch(e){return false;}})()";
    }
}
