using System.Collections.Generic;
using System.Text.Json.Nodes;
using NexusAndroid;
using Xunit;

namespace NexusAndroid.Tests;

/// <summary>MCP 2026-07-28 helpers: era detection, header checks, stateless answers.</summary>
public sealed class StatelessMcpTests
{
    private static JsonObject Request(string method, string? version = "2026-07-28", string? name = null)
    {
        var meta = new JsonObject();
        if (version is not null)
            meta[StatelessMcp.MetaVersion] = version;
        var parameters = new JsonObject { ["_meta"] = meta };
        if (name is not null)
            parameters["name"] = name;
        return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = parameters };
    }

    [Fact]
    public void InitializeEraRequestsHaveNoVersion()
    {
        Assert.Null(StatelessMcp.RequestedVersion(Request("tools/list", version: null)));
        Assert.Equal("2026-07-28", StatelessMcp.RequestedVersion(Request("tools/list")));
    }

    [Theory]
    [InlineData("2026-07-28", "tools/call", "look", null)]
    [InlineData("2025-11-25", "tools/call", "look", "MCP-Protocol-Version")]
    [InlineData("2026-07-28", "tools/list", "look", "Mcp-Method")]
    [InlineData("2026-07-28", "tools/call", "act", "Mcp-Name")]
    [InlineData("2026-07-28", "tools/call", "=?base64?bG9vaw==?=", null)]
    public void HeadersMustRepeatTheBody(string version, string method, string name, string? refused)
    {
        var headers = new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase)
        {
            ["mcp-protocol-version"] = version,
            ["mcp-method"] = method,
            ["mcp-name"] = name,
        };
        var why = StatelessMcp.Mismatch(Request("tools/call", name: "look"), "2026-07-28", headers);
        if (refused is null)
            Assert.Null(why);
        else
            Assert.StartsWith(refused, why);
    }

    [Fact]
    public void AnswersCarryResultTypeAndToolFreshness()
    {
        var response = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["result"] = new JsonObject { ["tools"] = new JsonArray() } };
        StatelessMcp.Complete(response, "tools/list");
        var result = response["result"]!;
        Assert.Equal("complete", result["resultType"]!.ToString());
        Assert.Equal("public", result["cacheScope"]!.ToString());
        Assert.Equal("nexus-android", result["_meta"]![StatelessMcp.MetaServerInfo]!["name"]!.ToString());
        var error = StatelessMcp.Error(1, -32601, "Method not found");
        StatelessMcp.Complete(error, "x");
        Assert.Null(error["result"]);
    }

    [Fact]
    public void UnsupportedVersionNamesTheSupportedOnes()
    {
        var error = StatelessMcp.Unsupported(1, "2099-01-01")["error"]!;
        Assert.Equal(StatelessMcp.UnsupportedProtocolVersion, error["code"]!.GetValue<int>());
        Assert.Equal("2099-01-01", error["data"]!["requested"]!.ToString());
        Assert.Equal(StatelessMcp.Supported.Length, error["data"]!["supported"]!.AsArray().Count);
    }

    /// <summary>On stdin too: server/discover announces 2026-07-28 there, so its requests get stateless answers.</summary>
    [Fact]
    public void StdioAnswersStatelessRequestsAsAnnounced()
    {
        var server = new McpServer("fixture-adb.exe");
        foreach (var method in new[] { "server/discover", "tools/list" })
        {
            var result = server.AnswerStdio(Request(method))!["result"]!;
            Assert.Equal("complete", result["resultType"]!.ToString());
            Assert.Equal("nexus-android", result["_meta"]![StatelessMcp.MetaServerInfo]!["name"]!.ToString());
        }
        var unsupported = server.AnswerStdio(Request("tools/list", version: "2099-01-01"))!["error"]!;
        Assert.Equal(StatelessMcp.UnsupportedProtocolVersion, unsupported["code"]!.GetValue<int>());
        Assert.Equal(-32601, server.AnswerStdio(Request("ping"))!["error"]!["code"]!.GetValue<int>());
        // An initialize-era client keeps the answers of its revision.
        Assert.Null(server.AnswerStdio(Request("tools/list", version: null))!["result"]!["resultType"]);
        Assert.NotNull(server.AnswerStdio(Request("ping", version: null))!["result"]);
    }
}
