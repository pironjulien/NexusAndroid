using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using NexusAndroid.Tests.Engine;

namespace NexusAndroid.Tests.Typed;

/// <summary>Public MCP contracts and typed (structuredContent) responses of the engine, on configured transports only
/// (former test_native_differential.py). The Python reference engine is gone: its answers were captured once on
/// 30/10/2026 and are frozen below as explicit expectations (contract digests, settings and location values); the
/// other expectations are derived from the reference code (extras.py) with the same local-time formatting.</summary>
public sealed class NativeTypedResponseTests
{
    private static readonly string[] ToolNames =
    [
        "act", "apps", "capture", "checkup", "clipboard", "draft", "files", "functions", "info",
        "launch", "logs", "look", "map", "messages", "notifications", "phone", "settings", "web",
    ];
    private static readonly string[] ContractFields = ["name", "inputSchema", "outputSchema", "annotations"];

    /// <summary>SHA-256 of each tool's {name, inputSchema, outputSchema, annotations} in the Python reference
    /// (json.dumps(sort_keys=True, separators=(",", ":"), ensure_ascii=True)), captured on 30/10/2026.</summary>
    // 1.0.10: every tool takes `device` (several phones on ADB) on purpose.
    private static readonly Dictionary<string, string> ReferenceDigests = new(StringComparer.Ordinal)
    {
        ["look"] = "85fd7c923bae9d26dbef762437917364dd7c0804f185aef75ce6f0ae38c6d68f",
        ["act"] = "d9c4c6dee746e182a3ec5ec5dd90b43aa23c1d824521f01adcbb7d025f8cafcd",
        ["launch"] = "4460d2ec488a394f38dfd476c33f32c8ce1f52e1d56043452b588e541d2203bf",
        ["messages"] = "2794f66c869756f4819c30737ad0a25456da1ffb7de30c29015ae7610021e00b",
        ["draft"] = "3b1d2c52dd7766e64f4bbe9554f9439992f8a1ad248c4bb3ab73239d746fbb3e",
        ["notifications"] = "a69d8e696b97ed3101183aba3874d63194dd6be36a15b5146c4d7c0cbde44295",
        ["files"] = "c753e6250e7784779ea5de732ccefb8a28a027e5c158fe4a34a51cc8d5aa1fcb",
        ["capture"] = "0d7d13b6dff1463534ae984a2c600a977b3748e6d53e554931a829e85b486236",
        // 1.0.2: kind "tool" (the server's own journal) and `failures` added on purpose.
        ["logs"] = "60dc27d4eb3dbcdd827924011194f5c5b73348008892f5a0af85de59729d3550",
        ["clipboard"] = "649a945c65845973201ba23f4c56cf0c09a04886a0e5e3609c93308ff2d0a765",
        ["info"] = "6d14f85269c3e32381f9bc3bf5dec80c223b3fb620d1f96b352cbf1ecdb89978",
        ["settings"] = "0815c3bf4c753ef4ada17b1b77edfe16778a74178e031e6f11e68f96ecdc3acf",
        ["functions"] = "0a207634f0029705085ef0be2903e85cc07aebdb201c79cac341879b9932a9b2",
        ["web"] = "c1584b62b72476a210a57f6c9d10dfb1e0a5a53e9c2e80dbf66581cc9bbbc245",
        ["apps"] = "d08ea58ad2de16cf7fb8e9b9a29c17f0c930af98f657d5b99125eec9c04b73a7",
        ["map"] = "383e503730ea1d14e0e7199b0ce762a44faf7b6d75abe88ae1e8d85ead2c4123",
        ["phone"] = "a4a2edc19bcf1114bd2f8e55a6f010800fcb5a3ca332c63e1d0cf1ea73dbe35f",
        ["checkup"] = "0122ca87c14f9f259ef512aa580a10ca285965dabb779e37147c2012775ebcb2",
    };

    /// <summary>Tools that advertise an outputSchema in the reference; every other tool has none.</summary>
    private static readonly HashSet<string> TypedTools = ["info", "phone", "settings"];

    // ------------------------------------------------------------------ helpers

