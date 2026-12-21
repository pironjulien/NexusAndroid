using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using NexusAndroid.Tests.Engine;

namespace NexusAndroid.Tests;

/// <summary>Commands sent through the adb server's socket instead of a new adb.exe, against a scripted server on a free
/// loopback port. The expected texts are those the real adb.exe 37 gave for the same scripted answers.</summary>
public sealed class AdbServerTests
{
    private const string Serial = "fixture-device", Features = "host-serial:" + Serial + ":features", Transport = "host:transport:" + Serial;

    /// <summary>One request read, one answer: OKAY, OKAY and text, FAIL, or whatever the script writes. Connections are
    /// closed when their script ends.</summary>
    private sealed class FakeServer : IDisposable
    {
        private readonly TcpListener listener = new(IPAddress.Loopback, 0);
        public readonly ConcurrentQueue<string> Requests = [];
        public string DeviceFeatures = "cmd,shell_v2,stat_v2";
        public string Devices = "";
        /// <summary>Refusal of a request, null to accept it.</summary>
        public Func<string, string?> Refuse = _ => null;
        /// <summary>Requests after which the connection drops without an answer.</summary>
        public Func<string, bool> Drop = _ => false;
        /// <summary>What an accepted command writes.</summary>
        public Action<NetworkStream> Command = stream => stream.Write(Packet(3, 0));

        public FakeServer()
        {
            listener.Start();
            _ = AcceptAsync();
        }
        public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;
        public void Dispose() => listener.Stop();
        private async Task AcceptAsync()
        {
            try
            {
                while (true)
                {
                    var client = await listener.AcceptTcpClientAsync();
                    _ = Task.Run(() => Serve(client));
                }
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException or InvalidOperationException) { /* test over */ }
        }
        private void Serve(TcpClient client)
        {
            using (client)
                try
                {
                    var stream = client.GetStream();
                    while (true)
                    {
                        var size = new byte[4];
                        stream.ReadExactly(size);
                        var body = new byte[int.Parse(Encoding.ASCII.GetString(size), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture)];
                        stream.ReadExactly(body);
                        var request = Encoding.UTF8.GetString(body);
                        Requests.Enqueue(request);
                        if (Drop(request))
                            return;
                        if (Refuse(request) is { } reason)
                        {
                            stream.Write([.. "FAIL"u8, .. Text(reason)]);
                            return;
                        }
                        stream.Write("OKAY"u8);
                        if (request.StartsWith("host:transport:", StringComparison.Ordinal))
                            continue;
                        if (request.StartsWith("host", StringComparison.Ordinal))
                            stream.Write(Text(request.EndsWith(":features", StringComparison.Ordinal) ? DeviceFeatures : Devices));
                        else
                            Command(stream);
                        return;
                    }
                }
                catch (IOException) { /* the client gave up */ }
        }
        private static byte[] Text(string text) => Encoding.UTF8.GetBytes(Encoding.UTF8.GetByteCount(text).ToString("x4", CultureInfo.InvariantCulture) + text);
    }

