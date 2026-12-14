using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json.Nodes;

namespace NexusAndroid;

/// <summary>MCP 2026-07-28, the stateless revision: no initialize and no Mcp-Session-Id; every request carries its
/// version in params._meta, the MCP-Protocol-Version, Mcp-Method and Mcp-Name headers repeat the body, and
/// server/discover replaces the handshake. Initialize-based clients (Antigravity, older ones) keep their sessions.</summary>
internal static class StatelessMcp
{
    public const string Version = "2026-07-28";
    public const string MetaVersion = "io.modelcontextprotocol/protocolVersion";
    public const string MetaClientInfo = "io.modelcontextprotocol/clientInfo";
    public const string MetaServerInfo = "io.modelcontextprotocol/serverInfo";
    public const int HeaderMismatch = -32020;
    public const int UnsupportedProtocolVersion = -32022;

    /// <summary>Every version this server speaks, newest first (named in an unsupported-version error).</summary>
    public static readonly string[] Supported = [Version, "2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05"];

    /// <summary>Tool list freshness announced to clients: the list only changes with a new version of the engine.</summary>
    public const int ToolsTtlMs = 3_600_000;

    /// <summary>The version a stateless request names in params._meta; null for an initialize-era request.</summary>
    public static string? RequestedVersion(JsonObject request) =>
        request["params"]?["_meta"]?[MetaVersion] is JsonValue value && value.TryGetValue<string>(out var version) ? version : null;

    public static string? ClientName(JsonObject request) => request["params"]?["_meta"]?[MetaClientInfo]?["name"]?.ToString();

    /// <summary>Why the headers do not repeat the body (HTTP 400, HeaderMismatch), or null when they do.</summary>
    public static string? Mismatch(JsonObject request, string version, IReadOnlyDictionary<string, string> headers)
    {
        if (Header(headers, "mcp-protocol-version") != version)
            return "MCP-Protocol-Version header does not match the request's protocol version";
        var method = request["method"]?.ToString();
        if (Header(headers, "mcp-method") != method)
            return "Mcp-Method header does not match the request method";
        if (method is "tools/call" or "prompts/get" && Header(headers, "mcp-name") != request["params"]?["name"]?.ToString())
            return "Mcp-Name header does not match the requested name";
        return null;
    }

    private static string? Header(IReadOnlyDictionary<string, string> headers, string name) =>
        headers.TryGetValue(name, out var value) ? Decode(value) : null;

    /// <summary>Header values that are not plain ASCII travel as =?base64?...?= (UTF-8).</summary>
    internal static string Decode(string value)
    {
        if (!value.StartsWith("=?base64?", StringComparison.Ordinal) || !value.EndsWith("?=", StringComparison.Ordinal) || value.Length < 11)
            return value;
        try
        {
            return Encoding.UTF8.GetString(Convert.FromBase64String(value[9..^2]));
        }
        catch (FormatException)
        {
            return value;
        }
    }

    public static JsonObject Error(JsonNode? id, int code, string message, JsonNode? data = null)
    {
        var error = new JsonObject { ["code"] = code, ["message"] = message };
        if (data is not null)
            error["data"] = data;
        return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id?.DeepClone(), ["error"] = error };
    }

    public static JsonObject Unsupported(JsonNode? id, string requested)
    {
        var supported = new JsonArray();
        foreach (var version in Supported)
            supported.Add((JsonNode)JsonValue.Create(version));
        return Error(id, UnsupportedProtocolVersion, "Unsupported protocol version", new JsonObject { ["supported"] = supported, ["requested"] = requested });
    }

    public static JsonObject ServerInfo() => new() { ["name"] = "nexus-android", ["version"] = Program.Version };

    public static JsonObject Discover(string instructions) => new()
    {
        ["supportedVersions"] = new JsonArray(Version),
        ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
        ["_meta"] = new JsonObject { [MetaServerInfo] = ServerInfo() },
        ["instructions"] = instructions,
        ["ttlMs"] = ToolsTtlMs,
        ["cacheScope"] = "public",
    };

    /// <summary>A stateless answer: resultType on every result, the server named in its _meta, and the tool list's
    /// freshness (ttlMs, cacheScope) on tools/list.</summary>
    public static void Complete(JsonObject response, string? method)
    {
        if (response["result"] is not JsonObject result)
            return;
        result["resultType"] = "complete";
        var meta = result["_meta"] as JsonObject ?? new JsonObject();
        meta[MetaServerInfo] = ServerInfo();
        result["_meta"] = meta;
        if (method == "tools/list")
        {
            result["ttlMs"] = ToolsTtlMs;
            result["cacheScope"] = "public";
        }
    }
}