    private static readonly Lazy<Dictionary<string, JsonObject>> Contracts = new(() =>
    {
        var init = FixtureDriver.Call(new JsonObject
        {
            ["rpc"] = new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 1,
                ["method"] = "initialize",
                ["params"] = new JsonObject { ["protocolVersion"] = "2025-06-18", ["capabilities"] = new JsonObject(), ["clientInfo"] = new JsonObject { ["name"] = "offline-typed", ["version"] = "1" } },
            },
        });
        Assert.Equal("2025-06-18", init["response"]?["result"]?["protocolVersion"]?.ToString());
        var listed = FixtureDriver.Call(new JsonObject { ["rpc"] = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 2, ["method"] = "tools/list", ["params"] = new JsonObject() } });
        var response = listed["response"]!.AsObject();
        Assert.False(response.ContainsKey("error"), response.ToJsonString());
        var tools = response["result"]!["tools"]!.AsArray().Select(t => t!.AsObject()).ToList();
        var result = tools.ToDictionary(t => t["name"]!.ToString(), t => t, StringComparer.Ordinal);
        Assert.Equal(18, tools.Count);
        Assert.Equal(18, result.Count);
        Assert.Equal(ToolNames.Order(StringComparer.Ordinal), result.Keys.Order(StringComparer.Ordinal));
        return result;
    });

    private static JsonObject FixtureCall(string tool, JsonObject args, JsonObject fixture)
    {
        var result = FixtureDriver.Call(tool, args, fixture);
        var response = result["response"]!.AsObject();
        Assert.False(response.ContainsKey("error"), response.ToJsonString());
        Assert.NotEqual(true, response["result"]?["isError"]?.GetValue<bool>());
        return result;
    }

    private static JsonObject Validated(JsonObject result, string tool)
    {
        var response = result["response"]!["result"]!.AsObject();
        Assert.True(response.TryGetPropertyValue("structuredContent", out var structured), $"{tool} omitted its advertised structuredContent");
        var data = structured!.AsObject();
        var schema = Contracts.Value[tool]["outputSchema"]!.AsObject();
        var errors = new List<string>();
        SchemaValidator.Validate(schema, schema, data, "$", errors);
        Assert.True(errors.Count == 0, string.Join("\n", errors.Select(e => tool + " " + e)));
        var text = string.Join("\n", response["content"]!.AsArray().Where(b => b?["type"]?.ToString() == "text").Select(b => b!["text"]!.ToString()));
        Assert.True(data["text"]?.ToString() == text, "Structured and human-readable output disagree");
        return data;
    }

    private static readonly Regex Mutation = new(@"(?:^|[;\s])(?:input|svc|reboot|rm|mkdir)(?:\s|$)|\b(?:settings put|am start|am force-stop|set_dnd|set-location-enabled)\b|--set\b");

    private static void AssertReadOnly(JsonObject result)
    {
        foreach (var command in result["commands"]!.AsArray().Select(c => c!.ToString()))
            Assert.False(Mutation.IsMatch(command.Replace("'", "")), "Read-only call dispatched mutation: " + command);
    }

    private static JsonObject Shell(params (string Key, string Value)[] pairs)
    {
        var shell = new JsonObject();
        foreach (var (key, value) in pairs)
            shell[key] = value;
        return shell;
    }

    private static DateTime Local(long milliseconds) => DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).LocalDateTime;
    private static string IsoSeconds(long milliseconds) => Local(milliseconds).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
    private static string IsoMinutes(long milliseconds) => Local(milliseconds).ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture);

    private static void AssertJson(JsonNode? expected, JsonNode? actual) =>
        Assert.True(JsonNode.DeepEquals(expected, actual), $"expected {expected?.ToJsonString() ?? "null"}\nactual   {actual?.ToJsonString() ?? "null"}");

    // ------------------------------------------------------------------ contracts

    public static TheoryData<string> Tools => new(ToolNames);

    /// <summary>Nested enums, defaults, required, $defs and annotations, without normalization: frozen digest of the
    /// Python reference contract (the native canonical JSON is printed on mismatch).</summary>
    [Theory, MemberData(nameof(Tools))]
    public void AllNativeMcpContractsMatchFrozenReference(string name)
    {
        var tool = Contracts.Value[name];
        var subset = new JsonObject();
        foreach (var field in ContractFields.Where(tool.ContainsKey))
            subset[field] = tool[field]!.DeepClone();
        Assert.Equal(TypedTools.Contains(name), subset.ContainsKey("outputSchema"));
        var canonical = Canonical.Serialize(subset);
        var digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
        Assert.True(digest == ReferenceDigests[name], $"Public MCP contract differs for {name}: {canonical}");
    }

    /// <summary>30/10: `map` returned structuredContent: null, rejected by Claude Code (object expected or field absent).</summary>
    [Fact]
    public void ToolWithoutOutputSchemaOmitsStructuredContent()
    {
        var result = FixtureCall("functions", new JsonObject(), new JsonObject { ["shell"] = Shell(("cmd app_function list-app-functions", "{}")) });
        Assert.False(result["response"]!["result"]!.AsObject().ContainsKey("structuredContent"), result["response"]!["result"]!.ToJsonString());
    }

    // ------------------------------------------------------------------ phone

    public static TheoryData<string, string, bool, bool> PhoneCases()
    {
        var data = new TheoryData<string, string, bool, bool>();
        foreach (var (posture, expected) in new[] { ("CLOSED", "folded"), ("HALF_OPENED", "half-open"), ("OPENED", "open") })
            foreach (var (locked, trusted) in new[] { (false, true), (true, true), (true, false) })
                data.Add(posture, expected, locked, trusted);
        return data;
    }

    [Theory, MemberData(nameof(PhoneCases))]
    public void PhoneTypedStatusFromControlledTransport(string posture, string expected, bool locked, bool trusted)
    {
        var state = "mCurrentFocus=Window{fixture u0 com.example.app/.Main}\nmWakefulness=Awake\n" +
                    $"isKeyguardShowing={(locked ? "true" : "false")}\n" +
                    $"mCommittedState=Optional[DeviceState{{identifier=1, name='{posture}'}}]";
        var result = FixtureCall("phone", new JsonObject(), new JsonObject
        {
            ["state"] = state,
            ["shell"] = Shell(("getprop ro.product.model", "Fixture Fold"), ("getprop ro.build.version.release", "17"),
                ("dumpsys trust", $"(current): deviceLocked={(trusted ? 0 : 1)}"),
                ("cat /proc/sys/kernel/random/boot_id", "00000000-0000-0000-0000-000000000001")),
        });
        var data = Validated(result, "phone");
        var expectedFields = new JsonObject
        {
            ["model"] = "Fixture Fold",
            ["android"] = "17",
            ["serial"] = "fixture-device",
            ["transport"] = "usb",
            ["foreground"] = "com.example.app",
            ["posture"] = expected,
            ["screen_on"] = true,
            ["locked"] = locked,
            ["code_required"] = locked && !trusted,
            ["kept_awake_until"] = null,
            ["rebooted"] = false,
        };
        var actual = new JsonObject();
        foreach (var (key, _) in expectedFields)
        {
            Assert.True(data.TryGetPropertyValue(key, out var value), "missing " + key);
            actual[key] = value?.DeepClone();
        }
        AssertJson(expectedFields, actual);
        AssertReadOnly(result);
    }

    // ------------------------------------------------------------------ settings

    /// <summary>name, shell fixture (JSON), reference text and value (Python extras.setting, captured 30/10/2026).
    /// Missing or unknown Android values keep stable semantics, never an invented value.</summary>
    public static TheoryData<string, string, string, string> SettingCases => new()
    {
        { "wifi", """{"wifi_on": "1"}""", "wifi: on", "on" },
        { "wifi", """{"wifi_on": "0"}""", "wifi: off", "off" },
        { "bluetooth", """{"bluetooth_on": "1"}""", "bluetooth: on", "on" },
        { "data", """{"mobile_data": "0"}""", "data: off", "off" },
        { "location", """{"location_mode": "3"}""", "location: on", "on" },
        { "location", """{"location_mode": "0"}""", "location: off", "off" },
        { "nfc", """{"dumpsys nfc": "mState = on"}""", "nfc: on", "on" },
        { "dnd", """{"zen_mode": "1"}""", "dnd: priority", "priority" },
        { "dnd", """{"zen_mode": "3"}""", "dnd: alarms", "alarms" },
        { "brightness", """{"screen_brightness_mode": "1"}""", "brightness: auto", "auto" },
        { "brightness", """{"screen_brightness_mode": "0", "screen_brightness": "128"}""", "brightness: 50 %", "50 %" },
        { "volume", """{"media_session volume": "volume is 7 in range [2..12]"}""", "volume: 50 % (media)", "50 % (media)" },
        { "wifi", "{}", "wifi: on", "on" },
        { "location", "{}", "location: off", "off" },
        { "dnd", """{"zen_mode": "null"}""", "dnd: ?", "?" },
        { "brightness", "{}", "brightness: ?", "?" },
        { "volume", "{}", "volume: ?", "?" },
    };

    [Theory, MemberData(nameof(SettingCases))]
    public void SettingsTypedReadMatchesReference(string name, string shell, string referenceText, string referenceValue)
    {
        var result = FixtureCall("settings", new JsonObject { ["name"] = name }, new JsonObject { ["shell"] = JsonNode.Parse(shell) });
        var data = Validated(result, "settings");
        AssertJson(new JsonObject { ["name"] = name, ["value"] = referenceValue, ["changed"] = false, ["text"] = referenceText }, data);
        AssertReadOnly(result);
    }

    // ------------------------------------------------------------------ info

    /// <summary>dumpsys location fixture, reference text and location object (Python extras.location, captured 30/10/2026).</summary>
    public static TheoryData<string, string, string> LocationCases => new()
    {
        {
            "7200.00 1000.00\nLocation[gps 48.100000,2.100000 hAcc=5.0 et=+1h59m30s]",
            "Location: 48.100000, 2.100000 (within 5 m), recorded 30 s ago · https://maps.google.com/?q=48.100000,2.100000",
            """{"latitude": 48.1, "longitude": 2.1, "accuracy_m": 5, "age_s": 30, "maps_url": "https://maps.google.com/?q=48.100000,2.100000"}"""
        },
        {
            "7200.00 1000.00\nLocation[gps 48.100000,2.100000 hAcc=5.0 et=+1h30m0s]\nLocation[network 48.200000,2.200000 hAcc=30.0 et=+1h59m30s]",
            "Location: 48.200000, 2.200000 (within 30 m), recorded 30 s ago · https://maps.google.com/?q=48.200000,2.200000",
            """{"latitude": 48.2, "longitude": 2.2, "accuracy_m": 30, "age_s": 30, "maps_url": "https://maps.google.com/?q=48.200000,2.200000"}"""
        },
        { "7200.00 1000.00\n", "No known phone location (location off or never computed).", "null" },
    };

    [Theory, MemberData(nameof(LocationCases))]
    public void InfoLocationTypedResponseMatchesReference(string dump, string text, string location)
    {
        var result = FixtureCall("info", new JsonObject { ["kind"] = "location" }, new JsonObject { ["shell"] = Shell(("cat /proc/uptime; dumpsys location", dump)) });
        var data = Validated(result, "info");
        AssertJson(new JsonObject
        {
            ["kind"] = "location",
            ["text"] = text,
            ["location"] = JsonNode.Parse(location),
            ["calls"] = new JsonArray(),
            ["contacts"] = new JsonArray(),
            ["events"] = new JsonArray(),
        }, data);
        AssertReadOnly(result);
    }

    [Theory]
    [InlineData("1", "incoming")]
    [InlineData("2", "outgoing")]
    [InlineData("3", "missed")]
    [InlineData("4", "voicemail")]
    [InlineData("5", "rejected")]
    [InlineData("6", "blocked")]
    public void InfoCallsPreservesTypedRecordsAndContactResolution(string callType, string expectedType)
    {
        const long timestamp = 1793269800000;
        const string number = "+15550101001";  // synthetic fixture only
        var result = FixtureCall("info", new JsonObject { ["kind"] = "calls", ["limit"] = 1 }, new JsonObject
        {
            ["queries"] = new JsonObject
            {
                ["content://call_log/calls"] = new JsonArray(new JsonObject { ["date"] = timestamp.ToString(CultureInfo.InvariantCulture), ["duration"] = "65", ["type"] = callType, ["number"] = number }),
                ["content://com.android.contacts/phone_lookup/*"] = new JsonArray(new JsonObject { ["display_name"] = "Fixture Contact" }),
            },
        });
        var data = Validated(result, "info");
        AssertJson(new JsonArray(new JsonObject
        {
            ["date"] = IsoSeconds(timestamp),
            ["type"] = expectedType,
            ["who"] = $"Fixture Contact ({number})",
            ["number"] = number,
            ["duration_s"] = 65,
        }), data["calls"]);
        Assert.Equal("calls", data["kind"]?.ToString());
        Assert.Null(data["location"]);
        AssertJson(new JsonArray(), data["contacts"]);
        AssertJson(new JsonArray(), data["events"]);
        Assert.Equal("date DESC LIMIT 1", result["query_calls"]![0]!["sort"]!.ToString());
        AssertReadOnly(result);
    }

    /// <summary>Reference limit range 1..200; expected rows and text derived from extras.calls (missed calls without
    /// number: "private number", no duration).</summary>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(200, 200)]
    [InlineData(201, 200)]
    public void InfoCallsRetainsReferenceLimitRange(int requested, int expectedLimit)
    {
        var dates = Enumerable.Range(0, 200).Select(index => 1793269800000L - index * 60000L).ToList();
        var rows = new JsonArray(dates.Select(date => (JsonNode?)new JsonObject { ["date"] = date.ToString(CultureInfo.InvariantCulture), ["duration"] = "0", ["type"] = "3", ["number"] = "" }).ToArray());
        var kept = dates.Take(expectedLimit).ToList();
        var referenceRows = new JsonArray(kept.Select(date => (JsonNode?)new JsonObject
        {
            ["date"] = IsoSeconds(date),
            ["type"] = "missed",
            ["who"] = "private number",
            ["number"] = "",
            ["duration_s"] = 0,
        }).ToArray());
        var referenceText = "Recent calls:\n" + string.Join("\n", kept.Select(date => Local(date).ToString("dd'/'MM HH':'mm", CultureInfo.InvariantCulture) + " · missed · private number"));
        var result = FixtureCall("info", new JsonObject { ["kind"] = "calls", ["limit"] = requested }, new JsonObject { ["queries"] = new JsonObject { ["content://call_log/calls"] = rows } });
        var data = Validated(result, "info");
        AssertJson(referenceRows, data["calls"]);
        Assert.Equal(referenceText, data["text"]?.ToString());
        Assert.Equal($"date DESC LIMIT {expectedLimit}", result["query_calls"]![0]!["sort"]!.ToString());
        AssertReadOnly(result);
    }

    [Fact]
    public void InfoContactsReturnsNamesNumbersAndDeduplicates()
    {
        var result = FixtureCall("info", new JsonObject { ["kind"] = "contacts", ["query"] = "Fixture Contact" }, new JsonObject
        {
            ["queries"] = new JsonObject
            {
                ["content://com.android.contacts/data/phones/filter/*"] = new JsonArray(
                    new JsonObject { ["display_name"] = "Fixture Contact", ["data1"] = "+15550101001" },
                    new JsonObject { ["display_name"] = "Fixture Contact", ["data1"] = "+1 555 010 1001" },
                    new JsonObject { ["display_name"] = "Fixture Contact", ["data1"] = "+15550101002" }),
            },
        });
        var data = Validated(result, "info");
        AssertJson(new JsonArray(
            new JsonObject { ["name"] = "Fixture Contact", ["number"] = "+15550101001" },
            new JsonObject { ["name"] = "Fixture Contact", ["number"] = "+15550101002" }), data["contacts"]);
        Assert.Equal("contacts", data["kind"]?.ToString());
        Assert.Null(data["location"]);
        AssertJson(new JsonArray(), data["calls"]);
        AssertJson(new JsonArray(), data["events"]);
        AssertReadOnly(result);
    }

    [Fact]
    public void InfoCalendarPreservesRecurringInstancesNullsAndAllDay()
    {
        const long begin = 1793269800000, end = 1793273400000;
        var result = FixtureCall("info", new JsonObject { ["kind"] = "calendar", ["days"] = 3 }, new JsonObject
        {
            ["queries"] = new JsonObject
            {
                ["content://com.android.calendar/instances/when/*"] = new JsonArray(
                    new JsonObject { ["begin"] = begin.ToString(CultureInfo.InvariantCulture), ["end"] = end.ToString(CultureInfo.InvariantCulture), ["allDay"] = "0", ["eventLocation"] = "Fixture Room", ["title"] = "Recurring Fixture" },
                    new JsonObject { ["begin"] = (begin + 86400000).ToString(CultureInfo.InvariantCulture), ["end"] = "NULL", ["allDay"] = "1", ["eventLocation"] = "NULL", ["title"] = "Recurring Fixture" }),
            },
        });
        var data = Validated(result, "info");
        AssertJson(new JsonArray(
            new JsonObject { ["begin"] = IsoMinutes(begin), ["end"] = IsoMinutes(end), ["all_day"] = false, ["title"] = "Recurring Fixture", ["location"] = "Fixture Room" },
            new JsonObject { ["begin"] = IsoMinutes(begin + 86400000), ["end"] = null, ["all_day"] = true, ["title"] = "Recurring Fixture", ["location"] = "" }), data["events"]);
        Assert.Equal("calendar", data["kind"]?.ToString());
        Assert.Null(data["location"]);
        AssertJson(new JsonArray(), data["calls"]);
        AssertJson(new JsonArray(), data["contacts"]);
        var query = result["query_calls"]!.AsArray().Select(c => c!.AsObject()).First(c => c["uri"]!.ToString().Contains("/instances/when/", StringComparison.Ordinal));
        var parts = query["uri"]!.ToString().Split('/');
        var (queryBegin, queryEnd) = (long.Parse(parts[^2], CultureInfo.InvariantCulture), long.Parse(parts[^1], CultureInfo.InvariantCulture));
        Assert.Equal(3 * 86400000L, queryEnd - queryBegin);
        Assert.Equal("begin ASC", query["sort"]!.ToString());
        AssertReadOnly(result);
    }
}

