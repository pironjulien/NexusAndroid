using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using NexusAndroid.Tests.Connection;

namespace NexusAndroid.Tests;

/// <summary>Two phones on ADB at once (the registered one and another): before the device argument, every call went to
/// the registered phone and the other could not be reached at all.</summary>
public sealed class MultiDeviceTests
{
    private const string Boot = "00000000-0000-0000-0000-000000000002";

    private static FakeAdb TwoPhones()
    {
        var adb = new FakeAdb { State = new JsonObject { ["serialno"] = "MY-HARDWARE", ["usb"] = "MY-USB" } };
        adb.Devices = [new("MY-USB", "device", "Fixture", true), new("OTHER-USB", "device", "Fixture", true)];
        adb.Ids["MY-USB"] = "MY-HARDWARE";
        adb.Ids["OTHER-USB"] = "OTHER-HARDWARE";
        adb.Names["MY-USB"] = "Main Phone";
        adb.Names["OTHER-USB"] = "Redmi A5";
        return adb;
    }

    [Fact]
    public void ANamedPhoneIsUsedForItsCallThenTheRegisteredPhoneComesBack()
    {
        var adb = TwoPhones();
        var before = adb.State.ToJsonString();
        var other = adb.ResolveDevice("redmi a5");
        Assert.Equal("OTHER-USB", other?.Serial);
        Assert.Equal("Redmi A5", other?.Name);
        adb.RequestedSerial = other!.Serial;
        Assert.True(adb.EnsureDevice());
        Assert.Equal("OTHER-USB", adb.SelectedSerial);
        // Its identity proof is accepted for this call and never replaces the registered phone.
        Assert.True(adb.EnsureDevice());
        adb.AcceptStatusObservation("OTHER-USB", "OTHER-HARDWARE", Boot);
        adb.RequestedSerial = null;
        Assert.True(adb.EnsureDevice());
        Assert.Equal("MY-USB", adb.SelectedSerial);
        Assert.Equal(before, adb.State.ToJsonString());
        Assert.Equal(0, adb.Saves);
    }

    [Fact]
    public void NamingTheRegisteredPhoneKeepsItsUsualRoute()
    {
        var adb = TwoPhones();
        Assert.Null(adb.ResolveDevice("Main Phone"));
        Assert.Null(adb.ResolveDevice(""));
        Assert.Null(adb.ResolveDevice(null));
    }

    [Fact]
    public void AnUnknownOrAmbiguousNameIsRefusedNeverGuessed()
    {
        var adb = TwoPhones();
        adb.Names["MY-USB"] = "Redmi Note";
        var none = Assert.Throws<IOException>(() => adb.ResolveDevice("pixel"));
        Assert.Contains("No connected phone matches", none.Message);
        Assert.Contains("Redmi A5", none.Message);
        var several = Assert.Throws<IOException>(() => adb.ResolveDevice("redmi"));
        Assert.Contains("Several phones match", several.Message);
        Assert.Null(adb.SelectedSerial);
        Assert.Equal(0, adb.Saves);
        // Its exact serial still names one.
        Assert.Equal("OTHER-USB", adb.ResolveDevice("OTHER-USB")?.Serial);
    }

    [Fact]
    public void TheSamePhoneOverUsbAndWifiIsOnePhoneUsbFirst()
    {
        var adb = TwoPhones();
        adb.Devices.Add(new("192.0.2.9:40000", "device", "Fixture", false));
        adb.Ids["192.0.2.9:40000"] = "OTHER-HARDWARE";
        adb.Names["192.0.2.9:40000"] = "Redmi A5";
        Assert.Equal("OTHER-USB", adb.ResolveDevice("Redmi A5")?.Serial);
    }

    [Fact]
    public void ARequestedPhoneThatLeftIsNeverReplacedByAnother()
    {
        var adb = TwoPhones();
        adb.RequestedSerial = "OTHER-USB";
        adb.Devices.RemoveAll(d => d.Serial == "OTHER-USB");
        var error = Assert.Throws<IOException>(() => adb.EnsureDevice());
        Assert.Contains("no longer connected", error.Message);
        Assert.Null(adb.SelectedSerial);
    }

    [Fact]
    public void AnAccordGivenForOnePhoneNeverActsOnAnother()
    {
        string Token(Action run) => Regex.Match(Assert.Throws<NativeSafety.GuardRefusal>(run).Message, "accord=([0-9a-f]{48})").Groups[1].Value;
        NativeSafety.Device.Value = "Redmi A5 (OTHER-USB)";
        try
        {
            var refusal = Assert.Throws<NativeSafety.GuardRefusal>(() => NativeSafety.Require(new JsonObject(), "send message to Bob", outward: true));
            Assert.Contains("on phone Redmi A5 (OTHER-USB)", refusal.Message);
            var token = Token(() => NativeSafety.Require(new JsonObject(), "send message to Bob", outward: true));
            NativeSafety.Device.Value = null;
            // The same words on the registered phone: the token does not apply, a new agreement is asked.
            Assert.NotEqual(token, Token(() => NativeSafety.Require(new JsonObject { ["confirm"] = true, ["accord"] = token }, "send message to Bob", outward: true)));
            NativeSafety.Device.Value = "Redmi A5 (OTHER-USB)";
            var again = Token(() => NativeSafety.Require(new JsonObject(), "send message to Bob", outward: true));
            NativeSafety.Require(new JsonObject { ["confirm"] = true, ["accord"] = again }, "send message to Bob", outward: true);
        }
        finally { NativeSafety.Device.Value = null; }
    }

