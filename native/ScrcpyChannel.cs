using System.Globalization;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace NexusAndroid;

public interface IPhoneControl : IDisposable
{
    string Get(); void Set(string text, bool paste);
    /// <summary>What the clipboard holds, kept whole on the phone until Restore puts it back.</summary>
    ClipContent Keep() => new(Get(), false, true);
    void Restore(ClipContent kept) => Set(kept.Text, false);
    void Zoom(int x, int y, int width, int height, bool inward, int amount);
}
/// <summary>Clipboard through the phone helper (no floating preview nor "Copied" toast), paste and zoom as gestures.</summary>
public sealed class PhoneControl(AdbClient adb, IAndroidQuery query) : IPhoneControl
{
    private ScrcpyChannel? channel;
    public string Get() => query.ClipboardGet();
    public ClipContent Keep() => query.ClipboardKeep();
    public void Restore(ClipContent kept) => query.ClipboardRestore(kept.Text);
    public void Set(string text, bool paste)
    {
        query.ClipboardSet(text);
        if (paste)
            adb.Shell("input keyevent 279");
    }
    public void Zoom(int x, int y, int width, int height, bool inward, int amount) => (channel ??= new ScrcpyChannel(adb)).Zoom(x, y, width, height, inward, amount);
    public void Dispose() => channel?.Dispose();
}
public sealed class ScrcpyChannel : IDisposable
{
    private readonly AdbClient adb;
    private readonly Process server;
    private readonly TcpClient client;
    private readonly NetworkStream stream;
    private readonly string port;
    public ScrcpyChannel(AdbClient adb) : this(adb, Push(adb)) { }
    private static string Push(AdbClient adb)
    {
        NativeSafety.StopGuard();
        var jar = Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nexus", "nexus-android", "tools", "scrcpy-server-v5.0.1");
        if (!File.Exists(jar) || Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(jar))) != "764EB6F79811D5211FE9DF341120882BA9994C7A61B897D7BF3FB662E53BC536")
            throw new IOException("Verified scrcpy-server v5.0.1 missing; run native install.ps1 to install the pinned dependency");
        adb.PickDevice();
        const string remote = "/data/local/tmp/nexus-scrcpy.jar";
        adb.RunAdb($"push \"{jar}\" {remote}");
        return remote;
    }
    /// <param name="jar">The server, already on the phone.</param>
    internal ScrcpyChannel(AdbClient adb, string jar)
    {
        this.adb = adb;
        var scid = RandomNumberGenerator.GetInt32(1, int.MaxValue).ToString("x8", CultureInfo.InvariantCulture);
        port = adb.RunAdb("forward tcp:0 localabstract:scrcpy_" + scid).Stdout.Trim();
        client = new TcpClient();
        try
        {
            server = adb.StartShell($"CLASSPATH={jar} app_process / com.genymobile.scrcpy.Server 5.0.1 scid={scid} log_level=warn tunnel_forward=true video=false audio=false control=true send_device_meta=false send_dummy_byte=true clipboard_autosync=false cleanup=false");
            var deadline = DateTime.UtcNow.AddSeconds(8);
            while (true)
            {
                try
                {
                    client.Connect("127.0.0.1", int.Parse(port, CultureInfo.InvariantCulture));
                    client.ReceiveTimeout = 3000;
                    client.SendTimeout = 5000;
                    stream = client.GetStream();
                    if (stream.ReadByte() != 0)
                        throw new IOException("Wrong scrcpy handshake");
                    break;
                }
                catch (Exception e) when (e is SocketException or IOException)
                {
                    client.Dispose();
                    client = new TcpClient();
                    if (server.HasExited || DateTime.UtcNow > deadline)
                        throw new IOException("scrcpy channel unavailable before input", e);

                    Thread.Sleep(80);
                }
            }
        }
        catch
        {
            // Nobody disposes a channel that never opened.
            client.Dispose();
            server?.Kill(true);
            server?.Dispose();
            RemoveForward();
            throw;
        }
    }
    private void Touch(byte action, long pointer, int x, int y, int w, int h)
    {
        var b = new byte[32];
        b[0] = 2;
        b[1] = action;
        BinaryPrimitives.WriteInt64BigEndian(b.AsSpan(2, 8), pointer);
        BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(10, 4), x);
        BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(14, 4), y);
        BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(18, 2), (ushort)w);
        BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(20, 2), (ushort)h);
        BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(22, 2), action == 1 ? (ushort)0 : ushort.MaxValue);
        stream.Write(b);
    }
    public static ((int X, int Y) First, (int X, int Y) Second, int From, int To, bool Horizontal) ZoomGeometry(int x, int y, int w, int h, bool inward, int amount)
    {
        if (x < w * .06 || x > w * .94 || y < h * .1 || y > h * .9)
            throw new ArgumentException("Zoom center must be inside content");
        var roomV = Math.Min(y - h * .1, h * .9 - y);
        var roomH = Math.Min(x - w * .06, w * .94 - x);
        var horizontal = roomH >= roomV * .5;
        var room = (int)(horizontal ? roomH : roomV);
        var far = Math.Min(room * 2, Math.Min(w, h) * (2 + Math.Clamp(amount, 1, 3)) / 8);
        var near = Math.Max(40, far / 5);
        if (far <= near)
            throw new ArgumentException("Not enough content room for zoom");
        var from = inward ? near : far;
        var to = inward ? far : near;
        return (horizontal ? (x - from / 2, y) : (x, y - from / 2), horizontal ? (x + from / 2, y) : (x, y + from / 2), from, to, horizontal);
    }
    public void Zoom(int x, int y, int w, int h, bool inward, int amount)
    {
        var geometry = ZoomGeometry(x, y, w, h, inward, amount);
        var from = geometry.From;
        var to = geometry.To;
        var horizontal = geometry.Horizontal;
        var gap = from;
        var first = false;
        var second = false;
        try
        {
            Touch(0, 1, geometry.First.X, geometry.First.Y, w, h);
            first = true;
            Touch(0, 2, geometry.Second.X, geometry.Second.Y, w, h);
            second = true;
            for (var i = 1; i <= 50; i++)
            {
                NativeSafety.StopGuard();
                gap = from + (to - from) * i / 50;
                Touch(2, 1, horizontal ? x - gap / 2 : x, horizontal ? y : y - gap / 2, w, h);
                Touch(2, 2, horizontal ? x + gap / 2 : x, horizontal ? y : y + gap / 2, w, h);
                Thread.Sleep(8);
            }
        }
        finally
        {
            try
            {
                if (second)
                    Touch(1, 2, horizontal ? x + gap / 2 : x, horizontal ? y : y + gap / 2, w, h);
            }
            finally { if (first) Touch(1, 1, horizontal ? x - gap / 2 : x, horizontal ? y : y - gap / 2, w, h); }
        }
    }
    public void Dispose()
    {
        stream.Dispose();
        client.Dispose();
        if (!server.WaitForExit(1000))
        {
            server.Kill(true);
        }

        server.Dispose();
        RemoveForward();
    }
    private void RemoveForward()
    {
        try
        {
            adb.RunAdb("forward --remove tcp:" + port);
        }
        catch (IOException) {/* best-effort: forward already gone */}
        catch (TimeoutException) {/* best-effort: adb does not answer */}
        catch (InvalidOperationException) {/* best-effort: device already gone */}
    }
}
