using System.Text.Json.Nodes;
using Chorus.Core.Configuration;
using Chorus.Core.Models;
using Chorus.Core.Parsing;
using Xunit;

namespace Chorus.Core.Tests;

public class CustomizationTests
{
    private static AppSettings BaseSettings() => new()
    {
        ClashApiSecret = "test",
        Profile = new Profile
        {
            Nodes = [new NodeEntry { Protocol = "vless", Tag = "US-1", Server = "1.2.3.4", ServerPort = 443, Uuid = "u" }],
        },
    };

    [Fact]
    public void EnsureApiSecret_Generates_When_Empty_And_Keeps_Existing()
    {
        var settings = new AppSettings();
        Assert.True(Customization.EnsureApiSecret(settings));
        Assert.Equal(32, settings.ClashApiSecret.Length);
        var secret = settings.ClashApiSecret;
        Assert.False(Customization.EnsureApiSecret(settings));
        Assert.Equal(secret, settings.ClashApiSecret);
    }

    [Fact]
    public void CustomRules_Inserted_After_Mode_Rules()
    {
        var settings = BaseSettings();
        settings.CustomRules =
        [
            new CustomRule { Kind = "process", Value = "game.exe", Outbound = "DIRECT" },
            new CustomRule { Kind = "domain_suffix", Value = "example.com", Outbound = "REJECT" },
            new CustomRule { Kind = "bogus", Value = "x", Outbound = "DIRECT" },
        ];
        var config = ConfigGenerator.Build(settings);
        var rules = (config["route"]?["rules"] as JsonArray)!.OfType<JsonObject>().ToList();
        Assert.Equal("game.exe", rules[2]["process_name"]?[0]?.GetValue<string>());
        Assert.Equal("direct", rules[2]["outbound"]?.GetValue<string>());
        Assert.Equal("block", rules[3]["outbound"]?.GetValue<string>());
        Assert.Equal(4, rules.Count); // bogus kind dropped
    }

    [Fact]
    public void CustomDns_Overrides_By_Tag_And_Sets_Final()
    {
        var settings = BaseSettings();
        settings.CustomDnsServers =
            [new CustomDnsServer { Type = "https", Tag = "dns-proxy", Server = "1.1.1.1" }];
        settings.CustomDnsFinal = "dns-direct";
        var config = ConfigGenerator.Build(settings);
        var servers = (config["dns"]?["servers"] as JsonArray)!.OfType<JsonObject>().ToList();
        Assert.Equal("1.1.1.1",
            servers.Single(s => s["tag"]?.GetValue<string>() == "dns-proxy")["server"]?.GetValue<string>());
        Assert.Equal("dns-direct", config["dns"]?["final"]?.GetValue<string>());
    }

    [Fact]
    public void Override_Deep_Merges_Last()
    {
        var settings = BaseSettings();
        settings.OverrideJson = """{ "log": { "level": "debug" }, "route": { "final": "direct" } }""";
        var config = ConfigGenerator.Build(settings);
        Assert.Equal("debug", config["log"]?["level"]?.GetValue<string>());
        Assert.True(config["log"]?["timestamp"]?.GetValue<bool>());
        Assert.Equal("direct", config["route"]?["final"]?.GetValue<string>());
        Assert.NotNull(config["route"]?["rules"]); // untouched siblings survive
    }

    [Fact]
    public void ExtraTopLevel_Passthrough_Skips_Mixed_And_Tun()
    {
        const string content = """
        {
          "outbounds": [{ "type": "vless", "tag": "s1", "server": "a.com", "server_port": 443, "uuid": "u" }],
          "http_clients": [{ "tag": "dl", "detour": "s1" }],
          "services": [{ "type": "derp", "tag": "derp-in" }],
          "inbounds": [
            { "type": "mixed", "tag": "mixed-in", "listen_port": 7890 },
            { "type": "socks", "tag": "socks-in", "listen": "127.0.0.1", "listen_port": 1080 }
          ]
        }
        """;
        var routing = SubscriptionParser.ExtractRouting(content);
        Assert.NotNull(routing?.ExtraTopLevelJson);

        var settings = BaseSettings();
        settings.Subscriptions =
        [
            new SubscriptionEntry
            {
                Name = "t", Url = "https://example.com/sub",
                Nodes = [new NodeEntry { Protocol = "vless", Tag = "s1", Server = "a.com", ServerPort = 443, Uuid = "u" }],
                ExtraTopLevelJson = routing!.ExtraTopLevelJson,
            },
        ];
        settings.ActiveSubscriptionUrl = "https://example.com/sub";
        var config = ConfigGenerator.Build(settings);
        Assert.Equal("dl", config["http_clients"]?[0]?["tag"]?.GetValue<string>());
        Assert.Equal("derp-in", config["services"]?[0]?["tag"]?.GetValue<string>());
        var inboundTags = (config["inbounds"] as JsonArray)!.OfType<JsonObject>()
            .Select(o => o["tag"]?.GetValue<string>()).ToList();
        Assert.Contains("socks-in", inboundTags);
        Assert.Equal(1, inboundTags.Count(t => t == "mixed-in"));
    }
}