/// <summary>Python json.dumps(sort_keys=True, separators=(",", ":"), ensure_ascii=True) of a JSON tree.</summary>
internal static class Canonical
{
    public static string Serialize(JsonNode? node)
    {
        var builder = new StringBuilder();
        Write(builder, node);
        return builder.ToString();
    }

    private static void Write(StringBuilder builder, JsonNode? node)
    {
        switch (node)
        {
            case null:
                builder.Append("null");
                break;
            case JsonObject obj:
                builder.Append('{');
                var first = true;
                foreach (var (key, value) in obj.OrderBy(p => p.Key, StringComparer.Ordinal))
                {
                    if (!first)
                        builder.Append(',');
                    first = false;
                    String(builder, key);
                    builder.Append(':');
                    Write(builder, value);
                }
                builder.Append('}');
                break;
            case JsonArray array:
                builder.Append('[');
                for (var i = 0; i < array.Count; i++)
                {
                    if (i > 0)
                    {
                        builder.Append(',');
                    }

                    Write(builder, array[i]);
                }
                builder.Append(']');
                break;
            case JsonValue value:
                var element = System.Text.Json.JsonElement.Parse(value.ToJsonString());
                switch (element.ValueKind)
                {
                    case System.Text.Json.JsonValueKind.String:
                        String(builder, element.GetString()!);
                        break;
                    case System.Text.Json.JsonValueKind.True:
                        builder.Append("true");
                        break;
                    case System.Text.Json.JsonValueKind.False:
                        builder.Append("false");
                        break;
                    case System.Text.Json.JsonValueKind.Null:
                        builder.Append("null");
                        break;
                    case System.Text.Json.JsonValueKind.Number:
                        builder.Append(element.TryGetInt64(out var integer) && !element.GetRawText().Contains('.')
                            ? integer.ToString(CultureInfo.InvariantCulture)
                            : PythonFloat(element.GetDouble()));
                        break;
                    default:
                        throw new InvalidOperationException("unexpected JSON value " + element.ValueKind);
                }
                break;
        }
    }

