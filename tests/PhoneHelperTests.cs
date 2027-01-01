using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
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
        /// <summary>What the phone lists of the helpers still running there.</summary>
        public string Running = "", Relinked = "";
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
            return arguments.StartsWith("forward tcp:0 ", StringComparison.Ordinal) ? (Forward(Current, launched, Relinked.Length > 0 ? Relinked : token).ToString(CultureInfo.InvariantCulture), "") : ("", "");
        }
        public override string Shell(string command, int timeoutMs = 15000)
        {
            if (command.Contains("pgrep", StringComparison.Ordinal))
                return Running;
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
    public void AHelperThatOutlivedItsLinkIsFoundAgainNotReplaced()
    {
        Answering("PHONE-A");
        var name = Regex.Match(adb.Listing, @"localabstract:(nexus-query-[0-9a-f]{12}-([0-9a-f]{32}))");
        // The Wi-Fi link dropped: its forwards are gone and the phone comes back at another address.
        adb.Listing = "";
        adb.Running = $"20143 app_process / NexusQuery {name.Groups[1].Value} 600 {name.Groups[2].Value}\r\n";
        adb.Relinked = name.Groups[2].Value;
        Assert.EndsWith("refused: PHONE-A2", Answering("PHONE-A2"));
        Assert.Equal(1, adb.Launches);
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

    /// <summary>A zoom whose scrcpy server does not start left its forward and a port open, one more at each try.</summary>
    [Fact]
    public void AZoomChannelThatNeverOpensLeavesNoForward()
    {
        using var phone = new EndedAdb();
        Assert.Contains("scrcpy channel unavailable", Assert.Throws<IOException>(() => new ScrcpyChannel(phone, "fixture.jar")).Message);
        Assert.Equal(["forward tcp:0", "forward --remove tcp:" + phone.Port], phone.Commands);
    }

    /// <summary>The adb given ends at once, as with a server the phone refuses to start.</summary>
    private sealed class EndedAdb : AdbClient, IDisposable
    {
        // Bound, never listening: the connection is refused and no other program takes the port.
        private readonly Socket held = new(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        public readonly List<string> Commands = [];
        public int Port => ((IPEndPoint)held.LocalEndPoint!).Port;
        public EndedAdb() : base(Path.Join(Environment.SystemDirectory, "where.exe"), ConnectionFixtureState.New())
        {
            held.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            SelectedSerial = "PHONE-A";
        }
        public override (string Stdout, string Stderr) RunAdb(string arguments, int timeoutMs = 15000)
        {
            var opening = arguments.StartsWith("forward tcp:0 ", StringComparison.Ordinal);
            Commands.Add(opening ? "forward tcp:0" : arguments);
            return (opening ? Port.ToString(CultureInfo.InvariantCulture) : "", "");
        }
        public void Dispose() => held.Dispose();
    }

    /// <summary>The helper's own code, compiled with its stubs and run on the PC: a character XML refuses made every look
    /// fail while it was shown, and a phone without the device_state service (Android 11 and earlier) lost the direct
    /// read of its state.</summary>
    [Fact]
    public void TheHelperReplacesWhatXmlRefusesAndDoesWithoutAMissingService()
    {
        const string check = """
            import java.lang.reflect.Method;
            public class Check {
                public static void main(String[] args) throws Exception {
                    Method safe = NexusQuery.class.getDeclaredMethod("xmlSafe", CharSequence.class);
                    safe.setAccessible(true);
                    System.out.println(safe.invoke(null, "a\0b\uFFFEc\uFFFFd\u0001e\uFFFDf\tg").equals("a.b.c.d.e\uFFFDf\tg"));
                    Method dump = NexusQuery.class.getDeclaredMethod("dump", String.class, String[].class, String[].class);
                    dump.setAccessible(true);
                    System.out.println(dump.invoke(null, "device_state", new String[] {"x"}, new String[0]).equals(""));
                    // Android 14, a menu of the background screen: its app is named by the activity at work there, never by the user's own.
                    String menu = "  mCurrentFocus=Window{9e1f92f u0 PopupWindow:3c4b31f}\n  mFocusedApp=null\n";
                    String activities = "Display #0 (x):\n topResumedActivity=ActivityRecord{1 u0 com.home/.Main t6}\nDisplay #3 (x):\n topResumedActivity=ActivityRecord{2 u0 com.files/com.docs.Files t10}\nDisplay #31 (x):\n topResumedActivity=ActivityRecord{3 u0 com.other/.Main t7}\n";
                    System.out.println(HiddenScreen.withApp(menu, 3, () -> activities).endsWith("null\nmFocusedApp=ActivityRecord{2 u0 com.files/com.docs.Files t10}\n"));
                    System.out.println(HiddenScreen.withApp(menu, 5, () -> activities).equals(menu));
                    String named = "mCurrentFocus=Window{9 u0 PopupWindow:3}\nmFocusedApp=ActivityRecord{2 u0 com.files/.Files t10}\n";
                    System.out.println(HiddenScreen.withApp(named, 3, () -> { throw new IllegalStateException(); }).equals(named));
                }
            }
            """;
        var folder = Path.Join(TestPaths.Root, "phone-java-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Join(folder, "Check.java"), check);
        File.WriteAllText(Path.Join(folder, "ServiceManager.java"), "package android.os; public class ServiceManager { public static Object getService(String name) { return null; } }");
        var sources = Directory.EnumerateFiles(Path.Join(PhoneSources(), "stubs"), "*.java", SearchOption.AllDirectories).Concat(Directory.EnumerateFiles(PhoneSources(), "*.java")).Concat(Directory.EnumerateFiles(folder, "*.java"));
        Jdk("javac.exe", ["-nowarn", "-encoding", "UTF-8", "-d", folder, .. sources]);
        Assert.Equal(["true", "true", "true", "true", "true"], Jdk("java.exe", ["-cp", folder, "Check"]).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    private static string PhoneSources([CallerFilePath] string source = "") => Path.GetFullPath(Path.Join(Path.GetDirectoryName(source)!, "..", "phone"));

    /// <summary>A tool of the JDK the build needs, found as phone/build.ps1 finds it.</summary>
    private static string Jdk(string tool, string[] arguments)
    {
        var home = Environment.GetEnvironmentVariable("JAVA_HOME");
        if (string.IsNullOrEmpty(home) || !File.Exists(Path.Join(home, "bin", "javac.exe")))
            home = new[] { @"C:\Program Files\Microsoft", @"C:\Program Files\Eclipse Adoptium", @"C:\Program Files\Java" }.Where(Directory.Exists)
                .SelectMany(folder => Directory.EnumerateDirectories(folder, "jdk-*")).OrderByDescending(Path.GetFileName, StringComparer.OrdinalIgnoreCase).First();
        var start = new ProcessStartInfo(Path.Join(home, "bin", tool)) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var errors = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, errors.GetAwaiter().GetResult());
        return output;
    }
}
