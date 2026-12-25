using Xunit;
using System.Text.Json.Nodes;
using Chorus.Core.Configuration;
using Chorus.Core.Models;
using Chorus.Core.Parsing;

namespace Chorus.Core.Tests;

public class EndpointProviderTests
{
    private const string Config = """
    {
      "providers": [
        { "type": "inline", "tag": "tg1",
          "outbounds": [
            { "type": "socks", "tag": "🇯🇵JP-socks", "server": "127.0.0.1", "server_port": 1080, "version": "5", "detour": "前置组" },
            { "type": "shadowsocks", "tag": "🇺🇸US-ss", "server": "127.0.0.1", "server_port": 8388, "method": "aes-256-gcm", "password": "x", "detour": "前置组" }
          ],
          "endpoints": [
            { "type": "openvpn-client", "tag": "🇩🇪DE-ovpn", "server": "127.0.0.1", "server_port": 443, "network": "tcp",
              "username": "u", "password": "p", "tls": { "certificate": ["ca"] }, "detour": "前置组" }
          ] },
        { "type": "remote", "tag": "sub", "url": "https://example.com/sub", "update_interval": "24h" }
      ],
      "endpoints": [
        { "type": "masque-client", "tag": "MASQUE-1", "server": "162.159.198.2", "server_port": 443, "version": 3,
          "address": ["172.16.0.2/32"], "warp": { "enabled": true, "private_key": "k", "peer_public_key": "p" } }
      ],
      "outbounds": [
        { "type": "urltest", "tag": "前置组", "outbounds": ["MASQUE-1"] },
        { "type": "urltest", "tag": "JP 日本", "use_all_providers": true, "include": "🇯🇵" },
        { "type": "loadbalance", "tag": "负载均衡", "use_all_providers": true, "exclude": "^MASQUE", "strategy": "round-robin" },
        { "type": "selector", "tag": "选择代理", "outbounds": ["JP 日本", "负载均衡"] },
        { "type": "direct", "tag": "DIRECT" }
      ]
    }
    """;

    [Fact]
    public void ParsesEndpointsInlineProviderAndRegexGroups()
    {
        var (nodes, groups, errors) = SubscriptionParser.ParseWithGroups(Config);
        Assert.Empty(errors);
        Assert.Equal(4, nodes.Count);
        Assert.Contains(nodes, n => n.Tag == "MASQUE-1" && n.IsEndpoint);
        Assert.Contains(nodes, n => n.Tag == "🇩🇪DE-ovpn" && n.IsEndpoint);
        Assert.Contains(nodes, n => n.Tag == "🇯🇵JP-socks" && !n.IsEndpoint);
        var jp = groups.Single(g => g.Name == "JP 日本");
        Assert.True(jp.UseAllProviders);
        Assert.Equal("🇯🇵", jp.Include);
        var lb = groups.Single(g => g.Name == "负载均衡");
        Assert.Equal("loadbalance", lb.Type);
        Assert.Equal("^MASQUE", lb.Exclude);
    }

    [Fact]
    public void ExtractsRemoteProvidersForPassthrough()
    {
        var routing = SubscriptionParser.ExtractRouting(Config);
        Assert.NotNull(routing?.ProvidersJson);
        Assert.Contains("example.com", routing!.ProvidersJson);
        Assert.DoesNotContain("inline", routing.ProvidersJson);
    }

    [Fact]
    public void GeneratesEndpointsProvidersAndFilteredGroups()
    {
        var (nodes, groups, _) = SubscriptionParser.ParseWithGroups(Config);
        var routing = SubscriptionParser.ExtractRouting(Config);
        var settings = new AppSettings
        {
            Subscriptions =
            [
                new SubscriptionEntry
                {
                    Name = "tg1-sb",
                    Url = "https://example.com/tg1-sb",
                    Nodes = nodes,
                    Groups = groups,
                    ProvidersJson = routing?.ProvidersJson,
                },
            ],
            ActiveSubscriptionUrl = "https://example.com/tg1-sb",
        };
        var config = ConfigGenerator.Build(settings);

        var endpoints = config["endpoints"] as JsonArray;
        Assert.NotNull(endpoints);
        Assert.Equal(2, endpoints!.Count);
        Assert.Contains(endpoints, e => e?["tag"]?.GetValue<string>() == "MASQUE-1"
            && e["warp"]?["enabled"]?.GetValue<bool>() == true);

        var providers = config["providers"] as JsonArray;
        Assert.NotNull(providers);
        Assert.Single(providers!);

        var outbounds = (config["outbounds"] as JsonArray)!;
        var jpInner = outbounds.First(o => o?["tag"]?.GetValue<string>() == "◈ 自动·JP 日本");
        var jpMembers = (jpInner!["outbounds"] as JsonArray)!
            .Select(x => x!.GetValue<string>()).ToList();
        Assert.Equal(["🇯🇵JP-socks"], jpMembers);

        var lb = outbounds.First(o => o?["tag"]?.GetValue<string>() == "负载均衡");
        Assert.Equal("loadbalance", lb!["type"]!.GetValue<string>());
        var lbMembers = (lb["outbounds"] as JsonArray)!
            .Select(x => x!.GetValue<string>()).ToList();
        Assert.DoesNotContain("MASQUE-1", lbMembers);
        Assert.Contains("🇩🇪DE-ovpn", lbMembers);
    }
}