    private static string PythonFloat(double value)
    {
        var text = value.ToString("R", CultureInfo.InvariantCulture);
        return text.Contains('.') || text.Contains('E') ? text : text + ".0";
    }

    private static void String(StringBuilder builder, string text)
    {
        builder.Append('"');
        foreach (var c in text)
        {
            switch (c)
            {
                case '"':
                    builder.Append("\\\"");
                    break;
                case '\\':
                    builder.Append("\\\\");
                    break;
                case '\n':
                    builder.Append("\\n");
                    break;
                case '\r':
                    builder.Append("\\r");
                    break;
                case '\t':
                    builder.Append("\\t");
                    break;
                case '\b':
                    builder.Append("\\b");
                    break;
                case '\f':
                    builder.Append("\\f");
                    break;
                default:
                    if (c < 0x20 || c > 0x7e)
                        builder.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else
                        builder.Append(c);
                    break;
            }
        }
        builder.Append('"');
    }
}

/// <summary>JSON Schema (2020-12) validation for the subset the output schemas use: type, enum, properties, required,
/// additionalProperties, items, anyOf, local $ref (#/$defs/…); annotations (title, description, default) ignored. Any
/// other keyword fails the test, so a schema growing beyond this subset is noticed instead of silently accepted.</summary>
internal static class SchemaValidator
{
    private static readonly HashSet<string> Known = ["type", "enum", "properties", "required", "additionalProperties", "items", "anyOf", "$ref", "$defs", "title", "description", "default"];