    private static byte[] Packet(byte kind, params byte[] data)
    {
        var packet = new byte[5 + data.Length];
        packet[0] = kind;
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(1), data.Length);
        data.CopyTo(packet, 5);
        return packet;
    }

    /// <summary>The real client, its calls to adb.exe recorded instead of started.</summary>
    private sealed class Client : AdbClient
    {
        public readonly List<string> ByAdbExe = [];
        public Client(int port, string serial = Serial) : base("fixture-adb-never-started.exe", ConnectionFixtureState.New())
        {
            Server = new AdbServer(port);
            SelectedSerial = serial;
        }
        public override (string Stdout, string Stderr) RunAdbArgs(IReadOnlyList<string> arguments, int timeoutMs = 15000)
        {
            ByAdbExe.Add(string.Join(' ', arguments));
            return ("by adb.exe", "");
        }
        public override (string Stdout, string Stderr) RunHost(string arguments, int timeoutMs = 15000)
        {
            ByAdbExe.Add(arguments);
            return ("usb-1\tdevice model:By_adb\n", "");
        }
    }

    private static int FreePort()
    {
        using var free = new TcpListener(IPAddress.Loopback, 0);
        free.Start();
        return ((IPEndPoint)free.LocalEndpoint).Port;
    }

    [Fact]
    public void AShellCommandRunsThroughTheServerAsWritten()
    {
        using var server = new FakeServer { Command = s => s.Write([.. Packet(1, "a\n"u8.ToArray()), .. Packet(2, "warning\n"u8.ToArray()), .. Packet(1, "\u001ab\n\n"u8.ToArray()), .. Packet(3, 0)]) };
        var adb = new Client(server.Port);
        const string Command = "echo 'deux  \"espaces\" été 猫'";
        // adb.exe writes each line feed of the phone as a Windows line end; stderr is left out of a success.
        Assert.Equal("a\r\n\u001ab\r\n\r\n", adb.Shell(Command));
        adb.Shell("second");
        Assert.Equal([Features, Transport, "shell,v2,raw:" + Command, Transport, "shell,v2,raw:second"], server.Requests);
        Assert.Empty(adb.ByAdbExe);
    }

    [Fact]
    public void AnExitCodeIsAFailureWithThePhonesWords()
    {
        using var server = new FakeServer { Command = s => s.Write([.. Packet(1, "partial"u8.ToArray()), .. Packet(2, "cmd: Can't find service: x\n"u8.ToArray()), .. Packet(3, 20)]) };
        var adb = new Client(server.Port);
        var error = Assert.Throws<AdbFailure>(() => adb.Shell("cmd x"));
        Assert.Equal("ADB failed (exit 20): cmd: Can't find service: x", error.Message);
        Assert.Equal("unknown service, exit 20", error.Cause);
        Assert.Equal(Serial, adb.SelectedSerial);

        server.Command = s => s.Write([.. Packet(1, "only output"u8.ToArray()), .. Packet(3, 255)]);
        Assert.Equal("ADB failed (exit 255): only output", Assert.Throws<AdbFailure>(() => adb.Shell("x")).Message);
        // An exit code of the phone is not a lost link: its features are not asked again.
        Assert.Single(server.Requests, Features);
    }

    [Fact]
    public void PacketsCutAnywhereAreReadWhole()
    {
        var text = "début é猫😀 fin\n";
        var bytes = Encoding.UTF8.GetBytes(text);
        using var server = new FakeServer
        {
            Command = s =>
            {
                // One character per several packets, and each packet itself in single bytes; an unknown kind is skipped.
                foreach (var part in bytes.Select(b => Packet(1, b)).Append(Packet(9, 1, 2, 3)).Append(Packet(1)).Append(Packet(3, 0)))
                    foreach (var one in part)
                        s.Write([one]);
            },
        };
        Assert.Equal(text.Replace("\n", "\r\n", StringComparison.Ordinal), new Client(server.Port).Shell("x"));
    }

    [Fact]
    public void ALargeOutputIsReadWhole()
    {
        var block = Encoding.ASCII.GetBytes(new string('x', 299_999) + "\n");
        using var server = new FakeServer
        {
            Command = s =>
            {
                for (var i = 0; i < 40; i++)
                    s.Write(Packet(1, block));
                s.Write(Packet(3, 0));
            },
        };
        var output = new Client(server.Port).Shell("dumpsys");
        Assert.Equal(40 * 300_001, output.Length);
        Assert.Equal(40, output.Count(c => c == '\n'));
    }

    [Fact]
    public void BinaryOutputIsUntouched()
    {
        var picture = Enumerable.Range(0, 700_000).Select(i => (byte)(i * 7)).ToArray();
        using var server = new FakeServer { Command = s => s.Write(picture) };
        Assert.Equal(picture, new Client(server.Port).ExecOut("screencap -p"));
        Assert.Equal([Transport, "exec:screencap -p"], server.Requests);
    }

    [Theory]
    [InlineData("device 'fixture-device' not found", "device not found, exit 1")]
    [InlineData("device offline", "offline, exit 1")]
    [InlineData("device unauthorized.\nThis adb server's $ADB_VENDOR_KEYS is not set", "unauthorized, exit 1")]
    [InlineData("more than one device/emulator", "several devices, exit 1")]
    public void AnUnreachableDeviceKeepsAdbsWordsAndCause(string words, string cause)
    {
        foreach (var refused in new[] { Features, Transport })
        {
            using var server = new FakeServer { Refuse = request => request == refused ? words : null };
            var adb = new Client(server.Port);
            var error = Assert.Throws<AdbFailure>(() => adb.Shell("input tap 1 2"));
            Assert.StartsWith("ADB failed (exit 1): adb.exe: " + words.Split('\n')[0], error.Message, StringComparison.Ordinal);
            Assert.Equal(cause, error.Cause);
            // As with adb.exe: a device that is gone is no longer the selected one.
            Assert.Equal(AdbClient.LinkLost(words) ? null : Serial, adb.SelectedSerial);
            Assert.Empty(adb.ByAdbExe);
            Assert.DoesNotContain(server.Requests, request => request.StartsWith("shell", StringComparison.Ordinal));
        }
        using var read = new FakeServer { Refuse = request => request == Transport ? words : null };
        Assert.Equal(cause, Assert.Throws<AdbReadFailure>(() => new Client(read.Port).ExecOut("screencap -p")).Cause);
    }

    [Fact]
    public void AdbExeRunsWhatTheServerDidNotReceive()
    {
        void Falls(FakeServer server, params string[] requests)
        {
            using (server)
            {
                var adb = new Client(server.Port);
                Assert.Equal("by adb.exe", adb.Shell("input tap 1 2"));
                Assert.Equal(["shell input tap 1 2"], adb.ByAdbExe);
                Assert.Equal(requests, server.Requests);
            }
        }
        Falls(new() { DeviceFeatures = "cmd,shell_v20" }, Features);          // an old phone
        Falls(new() { Refuse = _ => "unknown host service" }, Features);      // an old server
        Falls(new() { Refuse = r => r == Transport ? "device still connecting" : null }, Features, Transport);
        Falls(new() { Drop = r => r == Features }, Features);
        Falls(new() { Drop = r => r == Transport }, Features, Transport);
    }

    [Fact]
    public void AnAbsentServerIsLeftToAdbExeAtOnce()
    {
        var adb = new Client(FreePort());
        var clock = Stopwatch.StartNew();
        Assert.Equal("by adb.exe", adb.Shell("getprop"));
        Assert.Equal("By adb", Assert.Single(adb.GetDevices()).Model);
        // ExecOut starts adb.exe itself: the fixture's does not exist.
        Assert.Throws<Win32Exception>(() => adb.ExecOut("screencap -p"));
        // Windows alone takes 2 s to refuse each connection.
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(4), clock.Elapsed.ToString());
    }

    [Fact]
    public void ACommandAdbExeWouldReadItselfIsLeftToIt()
    {
        using var server = new FakeServer();
        var adb = new Client(server.Port);
        foreach (var command in new[] { "", " ", "-t ls", "a\0b", new string('x', 65_530) })
            Assert.Equal("by adb.exe", adb.Shell(command));
        adb.SelectedSerial = null;  // adb.exe chooses the only device, or says there are several
        Assert.Equal("by adb.exe", adb.Shell("ls"));
        Assert.Empty(server.Requests);
    }

    [Theory]
    [InlineData("before its answer")]
    [InlineData("refused")]
    [InlineData("in a packet")]
    [InlineData("before the exit code")]
    public void ALinkLostOnceTheCommandIsSentIsNeverRunAgain(string when)
    {
        using var server = new FakeServer
        {
            Drop = r => when == "before its answer" && r.StartsWith("shell", StringComparison.Ordinal),
            Refuse = r => when == "refused" && r.StartsWith("shell", StringComparison.Ordinal) ? "closed" : null,
            Command = s => s.Write(when == "in a packet" ? Packet(1, "partial"u8.ToArray()).AsSpan(0, 8) : Packet(1, "whole"u8.ToArray())),
        };
        var adb = new Client(server.Port);
        var error = Assert.Throws<AdbFailure>(() => adb.Shell("input tap 1 2"));
        // What makes the engine report an unknown effect (NativeEngine.Shell) and select the phone again.
        Assert.True(AdbClient.LinkLost(error.Message), error.Message);
        Assert.Equal("link closed, exit 255", error.Cause);
        Assert.Null(adb.SelectedSerial);
        Assert.Empty(adb.ByAdbExe);
        Assert.Single(server.Requests, "shell,v2,raw:input tap 1 2");

        // Another phone may answer to that serial next: its features are asked again.
        (server.Drop, server.Refuse, server.Command) = (_ => false, _ => null, s => s.Write(Packet(3, 0)));
        adb.SelectedSerial = Serial;
        adb.Shell("x");
        Assert.Equal(2, server.Requests.Count(r => r == Features));
    }

    [Fact]
    public void ABinaryReadRefusedOrDroppedIsAReadFailure()
    {
        foreach (var refused in new[] { true, false })
        {
            using var server = new FakeServer { Refuse = r => refused && r.StartsWith("exec", StringComparison.Ordinal) ? "closed" : null, Drop = r => !refused && r.StartsWith("exec", StringComparison.Ordinal) };
            Assert.Equal("link closed, exit 255", Assert.Throws<AdbReadFailure>(() => new Client(server.Port).ExecOut("screencap -p")).Cause);
        }
    }

    /// <summary>Holds a command open, and tells when the client closed its connection.</summary>
    private static (FakeServer Server, Task Closed) Endless()
    {
        var closed = new TaskCompletionSource();
        return (new FakeServer
        {
            Command = s =>
            {
                s.Write(Packet(1, "partial"u8.ToArray()));
                try
                {
                    while (s.Read(new byte[16]) > 0)
                    { }
                }
                catch (IOException) { /* closed too */ }
                closed.TrySetResult();
            },
        }, closed.Task);
    }

    [Fact]
    public async Task ATimeoutClosesTheCommandAndItsEffectIsUnknown()
    {
        var (server, closed) = Endless();
        using (server)
        {
            var adb = new Client(server.Port);
            Assert.Equal("ADB command timed out after 400ms; input outcome may be unknown", Assert.Throws<TimeoutException>(() => adb.Shell("sleep 60", 400)).Message);
            Assert.Null(adb.SelectedSerial);
            Assert.Empty(adb.ByAdbExe);
            await closed.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

            adb.SelectedSerial = Serial;
            Assert.Throws<TimeoutException>(() => adb.ExecOut("cat", 400));
            Assert.Null(adb.SelectedSerial);
        }
    }

    [Fact]
    public async Task ACancelledCallClosesTheCommand()
    {
        var (server, closed) = Endless();
        using (server)
        {
            var adb = new Client(server.Port);
            using var cancel = new CancellationTokenSource();
            var call = Task.Run(() =>
            {
                NativeSafety.Cancellation.Value = cancel.Token;
                return Assert.Throws<IOException>(() => adb.Shell("sleep 60"));
            }, TestContext.Current.CancellationToken);
            Assert.True(SpinWait.SpinUntil(() => server.Requests.Contains("shell,v2,raw:sleep 60"), TimeSpan.FromSeconds(10)));
            await cancel.CancelAsync();
            Assert.StartsWith("ADB call cancelled during transport", (await call).Message, StringComparison.Ordinal);
            Assert.Empty(adb.ByAdbExe);
            await closed.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

            // Already cancelled: nothing is sent at all.
            server.Requests.Clear();
            await Task.Run(() =>
            {
                NativeSafety.Cancellation.Value = cancel.Token;
                Assert.Throws<IOException>(() => adb.Shell("input tap 1 2"));
            }, TestContext.Current.CancellationToken);
            Assert.Empty(server.Requests);
        }
    }

    [Fact]
    public void DevicesAreListedByTheServer()
    {
        using var server = new FakeServer { Devices = "usb-1                  device product:p model:Fixture_One device:d transport_id:1\n192.0.2.4:5555         offline transport_id:2\nadb-X._adb-tls-connect._tcp unauthorized transport_id:3\n" };
        var adb = new Client(server.Port);
        Assert.Equal([new("usb-1", "device", "Fixture One", true), new("192.0.2.4:5555", "offline", "Android", false), new("adb-X._adb-tls-connect._tcp", "unauthorized", "Android", false)], adb.GetDevices());
        Assert.Equal(["host:devices-l"], server.Requests);
        Assert.Empty(adb.ByAdbExe);

        server.Devices = "";
        Assert.Empty(adb.GetDevices());
        Assert.Empty(adb.ByAdbExe);  // no phone is an answer, not a reason to ask again
    }

    [Fact]
    public void TheHardwareIdentityIsStillReadBeforeEachCall()
    {
        const string Boot = "11111111-2222-3333-4444-555555555555";
        var identity = "fixture-hardware";
        using var server = new FakeServer { Command = s => s.Write([.. Packet(1, Encoding.ASCII.GetBytes($"{identity}\n@@NEXUS-DEVICE@@\n{Boot}\n")), .. Packet(3, 0)]) };
        var adb = new Client(server.Port);
        File.WriteAllText(adb.ConnectionStatePath, "{\"serialno\":\"fixture-hardware\",\"boot_id\":\"" + Boot + "\"}");
        Assert.True(adb.EnsureDevice());
        Assert.Equal("fixture-hardware", adb.VerifiedSelectedHardwareIdentity);
        Assert.Equal([Features, Transport, "shell,v2,raw:sh -c 'getprop ro.serialno; echo @@NEXUS-DEVICE@@; cat /proc/sys/kernel/random/boot_id'"], server.Requests);

        identity = "another-phone";
        Assert.Contains("identity changed", Assert.Throws<IOException>(() => adb.EnsureDevice()).Message, StringComparison.Ordinal);
        Assert.Null(adb.SelectedSerial);
        Assert.Empty(adb.ByAdbExe);
    }

    [Theory]
    [InlineData(null, null, null, 5037)]
    [InlineData(null, "", "5999", 5999)]
    [InlineData(null, "127.0.0.1", "5999", 5999)]
    [InlineData(null, "192.0.2.9", "5999", null)]
    [InlineData(null, null, "0", null)]
    [InlineData(null, null, "port", null)]
    [InlineData("tcp:5998", null, "5999", 5998)]
    [InlineData("tcp:localhost:5998", "192.0.2.9", null, 5998)]
    [InlineData("tcp:127.0.0.1:5998", null, null, 5998)]
    [InlineData("tcp:192.0.2.9:5998", null, null, null)]
    [InlineData("tcp:", null, null, null)]
    [InlineData("localfilesystem:/tmp/adb", null, null, null)]
    public void TheServerIsTheOneAdbWouldUseOnThisPc(string? socket, string? address, string? port, int? expected) =>
        Assert.Equal(expected, AdbServer.Port(socket, address, port));

    [Fact]
    public void OnlyTheRealClientSpeaksToTheServer()
    {
        string[] names = ["NEXUS_ANDROID_ADB_SOCKET", "NEXUS_ANDROID_ADB", "ANDROID_ADB_SERVER_PORT"];
        var saved = names.Select(Environment.GetEnvironmentVariable).ToArray();
        var state = ConnectionFixtureState.New();
        var tools = Path.Join(Path.GetDirectoryName(state), "platform-tools");
        try
        {
            Environment.SetEnvironmentVariable(names[2], FreePort().ToString(CultureInfo.InvariantCulture));
            Environment.SetEnvironmentVariable(names[1], null);
            Assert.Null(new AdbClient(connectionStatePath: state).Server);  // off in every test (Harness)
            Environment.SetEnvironmentVariable(names[0], null);
            Assert.NotNull(new AdbClient(connectionStatePath: state).Server);
            Assert.Null(new AdbClient("fixture-adb.exe", state).Server);
            // An adb set by the user: only a Platform Tools copy, which shares that server.
            Environment.SetEnvironmentVariable(names[1], Path.Join(tools, "adb.exe"));
            Assert.Null(new AdbClient(connectionStatePath: state).Server);
            Directory.CreateDirectory(tools);
            File.WriteAllText(Path.Join(tools, "adb.exe"), "");
            File.WriteAllText(Path.Join(tools, "source.properties"), "Pkg.Revision=37.0.1\n");
            Assert.NotNull(new AdbClient(connectionStatePath: state).Server);
            Assert.Null(new AdbClient(Path.Join(tools, "adb.exe"), state).Server);  // given by the caller: never
            Environment.SetEnvironmentVariable(names[0], "0");
            Assert.Null(new AdbClient(connectionStatePath: state).Server);
        }
        finally
        {
            for (var i = 0; i < names.Length; i++)
                Environment.SetEnvironmentVariable(names[i], saved[i]);
        }
    }
}