    [Fact]
    public void EveryToolTakesTheDeviceArgument()
    {
        foreach (var tool in NativeSchemas.Tools().OfType<JsonObject>())
        {
            var name = tool["name"]!.ToString();
            Assert.NotNull(tool["inputSchema"]?["properties"]?["device"]);
            var args = new JsonObject { ["device"] = "Redmi A5" };
            foreach (var required in tool["inputSchema"]?["required"]?.AsArray() ?? [])
                args[required!.ToString()] = Sample(tool["inputSchema"]!["properties"]![required.ToString()]!.AsObject());
            NativeSchemas.Validate(name, args);
            args["device"] = "";
            Assert.Throws<ArgumentException>(() => NativeSchemas.Validate(name, args));
        }
    }

    [Fact]
    public void ALookOnOnePhoneNeverTargetsAnother()
    {
        var phone = new Engine.ConfiguredPhone(new JsonObject
        {
            ["xml"] = "<hierarchy><node text='Open' content-desc='' resource-id='open' package='com.example.app' class='android.widget.Button' bounds='[100,1500][500,1600]' enabled='true' clickable='true'/></hierarchy>",
            ["shell"] = new JsonObject(),
        });
        var adb = new TwoPhoneAdb(phone);
        var engine = new NativeEngine(adb, phone, Path.Join(TestPaths.Root, "multi-device-" + Guid.NewGuid().ToString("N")), () => new Engine.ConfiguredControl(phone));
        engine.Execute("look", new JsonObject());
        JsonObject Tap(string? device) => new() { ["steps"] = new JsonArray(new JsonObject { ["do"] = "tap", ["target"] = "[1]" }), ["device"] = device };
        // The [1] of the registered phone's look, sent to the other phone: refused there, nothing typed or tapped.
        var crossed = engine.Execute("act", Tap("Redmi A5")).ToJsonString();
        Assert.Contains("look again", crossed);
        Assert.DoesNotContain(adb.Sent, s => s.Serial == "other-device" && s.Command.Replace("'", "").StartsWith("input ", StringComparison.Ordinal));
        // Its own look makes its [1] valid, on that phone only.
        engine.Execute("look", new JsonObject { ["device"] = "Redmi A5" });
        engine.Execute("act", Tap("Redmi A5"));
        Assert.Contains(adb.Sent, s => s.Serial == "other-device" && s.Command.Replace("'", "") == "input tap 300 1550");
        // Back to the registered phone without naming it: its own look still stands.
        adb.Sent.Clear();
        engine.Execute("act", Tap(null));
        Assert.Contains(adb.Sent, s => s.Serial == "fixture-device" && s.Command.Replace("'", "") == "input tap 300 1550");
    }

    [Fact]
    public void AnUnknownDeviceStopsTheCallBeforeAnyCommand()
    {
        var phone = new Engine.ConfiguredPhone(new JsonObject { ["xml"] = "<hierarchy/>", ["shell"] = new JsonObject() });
        var adb = new TwoPhoneAdb(phone);
        var engine = new NativeEngine(adb, phone, Path.Join(TestPaths.Root, "multi-device-" + Guid.NewGuid().ToString("N")), () => new Engine.ConfiguredControl(phone));
        var error = Assert.Throws<IOException>(() => engine.Execute("settings", new JsonObject { ["name"] = "wifi", ["value"] = "off", ["device"] = "Pixel" }));
        Assert.Contains("Main Phone", error.Message);
        Assert.Empty(adb.Sent);
    }

    /// <summary>Two phones on one fixture screen: the registered one and "Redmi A5", each command recorded with the
    /// phone it was sent to.</summary>
    private sealed class TwoPhoneAdb(Engine.ConfiguredPhone phone) : AdbClient("fixture-adb.exe", Engine.ConnectionFixtureState.New())
    {
        private readonly Engine.ConfiguredAdb inner = new(phone);
        public readonly List<(string? Serial, string Command)> Sent = [];
        public override List<DeviceInfo> GetDevices() => [new("fixture-device", "device", "Fixture Phone", true), new("other-device", "device", "Other Phone", true)];
        public override bool EnsureDevice() => PickDevice() is not null;
        public override DeviceInfo? PickDevice()
        {
            SelectedSerial = RequestedSerial ?? "fixture-device";
            return GetDevices().Single(d => d.Serial == SelectedSerial);
        }
        public override (string Stdout, string Stderr) RunHost(string arguments, int timeoutMs = 15000)
        {
            var main = arguments.Split(' ')[1] == "fixture-device";
            return ((main ? "fixture-hardware" : "other-hardware") + "\n@@NEXUS-NAME@@\n" + (main ? "Main Phone" : "Redmi A5") + "\n@@NEXUS-NAME@@\n\n@@NEXUS-NAME@@\nX1\n", "");
        }
        public override string Shell(string command, int timeoutMs = 15000)
        {
            Sent.Add((SelectedSerial, command));
            return inner.Shell(command, timeoutMs);
        }
        public override (string Stdout, string Stderr) RunAdb(string arguments, int timeoutMs = 15000)
        {
            Sent.Add((SelectedSerial, arguments));
            return inner.RunAdb(arguments, timeoutMs);
        }
        public override (string Stdout, string Stderr) RunAdbArgs(IReadOnlyList<string> arguments, int timeoutMs = 15000)
        {
            Sent.Add((SelectedSerial, string.Join(' ', arguments)));
            return inner.RunAdbArgs(arguments, timeoutMs);
        }
        public override byte[] ExecOut(string command, int timeoutMs = 15000)
        {
            Sent.Add((SelectedSerial, command));
            return inner.ExecOut(command, timeoutMs);
        }
    }

    private static JsonNode? Sample(JsonObject schema) => schema["enum"] is JsonArray choices ? choices[0]?.DeepClone()
        : schema["type"]?.ToString() switch { "array" => new JsonArray(), "integer" or "number" => 1, "boolean" => true, "object" => new JsonObject(), _ => "x" };
}
