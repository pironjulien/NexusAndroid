using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using NexusAndroid.Tests.Engine;

namespace NexusAndroid.Tests;

/// <summary>Which phone helper a read goes to: scripted helpers behind the forwards of two phones, on the loopback.</summary>
public sealed class PhoneHelperTests : IDisposable
{
    private readonly Phones adb = new();
    private readonly AndroidQuery query;
    public PhoneHelperTests() => query = new(adb) { HelperFolder = Path.Join(TestPaths.Root, "phone-helper-" + Guid.NewGuid().ToString("N")) };
    public void Dispose() => adb.Dispose();

    private sealed class Phones() : AdbClient("fixture-adb.exe", ConnectionFixtureState.New()), IDisposable
    {
        private readonly ConcurrentDictionary<int, TcpListener> helpers = [];
        private string launched = "", token = "";
        public string Current = "", Listing = "";
        public int PushesLost, Launches;
        public readonly List<string> Commands = [];
        public override DeviceInfo? PickDevice() => new(SelectedSerial = Current, "device", "Fixture", true);
        public override (string Stdout, string Stderr) RunAdb(string arguments, int timeoutMs = 15000)
        {
            Commands.Add(arguments);
            if (arguments == "forward --list")
                return (Listing, "");
            if (arguments.StartsWith("push ", StringComparison.Ordinal) && PushesLost-- > 0)
                throw new IOException("adb: error: failed to copy: device offline");
            if (arguments.StartsWith("forward --remove tcp:", StringComparison.Ordinal))
                Listing = string.Join('\n', Listing.Split('\n').Where(line => !line.Contains(arguments[17..] + " ", StringComparison.Ordinal)));
            return arguments.StartsWith("forward tcp:0 ", StringComparison.Ordinal) ? (Forward(Current, launched, token).ToString(CultureInfo.InvariantCulture), "") : ("", "");
        }
        public override string Shell(string command, int timeoutMs = 15000)
        {
            var start = Regex.Match(command, @"NexusQuery (\S+) 600 ([0-9a-f]{32})");
            (launched, token) = (start.Groups[1].Value, start.Groups[2].Value);
            Launches++;
            return "";
        }
        /// <summary>A helper that refuses every read with the serial of its phone, and its forward.</summary>
        public int Forward(string serial, string name, string secret)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            helpers[port] = listener;
            Listing += $"{serial} tcp:{port} localabstract:{name}\n";
            _ = Task.Run(() =>
            {
                try
                {
                    while (true)
                    {
                        using var client = listener.AcceptTcpClient();
                        var stream = client.GetStream();
                        _ = stream.Read(new byte[4096]);
                        stream.Write([.. "NXQ2"u8, .. Text(secret), 0, 0, 0, 1, .. Text(serial)]);
                    }
                }
                catch (Exception e) when (e is SocketException or IOException or ObjectDisposedException or InvalidOperationException) {/* helper ended */}
            });
            return port;
        }
        private static byte[] Text(string value)
        {
            var length = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(length, value.Length);
            return [.. length, .. Encoding.ASCII.GetBytes(value)];
        }
        /// <summary>The helpers stop as after ten idle minutes; adb keeps their forwards.</summary>
        public void EndHelpers()
        {
            foreach (var helper in helpers.Values)
                helper.Stop();
        }
        public void Dispose() => EndHelpers();
    }

    private string Answering(string phone)
    {
        adb.Current = adb.SelectedSerial = phone;
        return Assert.Throws<IOException>(() => query.Screen(false)).Message;
    }

    [Fact]
    public void AFailedStartOnOnePhoneNeverLeavesTheHelperOfTheOther()
    {
        Assert.EndsWith("refused: PHONE-A", Answering("PHONE-A"));
        adb.PushesLost = 1;
        Assert.Contains("failed to copy", Answering("PHONE-B"));
        Assert.EndsWith("refused: PHONE-B", Answering("PHONE-B"));
    }

    [Fact]
    public void ASerialThatEndsAnotherOneIsNotTakenForIt()
    {
        Answering("110.0.0.5:5555");
        Assert.EndsWith("refused: 10.0.0.5:5555", Answering("10.0.0.5:5555"));
        // Its own helper is still adopted, without another start.
        Assert.EndsWith("refused: 110.0.0.5:5555", Answering("110.0.0.5:5555"));
        Assert.Equal(2, adb.Launches);
    }

    [Fact]
    public void TheForwardsOfEndedHelpersAreRemoved()
    {
        for (var pause = 0; pause < 3; pause++)
        {
            Assert.EndsWith("refused: PHONE-A", Answering("PHONE-A"));
            adb.EndHelpers();
        }
        Assert.Equal(3, adb.Launches);
        Assert.Equal(2, adb.Commands.Count(c => c.StartsWith("forward --remove", StringComparison.Ordinal)));
        Assert.Single(adb.Listing.Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }
}
