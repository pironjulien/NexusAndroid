using System.Globalization;
using System.Buffers.Binary;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace NexusAndroid;

public sealed class NetworkReader(byte[] data)
{
    private int pos;
    public int Number()
    {
        if (pos + 4 > data.Length)
            throw new IOException("Truncated phone response");
        var v = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(pos, 4));
        pos += 4;
        return v;
    }
    public byte[] Bytes(int n)
    {
        if (n < 0 || n > 64 * 1024 * 1024 || pos + n > data.Length)
            throw new IOException($"Invalid phone response size (offset={pos}, requested={n}, available={data.Length})");
        var b = data.AsSpan(pos, n).ToArray();
        pos += n;
        return b;
    }
    public string Text()
    {
        var n = Number();
        return n == -1 ? "" : Encoding.UTF8.GetString(Bytes(n));
    }
}

/// <param name="Idle">Seconds since the phone's last user activity (touch or injected input), dated by ReadAt; null when
/// the read does not say.</param>
public sealed record NativeScreen(string State, string Xml, int Width, int Height, byte[]? Image, string Error = "")
{
    public double? Idle { get; init; }
    public DateTimeOffset ReadAt { get; init; }
    /// <summary>The trees of what stands over the active window without the focus, lowest first: the app's own menus and
    /// suggestions, notification banners, windows of other apps. Xml holds the active window alone.</summary>
    public string Over { get; init; } = "";
}
/// <summary>The screen kept changing while it was captured: no image, since the zones to black out could be stale. The
/// text of the screen can still be read.</summary>
public sealed class ScreenMovingException() : IOException("Screen changed during screenshot; image not returned because redaction bounds could be stale");

/// <param name="Linked">An image or a file lent by its app: Android empties the clipboard when anyone else puts it back.</param>
public sealed record ClipContent(string Text, bool Sensitive, bool PlainText, bool Linked = false);