    public static void Validate(JsonObject root, JsonObject schema, JsonNode? data, string path, List<string> errors)
    {
        foreach (var (keyword, _) in schema)
            if (!Known.Contains(keyword))
                errors.Add($"{path}: unsupported schema keyword {keyword}");
        if (schema["$ref"] is JsonNode reference)
        {
            var target = reference.ToString();
            if (!target.StartsWith("#/$defs/", StringComparison.Ordinal) || root["$defs"]?[target["#/$defs/".Length..]] is not JsonObject definition)
                errors.Add($"{path}: unresolvable $ref {target}");
            else
                Validate(root, definition, data, path, errors);
        }
        if (schema["anyOf"] is JsonArray anyOf)
        {
            var matched = anyOf.Any(option =>
            {
                var local = new List<string>();
                Validate(root, option!.AsObject(), data, path, local);
                return local.Count == 0;
            });
            if (!matched)
                errors.Add($"{path}: matches no anyOf option ({data?.ToJsonString() ?? "null"})");
        }
        if (schema["type"] is JsonNode type)
        {
            var types = type is JsonArray list ? list.Select(t => t!.ToString()).ToList() : [type.ToString()];
            if (!types.Any(t => IsType(data, t)))
                errors.Add($"{path}: {data?.ToJsonString() ?? "null"} is not of type {string.Join("|", types)}");
        }
        if (schema["enum"] is JsonArray choices && !choices.Any(choice => JsonNode.DeepEquals(choice, data)))
            errors.Add($"{path}: {data?.ToJsonString() ?? "null"} is not one of {choices.ToJsonString()}");
        if (data is JsonObject obj)
        {
            foreach (var required in (schema["required"]?.AsArray() ?? []).Where(r => !obj.ContainsKey(r!.ToString())))
                errors.Add($"{path}: '{required}' is a required property");
            var properties = schema["properties"] as JsonObject;
            foreach (var (key, value) in obj)
            {
                if (properties?[key] is JsonObject property)
                    Validate(root, property, value, path + "." + key, errors);
                else if (schema["additionalProperties"] is JsonValue additional && additional.TryGetValue<bool>(out var allowed) && !allowed)
                    errors.Add($"{path}: additional property '{key}' not allowed");
                else if (schema["additionalProperties"] is JsonObject additionalSchema)
                    Validate(root, additionalSchema, value, path + "." + key, errors);
            }
        }
        if (data is JsonArray array && schema["items"] is JsonObject items)
            for (var i = 0; i < array.Count; i++)
                Validate(root, items, array[i], $"{path}[{i}]", errors);
    }

    private static bool IsType(JsonNode? data, string type)
    {
        if (data is null)
            return type == "null";
        if (data is JsonObject)
            return type == "object";
        if (data is JsonArray)
            return type == "array";
        var element = System.Text.Json.JsonElement.Parse(data.ToJsonString());
        return type switch
        {
            "string" => element.ValueKind == System.Text.Json.JsonValueKind.String,
            "boolean" => element.ValueKind is System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False,
            "number" => element.ValueKind == System.Text.Json.JsonValueKind.Number,
            "integer" => element.ValueKind == System.Text.Json.JsonValueKind.Number && element.TryGetDouble(out var d) && double.IsInteger(d),
            "null" => element.ValueKind == System.Text.Json.JsonValueKind.Null,
            _ => false,
        };
    }
}
