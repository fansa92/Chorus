using System.Text.Json.Nodes;
using Chorus.Core.Models;

namespace Chorus.Core.Parsing;

/// <summary>解析订阅内容：支持分享链接列表、Base64 编码的链接列表、sing-box 原生 JSON 配置。</summary>
public static class SubscriptionParser
{
    public static (List<NodeEntry> Nodes, List<string> Errors) Parse(string content)
    {
        var (nodes, _, errors) = ParseWithGroups(content);
        return (nodes, errors);
    }

    /// <summary>解析订阅内容，同时提取 sing-box JSON 订阅里的策略组（selector/urltest）。</summary>
    public static (List<NodeEntry> Nodes, List<ProxyGroup> Groups, List<string> Errors) ParseWithGroups(string content)
    {
        var nodes = new List<NodeEntry>();
        var groups = new List<ProxyGroup>();
        var errors = new List<string>();

        content = content?.Trim() ?? "";
        if (content.Length == 0)
        {
            errors.Add("订阅内容为空");
            return (nodes, groups, errors);
        }

        if (content.StartsWith('{') || content.StartsWith('['))
            return ParseSingBoxJsonWithGroups(content);

        // Clash / Clash Meta 订阅（proxies + proxy-groups）：策略组随节点一起带出来
        if (ClashYamlParser.LooksLikeClash(content))
            return ClashYamlParser.Parse(content);

        var lines = SplitLines(content);
        if (!lines.Any(IsShareLink))
        {
            try { lines = SplitLines(ShareLinkParser.DecodeBase64(content)); }
            catch
            {
                errors.Add("内容既不是分享链接，也不是有效的 Base64");
                return (nodes, groups, errors);
            }
        }

        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#') || line.StartsWith("//")) continue;
            if (!IsShareLink(line))
            {
                errors.Add("无法识别：" + Truncate(line));
                continue;
            }
            if (ShareLinkParser.Parse(line, out var error) is { } node)
                nodes.Add(node);
            else if (error is not null)
                errors.Add(error);
        }
        return (nodes, groups, errors);
    }

    public static (List<NodeEntry> Nodes, List<string> Errors) ParseSingBoxJson(string content)
    {
        var (nodes, _, errors) = ParseSingBoxJsonWithGroups(content);
        return (nodes, errors);
    }

    /// <summary>
    /// 抽出 sing-box JSON 订阅里的 route（仅 rules / rule_set / final）与 dns 段。
    /// 非 JSON 内容返回 null。
    /// </summary>
    public static SubscriptionRouting? ExtractRouting(string content)
    {
        if (string.IsNullOrWhiteSpace(content)) return null;
        var trimmed = content.Trim();
        if (!trimmed.StartsWith('{')) return null;
        try
        {
            if (JsonNode.Parse(trimmed) is not JsonObject root) return null;

            string? routeJson = null;
            if (root["route"] is JsonObject route)
            {
                var trimmedRoute = new JsonObject();
                if (route["rules"] is JsonArray rules) trimmedRoute["rules"] = rules.DeepClone();
                if (route["rule_set"] is JsonArray ruleSets) trimmedRoute["rule_set"] = ruleSets.DeepClone();
                if (route["final"] is JsonValue final) trimmedRoute["final"] = final.DeepClone();
                if (trimmedRoute.Count > 0) routeJson = trimmedRoute.ToJsonString();
            }

            var dnsJson = (root["dns"] as JsonObject)?.ToJsonString();
            // remote/local provider 原样透传（inline 的节点已在解析阶段展开为普通节点）
            string? providersJson = null;
            if (root["providers"] is JsonArray providers)
            {
                var remote = new JsonArray();
                foreach (var item in providers)
                    if (item is JsonObject po
                        && GetString(po, "type")?.ToLowerInvariant() is "remote" or "local")
                        remote.Add(po.DeepClone());
                if (remote.Count > 0) providersJson = remote.ToJsonString();
            }
            // 未知顶层段透传：http_clients / certificate_providers / services / 额外 inbounds
            string? extraJson = null;
            var extra = new JsonObject();
            foreach (var key in new[] { "http_clients", "certificate_providers", "services" })
                if (root[key] is JsonArray arr && arr.Count > 0)
                    extra[key] = arr.DeepClone();
            if (root["inbounds"] is JsonArray inbounds)
            {
                var kept = new JsonArray();
                foreach (var item in inbounds.OfType<JsonObject>())
                {
                    var type = GetString(item, "type") ?? "";
                    if (type is "mixed" or "tun") continue; // Chorus 自己生成，避免冲突
                    kept.Add(item.DeepClone());
                }
                if (kept.Count > 0) extra["inbounds"] = kept;
            }
            if (extra.Count > 0) extraJson = extra.ToJsonString();

            if (routeJson is null && dnsJson is null && providersJson is null && extraJson is null)
                return null;
            return new SubscriptionRouting(routeJson, dnsJson, providersJson, extraJson);
        }
        catch
        {
            // 订阅内容异常时不影响节点/策略组的解析
            return null;
        }
    }

    /// <summary>
    /// 解析 sing-box JSON 订阅：提取节点与策略组。功能性出站（direct/block/dns）忽略。
    /// 顶层 outbounds / endpoints、inline provider 里的 outbounds / endpoints 都会展开；
    /// 字段模型覆盖不了的协议（masque/openvpn/openconnect/ikev2/socks 等）以原始 JSON 保留。
    /// </summary>
    public static (List<NodeEntry> Nodes, List<ProxyGroup> Groups, List<string> Errors) ParseSingBoxJsonWithGroups(string content)
    {
        var nodes = new List<NodeEntry>();
        var groups = new List<ProxyGroup>();
        var errors = new List<string>();
        try
        {
            var root = JsonNode.Parse(content);
            if (root is JsonArray arr)
            {
                CollectOutbounds(arr, nodes, groups, errors);
            }
            else if (root is JsonObject obj)
            {
                if (obj["outbounds"] is JsonArray outbounds)
                    CollectOutbounds(outbounds, nodes, groups, errors);
                if (obj["endpoints"] is JsonArray endpoints)
                    CollectEndpoints(endpoints, nodes);
                if (obj["providers"] is JsonArray providers)
                {
                    foreach (var item in providers)
                    {
                        if (item is not JsonObject provider) continue;
                        if (GetString(provider, "type")?.ToLowerInvariant() != "inline") continue;
                        if (provider["outbounds"] is JsonArray pOut)
                            CollectOutbounds(pOut, nodes, groups, errors);
                        if (provider["endpoints"] is JsonArray pEnd)
                            CollectEndpoints(pEnd, nodes);
                    }
                }
                if (nodes.Count == 0 && groups.Count == 0)
                    errors.Add("JSON 中没有可用的 outbounds / endpoints / providers 节点");
            }
            else
            {
                errors.Add("JSON 中没有 outbounds 数组");
            }
        }
        catch (Exception ex)
        {
            errors.Add("解析 sing-box JSON 失败：" + ex.Message);
        }
        return (nodes, groups, errors);
    }

    private static void CollectOutbounds(
        JsonArray outbounds, List<NodeEntry> nodes, List<ProxyGroup> groups, List<string> errors)
    {
        foreach (var item in outbounds)
        {
            if (item is not JsonObject outbound) continue;
            var type = GetString(outbound, "type")?.ToLowerInvariant();
            if (type is "direct" or "block" or "dns") continue;
            if (type is "selector" or "urltest" or "fallback" or "loadbalance")
            {
                if (FromGroup(outbound, type) is { } group)
                    groups.Add(group);
                continue;
            }
            if (IsSupportedProxyType(type) && FromOutbound(outbound) is { } node)
            {
                nodes.Add(node);
                continue;
            }
            // 其余协议（socks/http/shadowtls/naive 等）原样保留，交给核心校验
            if (FromRaw(outbound, isEndpoint: false) is { } raw)
                nodes.Add(raw);
            else
                errors.Add($"不支持的出站类型：{type ?? "?"}（{GetString(outbound, "tag") ?? "未命名"}，已跳过）");
        }
    }

    private static void CollectEndpoints(JsonArray endpoints, List<NodeEntry> nodes)
    {
        foreach (var item in endpoints)
        {
            if (item is not JsonObject endpoint) continue;
            if (FromRaw(endpoint, isEndpoint: true) is { } raw)
                nodes.Add(raw);
        }
    }

    /// <summary>把原生 outbound/endpoint 原样存为节点（渲染时 DeepClone 并同步 tag）。</summary>
    private static NodeEntry? FromRaw(JsonObject o, bool isEndpoint)
    {
        var type = GetString(o, "type")?.ToLowerInvariant();
        var tag = GetString(o, "tag");
        if (string.IsNullOrWhiteSpace(type) || string.IsNullOrWhiteSpace(tag)) return null;
        var server = GetString(o, "server") ?? "";
        var port = 0;
        if (o["server_port"] is JsonValue pv) pv.TryGetValue<int>(out port);
        return new NodeEntry
        {
            Protocol = type,
            Tag = tag,
            Server = server,
            ServerPort = port,
            RawJson = o.ToJsonString(),
            IsEndpoint = isEndpoint,
        };
    }

    /// <summary>从 selector/urltest 出站提取策略组。成员列表原样保留，由 ConfigGenerator 负责解析引用。</summary>
    private static ProxyGroup? FromGroup(JsonObject o, string type)
    {
        var name = GetString(o, "tag");
        if (string.IsNullOrWhiteSpace(name)) return null;
        var members = new List<string>();
        if (o["outbounds"] is JsonArray list)
            members.AddRange(list.Select(x => x?.GetValue<string>()).Where(s => !string.IsNullOrEmpty(s))!);
        return new ProxyGroup
        {
            Name = name,
            // 渲染层只有 selector / urltest 两种：fallback 归到 urltest（自动挑可用节点）
            Type = type switch
            {
                "selector" => "selector",
                "loadbalance" => "loadbalance",
                _ => "urltest",
            },
            Members = members,
            Default = GetString(o, "default"),
            Url = GetString(o, "url"),
            Interval = GetString(o, "interval"),
            Include = GetString(o, "include"),
            Exclude = GetString(o, "exclude"),
            UseAllProviders = GetBool(o, "use_all_providers"),
            Strategy = GetString(o, "strategy"),
        };
    }

    private static NodeEntry? FromOutbound(JsonObject o)
    {
        var type = GetString(o, "type")?.ToLowerInvariant();
        var tag = GetString(o, "tag") ?? "";
        if (type is null or "direct" or "block" or "dns" or "selector" or "urltest") return null;
        var server = GetString(o, "server");
        var port = 0;
        if (o["server_port"] is JsonValue pv) pv.TryGetValue<int>(out port);
        if (string.IsNullOrWhiteSpace(server) || port is < 1 or > 65535) return null;

        var node = new NodeEntry
        {
            // shadowsocks 归一为内部通用的 "ss"
            Protocol = type == "shadowsocks" ? "ss" : type,
            Tag = tag,
            Server = server,
            ServerPort = port,
            Uuid = GetString(o, "uuid"),
            Password = GetString(o, "password"),
            Method = GetString(o, "method"),
            Security = GetString(o, "security"),
            Flow = GetString(o, "flow"),
        };
        if (o["alter_id"] is JsonValue av)
        {
            var alterId = 0;
            if (av.TryGetValue<int>(out alterId)) node.AlterId = alterId;
        }

        if (o["tls"] is JsonObject tls)
        {
            node.Tls = type is "trojan" or "hysteria2" || GetBool(tls, "enabled");
            node.Sni = GetString(tls, "server_name");
            node.Insecure = GetBool(tls, "insecure");
            if (tls["alpn"] is JsonArray alpn)
                node.Alpn = string.Join(",", alpn.Select(x => x?.GetValue<string>()).Where(s => !string.IsNullOrEmpty(s)));
            if (tls["utls"] is JsonObject utls && GetBool(utls, "enabled"))
                node.Fingerprint = GetString(utls, "fingerprint");
            if (tls["reality"] is JsonObject reality && GetBool(reality, "enabled"))
            {
                node.RealityPublicKey = GetString(reality, "public_key");
                node.RealityShortId = GetString(reality, "short_id");
            }
        }
        else if (type is "trojan" or "hysteria2")
        {
            node.Tls = true;
        }

        if (o["transport"] is JsonObject transport)
        {
            node.Transport = GetString(transport, "type");
            node.Path = GetString(transport, "path");
            node.ServiceName = GetString(transport, "service_name");
            if (transport["headers"] is JsonObject headers)
                node.Host = GetString(headers, "Host") ?? GetString(headers, "host");
            if (transport["host"] is JsonArray hostArray)
                node.Host = string.Join(",", hostArray.Select(x => x?.GetValue<string>()).Where(s => !string.IsNullOrEmpty(s)));
        }

        if (o["obfs"] is JsonObject obfs && GetBool(obfs, "enabled"))
            node.ObfsPassword = GetString(obfs, "password");

        if (string.IsNullOrWhiteSpace(node.Tag)) node.Tag = $"{node.Server}:{node.ServerPort}";
        return node;
    }

    private static bool IsShareLink(string line) =>
        ShareLinkParser.SupportedSchemes.Any(s => line.StartsWith(s, StringComparison.OrdinalIgnoreCase));

    /// <summary>ConfigGenerator 支持的代理出站类型（含 sing-box JSON 与分享链接里的别名）。</summary>
    private static readonly string[] SupportedProxyTypes =
    [
        "vmess", "vless", "trojan", "ss", "shadowsocks", "hysteria2", "hy2", "anytls",
    ];

    private static bool IsSupportedProxyType(string? type) =>
        type is not null && SupportedProxyTypes.Contains(type);

    private static string[] SplitLines(string content) =>
        content.Split('\n').Select(l => l.TrimEnd('\r')).ToArray();

    private static string? GetString(JsonObject node, string property) =>
        node[property] is JsonValue value && value.TryGetValue<string>(out var s) ? s : null;

    private static bool GetBool(JsonObject node, string property) =>
        node[property] is JsonValue value && value.TryGetValue<bool>(out var b) && b;

    private static string Truncate(string text) => text.Length <= 60 ? text : text[..60] + "…";
}