public interface IAndroidQuery
{
    NativeScreen Screen(bool image);
    /// <summary>The trees of every window on the screen, not only of the one in focus: the other half of a split screen.</summary>
    NativeScreen AllWindows() => Screen(false);
    List<Dictionary<string, string>> Query(string uri, string projection = "", string where = "", string sort = "");
    /// <summary>Toasts seen by the phone helper after sequence number <paramref name="after"/> (seq, package, text, age_ms).</summary>
    List<Dictionary<string, string>> Toasts(long after) => [];
    /// <summary>The toasts the last screen read brought along (same rows as Toasts(0)); null when it brings none.</summary>
    List<Dictionary<string, string>>? ToastsRead => null;
    string ClipboardGet() => throw new NotSupportedException("Clipboard needs the phone helper");
    /// <summary>Sets the clipboard as the shell with SystemUI's overlay suppression: no floating preview, no "Copied" toast.</summary>
    void ClipboardSet(string text) => throw new NotSupportedException("Clipboard needs the phone helper");
    /// <summary>What the clipboard holds: its text, whether the app that copied it flagged it as sensitive (Android 13+:
    /// password managers do), and whether it is plain text only (an image, a file or a styled clip is not).</summary>
    ClipContent Clip() => new(ClipboardGet(), false, true);
    /// <summary>Same as Clip, and the phone keeps the whole clip (styled text, sensitive mark) for ClipboardRestore.</summary>
    ClipContent ClipboardKeep() => Clip();
    /// <summary>Puts back what ClipboardKeep kept; an IOException means Android refused it.</summary>
    void ClipboardRestore(string text) => ClipboardSet(text);
    /// <summary>Writes in the focused field, when it is empty, without the clipboard. False: it takes no text this way and
    /// nothing was written. An InvalidOperationException: another field has the focus, nothing was written. An IOException:
    /// it may have been written.</summary>
    bool Type(string package, string before, string text) => false;
    /// <summary>Installed apps as the launcher names them (package, label, launcher "1" when it has an icon, activity that
    /// icon opens): one row per icon, one per package without any (empty label).</summary>
    List<Dictionary<string, string>> Apps() => [];
    /// <summary>The phone can hold a hidden screen: a display of its own, one per name, where an app runs unseen.</summary>
    bool HasHidden => false;
    /// <summary>Starts an activity (arguments of `am start`) on the hidden screen of that name, opened when needed, and gives
    /// what `am` said. HiddenUnsupportedException: this phone cannot; InvalidOperationException: the
    /// user has this app in front.</summary>
    string HiddenStart(string name, string package, IReadOnlyList<string> arguments) => throw new HiddenUnsupportedException("no phone helper");
    NativeScreen HiddenScreen(string name, bool image) => throw new HiddenClosedException();
    /// <summary>A gesture there, as `input` takes them. False: nothing sent, the phone sleeps and only an awake one takes it.</summary>
    bool HiddenInput(string name, IReadOnlyList<string> gesture) => throw new HiddenClosedException();
    /// <summary>Type, in the field that has the focus there.</summary>
    bool HiddenType(string name, string package, string before, string text) => false;
    void HiddenClose(string name) { }
    /// <summary>Hands the helper's accessibility connection back to other tools now instead of after 45 s idle.</summary>
    void Release() { }
}
/// <summary>This phone cannot open a hidden screen (Android 12 or older, or its maker refuses it): nothing started.</summary>
public sealed class HiddenUnsupportedException(string message) : InvalidOperationException(message);
/// <summary>Android let go of the finger of a scroll: it may have moved a little, and pressed nothing.</summary>
public sealed class HiddenDroppedException() : InvalidOperationException("Android dropped this scroll, the page was being drawn anew; the list may have moved a little: look, then scroll again");
/// <summary>The hidden screen is gone: closed, unused for too long, or the phone restarted.</summary>
public sealed class HiddenClosedException() : InvalidOperationException("The background screen is closed (its app did not open, it was unused for 20 minutes, another conversation needed its app after 30 s without use or the end of your turn, or the phone helper restarted): nothing sent; launch the app again (screen=\"phone\" for the user's own screen)");
/// <summary>The app is open on another background screen. Holder: the name of that screen on the phone.</summary>
public sealed class HiddenElsewhereException(string holder, int unused) : InvalidOperationException($"Another conversation is at work in this app in the background{Since(unused)}: nothing started. Launch again: the app comes here once that conversation has closed it, or left it alone for 30 s")
{
    public string Holder => holder;
    public int Unused => unused;
    /// <summary>The name drawn for the screen that asked, kept by the next try.</summary>
    public string Asker { get; set; } = "";
    internal static string Since(int unused) => unused >= 5 ? $", unused for {unused} s" : ", in use";
}
public sealed class AndroidQuery(AdbClient adb) : IAndroidQuery
{
    private int port;
    private string token = "";
    private string serial = "";
    private readonly byte[] dex = ReadDex();
    internal string HelperFolder { get; init; } = Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexusAndroid", "tools");
    private static byte[] ReadDex()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("nexus-query.dex")!;
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }
    private string Prefix => "nexus-query-" + Convert.ToHexString(SHA256.HashData(dex)).ToLowerInvariant()[..12];
    private static void Int(Stream stream, int value)
    {
        Span<byte> buf = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(buf, value);
        stream.Write(buf);
    }
    private static void Text(Stream stream, string value)
    {
        var buf = Encoding.UTF8.GetBytes(value);
        Int(stream, buf.Length);
        stream.Write(buf);
    }
    /// <summary>The helper never received the request (refused, timed out, or a forward to a dead helper that closes
    /// without a byte): safe to start the helper again and resend.</summary>
    public sealed class HelperUnreachableException(string message, Exception? inner = null) : IOException(message, inner);
    private byte[] Request(params string[][] queries)
    {
        using var client = new TcpClient();
        try
        {
            if (!client.ConnectAsync("127.0.0.1", port).Wait(TimeSpan.FromSeconds(3)))
                throw new HelperUnreachableException("Phone helper did not accept the connection");
        }
        catch (AggregateException e) { throw new HelperUnreachableException("Phone helper unreachable: " + (e.InnerException?.Message ?? e.Message), e.InnerException ?? e); }
        client.ReceiveTimeout = 10000;
        client.SendTimeout = 10000;
        using var stream = client.GetStream();
        using var request = new MemoryStream();
        request.Write("NXQ2"u8);
        Int(request, queries.Length);
        foreach (var query in queries)
        {
            Int(request, query.Length);
            foreach (var arg in query)
                Text(request, arg);
        }
        try
        {
            stream.Write(request.ToArray());
        }
        catch (IOException e) { throw new HelperUnreachableException("Phone helper closed the link before the request", e); }
        using var response = new MemoryStream();
        stream.CopyTo(response);
        if (response.Length == 0)
            throw new HelperUnreachableException("Phone helper closed the link without answering");
        var reader = new NetworkReader(response.ToArray());
        if (Encoding.ASCII.GetString(reader.Bytes(4)) != "NXQ2" || reader.Text() != token)
            throw new IOException("Wrong phone helper identity");
        return reader.Bytes((int)(response.Length - 8 - Encoding.UTF8.GetByteCount(token)));
    }
    private void Ensure()
    {
        // Execute already verified the selected hardware while holding PhoneLease.
        // The existing helper's random token proves its bound device on every RPC.
        // No ping on the hot path: Send() resends once through a fresh helper when the request never reached it.
        if (port != 0 && serial == adb.SelectedSerial)
            return;
        var device = adb.PickDevice();
        if (device?.State != "device")
            throw new IOException("No authorized Android device connected");
        // A failure below must not leave the previous phone's helper under this serial.
        port = 0;
        serial = device.Serial;
        var listing = adb.RunAdb("forward --list").Stdout;
        var forwards = Regex.Matches(listing, "(?m)^" + Regex.Escape(serial) + @" tcp:(\d+) localabstract:" + Prefix + @"-([0-9a-f]{32})").Reverse();
        foreach (var found in forwards)
        {
            port = int.Parse(found.Groups[1].Value, CultureInfo.InvariantCulture);
            token = found.Groups[2].Value;
            try
            {
                Request();
                return;
            }
            catch (HelperUnreachableException)
            {
                // Its helper has ended, and none takes that name again. A slow answer (any other IOException) proves nothing.
                try
                {
                    adb.RunAdb("forward --remove tcp:" + port);
                }
                catch (Exception e) when (e is IOException or InvalidOperationException or TimeoutException) {/* already gone, or tried again next time */}
            }
            catch (IOException) {/* stale forward: try the next one */}
            catch (SocketException) {/* stale forward: try the next one */}
        }
        port = 0;
        // A link that dropped takes its forwards along, not the helper: the one still running keeps the background screens.
        foreach (Match running in Regex.Matches(adb.Shell("pgrep -af '[N]exusQuery nexus-query-' || true"), "(?m)" + Prefix + "-([0-9a-f]{32}) \\d+ \\1\\s*$"))
        {
            token = running.Groups[1].Value;
            port = int.Parse(adb.RunAdb("forward tcp:0 localabstract:" + Prefix + "-" + token).Stdout.Trim(), CultureInfo.InvariantCulture);
            try
            {
                Request();
                return;
            }
            catch (Exception e) when (e is IOException or SocketException)
            {
                try
                {
                    adb.RunAdb("forward --remove tcp:" + port);
                }
                catch (Exception gone) when (gone is IOException or InvalidOperationException or TimeoutException) {/* already gone */}
            }
        }
        port = 0;
        var local = LocalHelper(HelperFolder);
        var remote = "/data/local/tmp/" + Prefix + ".dex";
        adb.RunAdb($"push \"{local}\" {remote}");
        token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var name = Prefix + "-" + token;
        adb.Shell("sh -c " + NativeSafety.Quote($"CLASSPATH={remote} setsid nohup app_process / NexusQuery {name} 600 {token} </dev/null >/dev/null 2>&1 &"));
        port = int.Parse(adb.RunAdb("forward tcp:0 localabstract:" + name).Stdout.Trim(), CultureInfo.InvariantCulture);
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (true)
        {
            try
            {
                Request();
                break;
            }
            catch (Exception e) when (e is IOException or SocketException)
            {
                if (DateTime.UtcNow >= deadline)
                    throw;
                Thread.Sleep(80);
            }
        }
    }
    /// <summary>This engine's helper as a file to push; the helpers of other versions are removed (an older engine still
    /// running writes its own again).</summary>
    internal string LocalHelper(string folder)
    {
        var local = Path.Join(folder, Prefix + ".dex");
        Directory.CreateDirectory(folder);
        if (!File.Exists(local))
            File.WriteAllBytes(local, dex);
        Tools.DeleteUnused(folder, "nexus-query-*.dex", keep: local);
        return local;
    }
    private byte[] Send(params string[][] queries)
    {
        Ensure();
        try
        {
            return Request(queries);
        }
        catch (HelperUnreachableException)
        {
            port = 0;
            token = "";
            Ensure();
            return Request(queries);
        }
    }
    public void Release()
    {
        // No helper started on this link: it holds no connection. A helper that cannot be reached is not restarted
        // just to release: if it is still alive, its own 45 s idle rule hands the connection back.
        if (port == 0 || serial != adb.SelectedSerial)
            return;
        var r = new NetworkReader(Request(["release"]));
        if (r.Number() != 0)
            throw new IOException("Phone helper refused release: " + r.Text());
    }
    private static readonly Regex UserActivity = new(@"(?m)^.*lastUserActivityTime=\d+ \((\d+) ms ago\).*\n?", RegexOptions.Compiled);
    public NativeScreen Screen(bool image) => Read(image, () => new(Send(["screen", "--image", image ? "full" : "none"])));
    public NativeScreen AllWindows() => Read(false, () => new(Send(["screen", "--windows"])));
    private static void Nodes(NetworkReader s, XElement root)
    {
        var count = s.Number();
        if (count < 0 || count > 20000)
            throw new IOException("Invalid node count");
        string[] flags = ["checkable", "checked", "clickable", "enabled", "focusable", "focused", "scrollable", "long-clickable", "password", "selected", "editable", "showing-hint", "all-selected"];
        var ancestry = new Stack<(XElement Element, int Depth)>();
        ancestry.Push((root, -1));
        for (var i = 0; i < count; i++)
        {
            var node = new XElement("node", new XAttribute("text", s.Text()), new XAttribute("resource-id", s.Text()), new XAttribute("class", s.Text()), new XAttribute("package", s.Text()), new XAttribute("content-desc", s.Text()), new XAttribute("state", s.Text()));
            var bits = s.Number();
            var x1 = s.Number();
            var y1 = s.Number();
            var x2 = s.Number();
            var y2 = s.Number();
            var depth = s.Number();
            var order = s.Number();
            node.SetAttributeValue("bounds", $"[{x1},{y1}][{x2},{y2}]");
            node.SetAttributeValue("drawing-order", order);
            for (var f = 0; f < flags.Length; f++)
            {
                node.SetAttributeValue(flags[f], (bits & (1 << f)) != 0 ? "true" : "false");
            } while (ancestry.Peek().Depth >= depth)
            {
                ancestry.Pop();
            }
            ancestry.Peek().Element.Add(node);
            ancestry.Push((node, depth));
        }
    }
    private NativeScreen Read(bool image, Func<NetworkReader> ask, bool hidden = false)
    {
        var asked = DateTimeOffset.UtcNow;
        var r = ask();
        if (r.Number() != 2)
            throw new IOException("Phone screen helper refused: " + r.Text());
        var s = new NetworkReader(r.Bytes(r.Number()));
        var state = s.Text();
        // The last touch moves by itself: out of the state, which says whether two reads show the same screen.
        double? idle = UserActivity.Match(state) is { Success: true } touched ? double.Parse(touched.Groups[1].Value, CultureInfo.InvariantCulture) / 1000 : null;
        state = UserActivity.Replace(state, "");
        s.Number();
        var width = s.Number();
        var height = s.Number();
        var kind = s.Number();
        var error = "";
        var root = new XElement("hierarchy");
        if (kind == 0)
        {
            Nodes(s, root);
        }
        else
            error = s.Text();
        byte[]? picture = null;
        int shotWidth = 0, shotHeight = 0;
        kind = s.Number();
        if (kind == 0)
        {
            shotWidth = s.Number();
            shotHeight = s.Number();
            picture = s.Bytes(s.Number());
        }
        else if (kind == 1)
            error += " " + s.Text();
        var toasts = new List<Dictionary<string, string>>();
        for (var left = s.Number(); left > 0; left--)
            toasts.Add(new() { ["seq"] = s.Text(), ["package"] = s.Text(), ["text"] = s.Text(), ["age_ms"] = s.Text() });
        ToastsRead = toasts;
        var over = new XElement("hierarchy");
        Nodes(s, over);
        if (kind == 3)
            throw new ScreenMovingException();
        // The capture of adb is of the user's screen: never in place of the hidden one.
        if (image && !(hidden && picture is null))
        {
            // The helper states the capture size; only the adb fallback needs a decode to learn it.
            var fallback = picture is null;
            if (picture is null)
            {
                picture = adb.CaptureScreenPng();
                var decoded = ImageChain.Decode(picture);
                shotWidth = decoded.Width;
                shotHeight = decoded.Height;
            }
            if (shotWidth != width || shotHeight != height)
                throw new IOException("Captured display geometry does not match the observed UI; no image returned");
            // The helper itself reads the tree again right after its capture and answers 3 when it moved; the adb capture
            // comes after its answer, so it is checked here.
            if (fallback && Screen(false) is var after && (after.Xml != root.ToString() || after.Width != width || after.Height != height || after.State != state || after.Over != (over.HasElements ? over.ToString() : "")))
                throw new ScreenMovingException();
        }
        return new(state, root.ToString(), width, height, picture, error) { Idle = idle, ReadAt = asked, Over = over.HasElements ? over.ToString() : "" };
    }
    public List<Dictionary<string, string>> Query(string uri, string projection = "", string where = "", string sort = "")
    {
        var args = new List<string> { "query", "--uri", uri };
        if (projection != "")
        {
            args.AddRange(["--projection", projection]);
        }
        if (where != "")
        {
            args.AddRange(["--where", where]);
        }
        if (sort != "")
            args.AddRange(["--sort", sort]);
        return Table("Phone content provider: ", args.ToArray());
    }
    public List<Dictionary<string, string>>? ToastsRead { get; private set; }
    public List<Dictionary<string, string>> Toasts(long after) => Table("Phone toasts: ", "toasts", "--after", after.ToString(System.Globalization.CultureInfo.InvariantCulture));
    public string ClipboardGet() => Table("Phone clipboard: ", "clip", "get").FirstOrDefault()?.GetValueOrDefault("text") ?? "";
    public ClipContent Clip() => ClipboardKeep();
    public ClipContent ClipboardKeep()
    {
        var row = Table("Phone clipboard: ", "clip", "keep").FirstOrDefault();
        return row is null ? new("", false, true) : new(row.GetValueOrDefault("text") ?? "", row.GetValueOrDefault("sensitive") == "1", row.GetValueOrDefault("plain") == "1", row.GetValueOrDefault("linked") == "1");
    }
    public bool HasHidden => true;
    /// <summary>The answer to a `hidden` request, once its refusals are told apart.</summary>
    private NetworkReader Hidden(params string[] request)
    {
        var answer = Send(["hidden", .. request]);
        var reader = new NetworkReader(answer);
        if (reader.Number() != 1)
            return new(answer);
        var why = reader.Text();
        throw why.Split(':')[0] switch
        {
            "closed" => new HiddenClosedException(),
            "unsupported" => new HiddenUnsupportedException(NativeSafety.Mask(why)),
            "in-use" => new InvalidOperationException("The user has this app in front of them: nothing started, it stays with them. Try again once they have left it"),
            "in-use elsewhere" => new HiddenElsewhereException(why.Split(':')[1], int.Parse(why.Split(':')[2], CultureInfo.InvariantCulture)),
            "asleep" => new HiddenAsleepException(),
            "scroll-dropped" => new HiddenDroppedException(),
            _ => new IOException("Phone background screen: " + NativeSafety.Mask(why)),
        };
    }
    private sealed class HiddenAsleepException() : IOException("asleep");
    public string HiddenStart(string name, string package, IReadOnlyList<string> arguments) => Rows(Hidden(["start", name, package, .. arguments])).FirstOrDefault()?.GetValueOrDefault("output") ?? "";
    public NativeScreen HiddenScreen(string name, bool image) => Read(image, () => Hidden("screen", name, image ? "full" : "none"), hidden: true);
    public bool HiddenInput(string name, IReadOnlyList<string> gesture)
    {
        try
        {
            Hidden(["input", name, .. gesture]);
            return true;
        }
        catch (HiddenAsleepException) { return false; }
    }
    public bool HiddenType(string name, string package, string before, string text) => Written(new(Send(["hidden", "type", name, package, before, text])));
    public void HiddenClose(string name) => Hidden("close", name);
    public bool Type(string package, string before, string text) => Written(new(Send(["type", package, before, text])));
    private static bool Written(NetworkReader answer)
    {
        if (answer.Number() == 0)
            return true;
        var why = answer.Text();
        if (why.StartsWith("closed", StringComparison.Ordinal))
            throw new HiddenClosedException();
        if (why.StartsWith("unsupported", StringComparison.Ordinal))
            return false;
        if (why.StartsWith("changed", StringComparison.Ordinal))
            throw new InvalidOperationException("Input focus changed: nothing typed; look again");
        throw new IOException("Phone field: " + why);
    }
    public void ClipboardRestore(string text) => Table("Phone clipboard: ", "clip", "restore", Encoding.UTF8.GetByteCount(text) > 256 * 1024 - 18 ? "" : text);
    public List<Dictionary<string, string>> Apps() => Table("Phone apps: ", "apps");
    public void ClipboardSet(string text)
    {
        if (Encoding.UTF8.GetByteCount(text) > 256 * 1024 - 14)
            throw new ArgumentException("Clipboard text exceeds 256KB");
        Table("Phone clipboard: ", "clip", "set", text);
    }
    private List<Dictionary<string, string>> Table(string failure, params string[] args)
    {
        var reader = new NetworkReader(Send(args));
        var status = reader.Number();
        if (status != 0)
            throw new IOException(failure + NativeSafety.Mask(reader.Text()));
        return Rows(reader, read: true);
    }
    private static List<Dictionary<string, string>> Rows(NetworkReader reader, bool read = false)
    {
        if (!read)
            reader.Number();
        var width = reader.Number();
        if (width < 0 || width > 512)
            throw new IOException("Invalid table width");
        var names = Enumerable.Range(0, width).Select(_ => reader.Text()).ToArray();
        var count = reader.Number();
        if (count < 0 || count > 1000000)
            throw new IOException("Invalid table height");
        var rows = new List<Dictionary<string, string>>();
        for (var i = 0; i < count; i++)
        {
            var row = new Dictionary<string, string>();
            foreach (var name in names)
            {
                row[name] = reader.Text();
            }

            rows.Add(row);
        }
        return rows;
    }
}
