using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Chorus.Core.Models;

namespace Chorus.Core.Configuration;

/// <summary>
/// 用户自定义层：自定义规则（进程/域名）、自定义 DNS、覆写配置、订阅未知顶层段透传。
/// 全部在 ConfigGenerator 生成末尾应用，覆写（OverrideJson）是最后一步，深合并覆盖一切。
/// </summary>
public static class Customization
{
    /// <summary>Clash API secret 为空时生成随机值，避免本机其他程序/局域网裸连 API。返回是否改动。</summary>
    public static bool EnsureApiSecret(AppSettings settings)
    {
        if (!string.IsNullOrWhiteSpace(settings.ClashApiSecret)) return false;
        settings.ClashApiSecret = Convert.ToHexString(RandomNumberGenerator.GetBytes(16))
            .ToLowerInvariant();
        return true;
    }

    /// <summary>
    /// 订阅未知顶层段透传：http_clients / certificate_providers / services 原样带入，
    /// inbounds 只带 Chorus 自己不生成的（mixed/tun 除外，避免端口与标签冲突）。
    /// </summary>
    public static void ApplyExtraTopLevel(JsonObject config, AppSettings settings)
    {
        foreach (var sub in settings.EffectiveSubscriptions())
        {
            if (string.IsNullOrWhiteSpace(sub.ExtraTopLevelJson)) continue;
            try
            {
                if (JsonNode.Parse(sub.ExtraTopLevelJson) is not JsonObject extra) continue;
                foreach (var key in new[] { "http_clients", "certificate_providers", "services" })
                    if (extra[key] is JsonArray arr && arr.Count > 0)
                        config[key] = arr.DeepClone();
                if (extra["inbounds"] is JsonArray extraInbounds
                    && config["inbounds"] is JsonArray inbounds)
                {
                    var tags = inbounds.OfType<JsonObject>()
                        .Select(o => o["tag"]?.GetValue<string>())
                        .ToHashSet(StringComparer.Ordinal);
                    foreach (var item in extraInbounds.OfType<JsonObject>())
                    {
                        var type = item["type"]?.GetValue<string>() ?? "";
                        var tag = item["tag"]?.GetValue<string>();
                        if (type is "mixed" or "tun") continue;
                        if (tag is not null && !tags.Add(tag)) continue;
                        inbounds.Add(item.DeepClone());
                    }
                }
            }
            catch
            {
                // 损坏的片段不阻断生成
            }
        }
    }

    /// <summary>自定义规则插到模式规则之后、订阅规则之前，优先级高于订阅分流。</summary>
    public static void ApplyCustomRules(JsonObject config, AppSettings settings)
    {
        if (settings.CustomRules.Count == 0) return;
        if (config["route"] is not JsonObject route) return;
        var rules = route["rules"] as JsonArray ?? new JsonArray();
        route["rules"] = rules;

        var insertAt = 0;
        while (insertAt < rules.Count
               && rules[insertAt] is JsonObject o && o["clash_mode"] is not null)
            insertAt++;

        foreach (var rule in settings.CustomRules)
        {
            if (string.IsNullOrWhiteSpace(rule.Value)
                || string.IsNullOrWhiteSpace(rule.Outbound)) continue;
            var field = rule.Kind switch
            {
                "process" => "process_name",
                "domain" => "domain",
                "domain_suffix" => "domain_suffix",
                "domain_keyword" => "domain_keyword",
                "ip_cidr" => "ip_cidr",
                _ => null,
            };
            if (field is null) continue;
            var outbound = rule.Outbound.Equals("DIRECT", StringComparison.OrdinalIgnoreCase)
                ? "direct"
                : rule.Outbound.Equals("REJECT", StringComparison.OrdinalIgnoreCase)
                    ? "block"
                    : rule.Outbound;
            rules.Insert(insertAt++, new JsonObject
            {
                [field] = new JsonArray(rule.Value.Trim()),
                ["action"] = "route",
                ["outbound"] = outbound,
            });
        }
    }

    /// <summary>自定义 DNS 服务器按 tag 覆盖/追加；CustomDnsFinal 指向存在的服务器时改 final。</summary>
    public static void ApplyCustomDns(JsonObject config, AppSettings settings)
    {
        if (settings.CustomDnsServers.Count == 0
            && string.IsNullOrWhiteSpace(settings.CustomDnsFinal)) return;
        if (config["dns"] is not JsonObject dns) return;
        var servers = dns["servers"] as JsonArray ?? new JsonArray();
        dns["servers"] = servers;

        foreach (var server in settings.CustomDnsServers)
        {
            if (string.IsNullOrWhiteSpace(server.Tag)
                || string.IsNullOrWhiteSpace(server.Type)) continue;
            var obj = new JsonObject
            {
                ["type"] = server.Type.Trim(),
                ["tag"] = server.Tag.Trim(),
            };
            if (!string.IsNullOrWhiteSpace(server.Server))
                obj["server"] = server.Server.Trim();
            if (!string.IsNullOrWhiteSpace(server.Detour)
                && !server.Detour.Equals("direct", StringComparison.OrdinalIgnoreCase))
                obj["detour"] = server.Detour.Trim();

            var existing = servers.OfType<JsonObject>()
                .FirstOrDefault(o => o["tag"]?.GetValue<string>() == server.Tag.Trim());
            if (existing is not null) servers.Remove(existing);
            servers.Add(obj);
        }

        if (!string.IsNullOrWhiteSpace(settings.CustomDnsFinal)
            && servers.OfType<JsonObject>().Any(
                o => o["tag"]?.GetValue<string>() == settings.CustomDnsFinal.Trim()))
            dns["final"] = settings.CustomDnsFinal.Trim();
    }

    /// <summary>
    /// 覆写配置：用户 JSON 与生成配置深合并（对象递归合并，数组/标量整体替换），
    /// 在所有生成步骤之后应用，相当于 Bettbox 的 override。解析失败不阻断生成。
    /// </summary>
    public static string? ApplyOverride(JsonObject config, AppSettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.OverrideJson)) return null;
        try
        {
            if (JsonNode.Parse(settings.OverrideJson) is not JsonObject over)
                return "覆写配置不是 JSON 对象，已忽略";
            DeepMerge(config, over);
            return null;
        }
        catch (Exception ex)
        {
            return "覆写配置解析失败，已忽略：" + ex.Message;
        }
    }

    private static void DeepMerge(JsonObject target, JsonObject over)
    {
        foreach (var (key, value) in over)
        {
            if (value is JsonObject overObj && target[key] is JsonObject targetObj)
                DeepMerge(targetObj, overObj);
            else
                target[key] = value?.DeepClone();
        }
    }
}
