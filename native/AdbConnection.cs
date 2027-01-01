using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace NexusAndroid;

public partial class AdbClient
{
    private readonly object connectionGate = new();
    private double absentUntil;
    // What the search that set absentUntil saw at the last known address, told first for as long; "" when it proves nothing.
    private string absentCause = "";
    private const double AbsentSeconds = 120;
    private const int MaxWifiAttempts = 4;
    private const uint Cnxn = 0x4E584E43, Auth = 0x48545541, Stls = 0x534C5453;
    public bool Rebooted { get; private set; }
    private string proofSerial = "", proofHardware = "";
    public string? VerifiedSelectedHardwareIdentity { get { lock (connectionGate) return SelectedSerial == proofSerial && proofHardware.Length > 0 ? proofHardware : null; } }

    protected virtual string? ForcedDeviceSerial => Environment.GetEnvironmentVariable("NEXUS_ANDROID_SERIAL") is { Length: > 0 } value ? value : null;
    /// <summary>Phone named by the current call's `device` argument (ResolveDevice), null for the registered phone. The
    /// engine sets it, then clears it, around one call under its gate.</summary>
    public string? RequestedSerial { get; set; }
    private string? ExplicitSerial => RequestedSerial is { Length: > 0 } requested ? requested : ForcedDeviceSerial;
    // The selected transport was named explicitly (device argument or NEXUS_ANDROID_SERIAL), not found as the
    // registered phone: a later call without a name goes back to the registered phone.
    private bool selectedExplicitly;
    public bool SelectedExplicitly { get { lock (connectionGate) return selectedExplicitly; } }
    /// <summary>No phone selected, or not the one this call names (another phone, or back to the registered one).</summary>
    public bool NeedsSelection
    {
        get
        {
            lock (connectionGate)
            {
                var named = ExplicitSerial;
                return SelectedSerial is null || named is { Length: > 0 } && named != SelectedSerial || named is null && selectedExplicitly;
            }
        }
    }
    /// <summary>Hardware identity of the registered phone, "" before the first one.</summary>
    public string RegisteredIdentity() => KnownIdentity(ReadConnectionState());
    protected virtual double ConnectionClock => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
    protected virtual void ConnectionWait(int milliseconds) => Task.Delay(milliseconds, NativeSafety.Cancellation.Value).GetAwaiter().GetResult();

    public static bool IsWirelessSerial(string serial) => serial.Contains(':') || serial.Contains("._adb-tls-connect.", StringComparison.OrdinalIgnoreCase);

    private static string SafeSerial(string serial)
    {
        if (serial.Length is < 1 or > 256 || !Regex.IsMatch(serial, @"\A[A-Za-z0-9._:%\[\]-]+\z"))
            throw new IOException("Invalid ADB device address; no connection attempted");
        return serial;
    }

    private static string StateText(JsonObject state, string key) => state[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text.Trim() : "";
    private static string KnownIdentity(JsonObject state) => StateText(state, "serialno") is { Length: > 0 } identity ? identity : StateText(state, "usb");

    protected virtual JsonObject ReadConnectionState()
    {
        try
        {
            var state = JsonNode.Parse(File.ReadAllText(ConnectionStatePath)) as JsonObject;
            if (state is null || state.Count > 0 && KnownIdentity(state).Length == 0)
                throw new JsonException("Saved identity missing");
            return state;
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { return new JsonObject(); }
        catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException)
        {
            throw new IOException("Saved Android identity is unreadable; no unknown device will be adopted", error);
        }
    }

    protected virtual void SaveConnectionState(JsonObject state)
    {
        var parent = Path.GetDirectoryName(ConnectionStatePath)!;
        Directory.CreateDirectory(parent);
        using var lease = new FileStream(ConnectionStatePath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite);
        var until = ConnectionClock + 1.618;
        while (true)
        {
            NativeSafety.Cancellation.Value.ThrowIfCancellationRequested();
            try
            {
                lease.Lock(0, 1);
                break;
            }
            catch (IOException)
            {
                if (ConnectionClock >= until)
                    throw new IOException("Android identity file busy");
                ConnectionWait(50);
            }
        }
        string? temporary = null;
        try
        {
            var current = ReadConnectionState();
            var known = KnownIdentity(current);
            if (known.Length > 0 && known != KnownIdentity(state))
                throw new InvalidOperationException("Registered Android identity changed concurrently; no device selected");
            foreach (var item in state)
                current[item.Key] = item.Value?.DeepClone();
            temporary = ConnectionStatePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(temporary, current.ToJsonString(), new UTF8Encoding(false));
            File.Move(temporary, ConnectionStatePath, true);
        }
        finally
        {
            if (temporary is not null && File.Exists(temporary))
                File.Delete(temporary);
            lease.Unlock(0, 1);
        }
    }

    private string TargetedRead(string serial, string command, int timeout = 8000) => ServerShell(SafeSerial(serial), command, timeout) ?? RunHost("-s " + SafeSerial(serial) + " shell " + command, timeout).Stdout;

    // A live link answers in a tenth of a second; a dead one that adb still lists answers nothing, and is given up early.
    private const int IdentityMs = 3000;

    private string DeviceIdentity(string serial)
    {
        NativeSafety.Cancellation.Value.ThrowIfCancellationRequested();
        try
        {
            return TargetedRead(serial, "getprop ro.serialno", IdentityMs).Trim();
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or TimeoutException)
        {
            NativeSafety.Cancellation.Value.ThrowIfCancellationRequested();
            return "";
        }
    }

    public static string? WifiAddress(string output)
    {
        var matches = Regex.Matches(output, @"inet (\d+\.\d+\.\d+\.\d+)/\d+[^\r\n]*?\b(wlan0|ap_br_\w+|swlan\d+)\s*$", RegexOptions.Multiline);
        var found = matches.Cast<Match>().Where(m => ValidIpv4(m.Groups[1].Value)).ToList();
        return found.LastOrDefault(m => m.Groups[2].Value == "wlan0")?.Groups[1].Value ?? found.FirstOrDefault()?.Groups[1].Value;
    }

    public static int? AdbdPort(string output)
    {
        foreach (var line in output.Split('\n'))
        {
            var fields = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length <= 7 || fields[3] != "0A" || fields[7] != "2000")
                continue;
            var value = fields[1].Split(':').Last();
            if (int.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var port) && port is > 0 and <= 65535 && port != 5037)
                return port;
        }
        return null;
    }

    private void RememberUsb(DeviceInfo device, string identity, JsonObject before)
    {
        if (identity.Length == 0)
            throw new IOException("USB device did not report its hardware identity");
        var state = new JsonObject { ["serialno"] = identity, ["usb"] = device.Serial };
        try
        {
            var ip = WifiAddress(TargetedRead(device.Serial, "ip -4 addr"));
            var port = AdbdPort(TargetedRead(device.Serial, "cat /proc/net/tcp6 /proc/net/tcp"));
            if (ip is not null && port is not null)
                state["address"] = $"{ip}:{port}";
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or TimeoutException)
        {
            NativeSafety.Cancellation.Value.ThrowIfCancellationRequested();
            // A missing Wi-Fi address never prevents recording the verified USB hardware identity.
        }
        if (state.Any(pair => !JsonNode.DeepEquals(pair.Value, before[pair.Key])))
            SaveConnectionState(state);
    }

    private List<(DeviceInfo Device, string Identity)> Mine(IEnumerable<DeviceInfo> devices, string known)
    {
        var accepted = new List<(DeviceInfo, string)>();
        foreach (var device in devices.Where(d => d.State == "device" && !d.Serial.StartsWith("emulator-", StringComparison.Ordinal) && !(known.Length == 0 && IsWirelessSerial(d.Serial))))
        {
            var identity = DeviceIdentity(device.Serial);
            if (identity.Length > 0 && (known.Length == 0 || identity == known))
                accepted.Add((device, identity));
        }
        if (known.Length == 0 && accepted.Count > 1)
            throw new IOException("Several USB devices and no phone registered yet; no arbitrary device selected");
        return accepted;
    }

    private bool TryWifi(string address, string known, bool registered = false)
    {
        SafeSerial(address);
        // A link this call did not open is not this call's to close: another device the user connected themselves
        // (a TV box, a second phone, a scrcpy session) answers "already connected" and is left as it is.
        var foreign = false;
        try
        {
            var result = RunHost("connect " + address, 8000).Stdout;
            if (!result.Contains("connected to", StringComparison.OrdinalIgnoreCase))
                return false;
            foreign = result.Contains("already connected", StringComparison.OrdinalIgnoreCase);
            var identity = DeviceIdentity(address);
            if (identity == known)
                return true;
            // The registered phone's own address, listed but silent: a dead link adb has not noticed yet. Opened afresh, once.
            if (registered && foreign && identity.Length == 0)
            {
                DisconnectQuietly(address);
                foreign = false;
                if (RunHost("connect " + address, 8000).Stdout.Contains("connected to", StringComparison.OrdinalIgnoreCase) && DeviceIdentity(address) == known)
                    return true;
            }
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or TimeoutException)
        {
            NativeSafety.Cancellation.Value.ThrowIfCancellationRequested();
        }
        if (!foreign)
            DisconnectQuietly(address);
        return false;
    }

    /// <summary>One attempt to link again a phone that left ADB, at its last known Wi-Fi address: no search, no port
    /// scan. Its serial once its hardware identity is read back there, else null.</summary>
    public string? Relink(string identity, string lastSerial)
    {
        if (identity.Length == 0)
            return null;
        lock (connectionGate)
        {
            var remembered = ReadConnectionState();
            var registered = identity == KnownIdentity(remembered);
            var address = registered && StateText(remembered, "address") is { Length: > 0 } saved ? saved : lastSerial;
            // Already linked there but this PC is not authorized: opening it again would show its prompt at every attempt.
            return TryAddress(address, out _) && !GetDevices().Any(d => d.Serial == address && d.State == "unauthorized")
                && TryWifi(address, identity, registered) ? address : null;
        }
    }

    private void DisconnectQuietly(string serial)
    {
        try
        {
            RunHost("disconnect " + SafeSerial(serial), 5000);
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or TimeoutException) { /* best-effort: the device may already be disconnected */ }
    }

    /// <summary>Set by a background watch that reads again after a failure: a failed read of its own leaves the link open.</summary>
    internal static readonly AsyncLocal<bool> KeepLink = new();

    /// <summary>The phone a copy goes on with, whichever one the calls select meanwhile.</summary>
    internal static readonly AsyncLocal<string?> CopySerial = new();
    private int copies;
    /// <summary>adb pull or push, beside the calls: a read of theirs that fails meanwhile unselects the phone, but does not close the link under
    /// the copy, nor does the copy close it under them.</summary>
    public void Copy(string serial, IReadOnlyList<string> arguments, int timeoutMs)
    {
        var (phone, keep) = (CopySerial.Value, KeepLink.Value);
        Interlocked.Increment(ref copies);
        (CopySerial.Value, KeepLink.Value) = (serial, true);
        try
        {
            RunAdbArgs(arguments, timeoutMs);
        }
        finally
        {
            (CopySerial.Value, KeepLink.Value) = (phone, keep);
            Interlocked.Decrement(ref copies);
        }
    }

    public void ConnectionLost(string? serial = null)
    {
        if (KeepLink.Value)
            return;
        lock (connectionGate)
        {
            var stale = serial ?? SelectedSerial;
            if (serial is not null && SelectedSerial != serial)
                return;
            proofSerial = "";
            proofHardware = "";
            SelectedSerial = null;
            dropped = stale is not null;
            selectedExplicitly = false;
            absentUntil = 0;
            if (stale is not null && IsWirelessSerial(stale) && Volatile.Read(ref copies) == 0)
                DisconnectQuietly(stale);
        }
    }

    public void NoteBoot(string? boot = null)
    {
        lock (connectionGate)
        {
            if (SelectedSerial is null)
                return;
            // An absent/malformed caller observation is not a boot identity and
            // must not trigger another device query or touch saved user state.
            if (boot is not null && !Guid.TryParseExact(boot.Trim(), "D", out _))
                return;
            try
            {
                var state = ReadConnectionState();
                var known = KnownIdentity(state);
                if (known.Length == 0 || DeviceIdentity(SelectedSerial) != known)
                    return;
                boot = (boot ?? TargetedRead(SelectedSerial, "cat /proc/sys/kernel/random/boot_id", 5000)).Trim();
                if (!Guid.TryParseExact(boot, "D", out _) || boot == StateText(state, "boot_id"))
                    return;
                var rebooted = StateText(state, "boot_id").Length > 0;
                SaveConnectionState(new JsonObject { ["serialno"] = known, ["boot_id"] = boot });
                Rebooted = rebooted;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or TimeoutException)
            {
                NativeSafety.Cancellation.Value.ThrowIfCancellationRequested();
            }
        }
    }

    public bool ConsumeReboot()
    {
        lock (connectionGate)
        {
            var rebooted = Rebooted;
            Rebooted = false;
            return rebooted;
        }
    }

    private const string DeviceProofMark = "@@NEXUS-DEVICE@@";
    public virtual bool EnsureDevice()
    {
        lock (connectionGate)
        {
            if (NeedsSelection || SelectedSerial is not { } serial)
                return PickDevice()?.State == "device";
            string proof;
            try
            {
                proof = TargetedRead(serial, "sh -c " + NativeSafety.Quote("getprop ro.serialno; echo " + DeviceProofMark + "; cat /proc/sys/kernel/random/boot_id"), IdentityMs);
            }
            catch (Exception error) when (error is IOException or InvalidOperationException or TimeoutException)
            {
                NativeSafety.Cancellation.Value.ThrowIfCancellationRequested();
                ConnectionLost(serial);
                return PickDevice()?.State == "device";
            }
            var parts = proof.Split(DeviceProofMark, StringSplitOptions.None).Select(value => value.Trim()).ToArray();
            if (parts.Length != 2)
            {
                ConnectionLost(serial);
                throw new IOException("Incomplete fresh Android identity proof; no operation started");
            }
            AcceptStatusObservation(serial, parts[0], parts[1]);
            return true;
        }
    }

    public void AcceptStatusObservation(string serial, string hardwareIdentity, string boot)
    {
        lock (connectionGate)
        {
            if (SelectedSerial != serial)
                throw new IOException("Selected Android transport changed during the status read; no stale status returned");
            var state = ReadConnectionState();
            var known = KnownIdentity(state);
            var forced = ExplicitSerial == serial;
            if (hardwareIdentity.Length == 0 || !forced && (known.Length == 0 || hardwareIdentity != known))
            {
                ConnectionLost(serial);
                throw new IOException("Android hardware identity changed or became unreadable; no foreign status returned and no device adopted");
            }
            // A forced foreign device is explicit for this process only. It must
            // never change the remembered phone or its persistent boot identity.
            if (!Guid.TryParseExact(boot, "D", out _))
                throw new IOException("Android boot identity unreadable; status sample rejected");
            proofSerial = serial;
            proofHardware = hardwareIdentity;
            if (known.Length == 0 || hardwareIdentity != known)
                return;
            var before = StateText(state, "boot_id");
            if (before == boot)
                return;
            SaveConnectionState(new JsonObject { ["serialno"] = known, ["boot_id"] = boot });
            Rebooted |= before.Length > 0;
        }
    }

    private static bool ValidIpv4(string host) => Regex.IsMatch(host, @"\A\d{1,3}(?:\.\d{1,3}){3}\z") && IPAddress.TryParse(host, out var ip) && ip.AddressFamily == AddressFamily.InterNetwork;

    private static bool TryAddress(string value, out string host)
    {
        host = "";
        var parts = value.Split(':');
        if (parts.Length != 2 || !ValidIpv4(parts[0]) || !int.TryParse(parts[1], out var port) || port is < 1 or > 65535)
            return false;
        host = parts[0];
        return true;
    }

    public static IReadOnlyList<string> MdnsAddresses(string output) => Regex.Matches(output, @"_adb-tls-connect\._tcp\.?\s+(\d+\.\d+\.\d+\.\d+:\d+)").Select(m => m.Groups[1].Value).Where(a => TryAddress(a, out _)).Distinct(StringComparer.Ordinal).ToList();

    public static byte[] AdbHello()
    {
        var payload = "host::\0"u8.ToArray();
        var message = new byte[24 + payload.Length];
        uint[] fields = [Cnxn, 0x01000001, 256 * 1024, (uint)payload.Length, (uint)payload.Sum(b => b), Cnxn ^ uint.MaxValue];
        for (var i = 0; i < fields.Length; i++)
            BinaryPrimitives.WriteUInt32LittleEndian(message.AsSpan(i * 4, 4), fields[i]);
        payload.CopyTo(message, 24);
        return message;
    }

    public static bool SpeaksAdb(ReadOnlySpan<byte> response)
    {
        if (response.Length < 24)
            return false;
        var command = BinaryPrimitives.ReadUInt32LittleEndian(response[..4]);
        return command is Cnxn or Auth or Stls && BinaryPrimitives.ReadUInt32LittleEndian(response.Slice(20, 4)) == (command ^ uint.MaxValue);
    }

    public static bool SameSubnet(IPAddress local, IPAddress remote, int prefix = 24)
    {
        if (local.AddressFamily != AddressFamily.InterNetwork || remote.AddressFamily != AddressFamily.InterNetwork || prefix is < 0 or > 32)
            return false;
        var mask = prefix == 0 ? 0u : uint.MaxValue << (32 - prefix);
        return (BinaryPrimitives.ReadUInt32BigEndian(local.GetAddressBytes()) & mask) == (BinaryPrimitives.ReadUInt32BigEndian(remote.GetAddressBytes()) & mask);
    }

    protected virtual bool SameWifiSubnet(string host)
    {
        if (!ValidIpv4(host))
            return false;
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.Connect(new IPEndPoint(IPAddress.Parse(host), 9)); // Route selection only; no packet is sent.
            return socket.LocalEndPoint is IPEndPoint local && SameSubnet(local.Address, IPAddress.Parse(host));
        }
        catch (SocketException) { return false; }
    }

    /// <summary>Whether a device is there, were it only to refuse the port. Windows tries a refused port again and tells it
    /// after two seconds: the scan's own attempts are too short to see one.</summary>
    internal static async Task<bool> AnswersAsync(string host, int port, CancellationToken until)
    {
        using var socket = new TcpClient(AddressFamily.InterNetwork);
        try
        {
            await socket.ConnectAsync(IPAddress.Parse(host), port, until);
            return true;
        }
        catch (SocketException error) { return error.SocketErrorCode is SocketError.ConnectionRefused or SocketError.ConnectionReset; }
        catch (OperationCanceledException) { return false; }
    }

    /// <summary>The ports that speak ADB there, and whether anything answers at all: asked on the last known port for as long
    /// as the scan lasts, which it neither slows nor changes.</summary>
    protected virtual IReadOnlyList<int> FindAdbPorts(string host, int lastPort, out bool answered)
    {
        answered = false;
        if (!ValidIpv4(host))
            return [];
        var found = new ConcurrentBag<int>();
        var cancellation = NativeSafety.Cancellation.Value;
        using var scanned = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        var answers = AnswersAsync(host, lastPort, scanned.Token);
        Parallel.ForEachAsync(Enumerable.Range(30000, 20000), new ParallelOptions { MaxDegreeOfParallelism = 800, CancellationToken = cancellation }, async (port, token) =>
        {
            using var socket = new TcpClient(AddressFamily.InterNetwork);
            try
            {
                using (var connect = CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    connect.CancelAfter(400);
                    await socket.ConnectAsync(IPAddress.Parse(host), port, connect.Token);
                }
                using var handshake = CancellationTokenSource.CreateLinkedTokenSource(token);
                handshake.CancelAfter(1000);
                using var stream = socket.GetStream();
                await stream.WriteAsync(AdbHello(), handshake.Token);
                var header = new byte[24];
                await stream.ReadExactlyAsync(header, handshake.Token);
                if (SpeaksAdb(header))
                    found.Add(port);
            }
            catch (Exception error) when (error is IOException or SocketException or OperationCanceledException)
            {
                token.ThrowIfCancellationRequested();
            }
        }).GetAwaiter().GetResult();
        scanned.Cancel();
        answered = answers.GetAwaiter().GetResult();
        return found.Order().ToArray();
    }

    private List<(DeviceInfo Device, string Identity)> SearchWifi(JsonObject remembered, string known, bool scan)
    {
        if (ConnectionClock < absentUntil)
            return [];
        var address = StateText(remembered, "address");
        if (address.Length > 0 && !TryAddress(address, out _))
            throw new IOException("Saved Android Wi-Fi address is invalid; no network scan attempted");
        if (address.Length > 0 && TryWifi(address, known, registered: true))
            return Mine(GetDevices(), known);
        string mdns;
        try
        {
            mdns = RunHost("mdns services", 10000).Stdout;
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or TimeoutException)
        {
            NativeSafety.Cancellation.Value.ThrowIfCancellationRequested();
            mdns = "";
        }
        var announced = MdnsAddresses(mdns);
        foreach (var candidate in announced.Where(a => a != address))
            if (TryWifi(candidate, known))
                return Mine(GetDevices(), known);
        // A phone whose link has just dropped still ends the old session: it takes the handshake, then hangs up once. Still
        // announcing itself at that very address, it is asked a second time.
        if (address.Length > 0 && announced.Contains(address))
        {
            ConnectionWait(500);
            NativeSafety.Cancellation.Value.ThrowIfCancellationRequested();
            if (TryWifi(address, known))
                return Mine(GetDevices(), known);
        }
        if (!scan)
            return [];
        absentCause = "";
        if (TryAddress(address, out var host) && SameWifiSubnet(host))
        {
            var ports = FindAdbPorts(host, int.Parse(address[(host.Length + 1)..], CultureInfo.InvariantCulture), out var answered);
            foreach (var port in ports.Where(p => p is >= 30000 and < 50000 && $"{host}:{p}" != address).Distinct().Order().Take(MaxWifiAttempts))
                if (TryWifi($"{host}:{port}", known))
                    return Mine(GetDevices(), known);
            // ADB there, but not this phone's or not paired any more: neither cause holds.
            if (ports.Count == 0)
                absentCause = answered ? "The phone's last Wi-Fi address answers, but wireless debugging looks off (or another device now has that address). "
                    : "Nothing answers at the phone's last Wi-Fi address (off, away from this Wi-Fi, or its address changed). ";
        }
        absentUntil = ConnectionClock + AbsentSeconds;
        return [];
    }

    public DeviceInfo ConnectRemembered(bool scan = true)
    {
        lock (connectionGate)
        {
            NativeSafety.Cancellation.Value.ThrowIfCancellationRequested();
            if (ExplicitSerial is { Length: > 0 } forced)
            {
                SafeSerial(forced);
                var devices = GetDevices();
                if (IsWirelessSerial(forced) && devices.All(d => d.State != "device" || d.Serial != forced))
                {
                    RunHost("connect " + forced, 8000);
                    devices = GetDevices();
                }
                var explicitDevice = devices.SingleOrDefault(d => d.Serial == forced && d.State == "device");
                if (explicitDevice is null)
                {
                    SelectedSerial = null;
                    selectedExplicitly = false;
                    throw new IOException(RequestedSerial is { Length: > 0 } ? $"Requested phone {forced} is no longer connected; no other phone used" : "Device set by NEXUS_ANDROID_SERIAL is unreachable");
                }
                SelectedSerial = explicitDevice.Serial;
                selectedExplicitly = true;
                return explicitDevice;
            }
            var remembered = ReadConnectionState();
            var known = KnownIdentity(remembered);
            var devicesNow = GetDevices();
            var mine = Mine(devicesNow, known);
            if (mine.Count == 0 && devicesNow.Any(d => d.State == "offline"))
            {
                RunHost("reconnect offline", 10000);
                for (var attempt = 0; attempt < 10 && mine.Count == 0; attempt++)
                {
                    ConnectionWait(500);
                    mine = Mine(GetDevices(), known);
                }
            }
            if (mine.Count == 0 && known.Length > 0)
                mine = SearchWifi(remembered, known, scan);
            if (mine.Count == 0)
            {
                SelectedSerial = null;
                selectedExplicitly = false;
                if (devicesNow.Any(d => d.State == "unauthorized"))
                    throw new IOException("Phone not authorized: accept Allow USB debugging on its screen");
                if (devicesNow.Any(d => d.State == "no permissions"))
                    throw new IOException("USB permissions block ADB; no phone selected");
                throw new IOException(known.Length == 0 ? "No phone registered yet: one authorized USB phone is required; unknown Wi-Fi devices and emulators are ignored" : (ConnectionClock < absentUntil ? absentCause : "") + "Registered phone not found; unrelated devices ignored. Connect its USB cable or enable its paired wireless debugging" + (ConnectionClock < absentUntil ? $". Next Wi-Fi search in {Math.Ceiling(absentUntil - ConnectionClock)} s; USB is checked immediately" : ""));
            }
            var chosen = mine.OrderBy(m => IsWirelessSerial(m.Device.Serial)).ThenBy(m => m.Device.Serial, StringComparer.Ordinal).First();
            if (!IsWirelessSerial(chosen.Device.Serial))
            {
                try
                {
                    RememberUsb(chosen.Device, chosen.Identity, remembered);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { NativeSafety.Cancellation.Value.ThrowIfCancellationRequested(); }
            }
            else if (TryAddress(chosen.Device.Serial, out _) && chosen.Device.Serial != StateText(remembered, "address"))
            {
                SaveConnectionState(new JsonObject { ["serialno"] = chosen.Identity, ["address"] = chosen.Device.Serial });
            }
            SelectedSerial = chosen.Device.Serial;
            selectedExplicitly = false;
            absentUntil = 0;
            NoteBoot();
            proofSerial = chosen.Device.Serial;
            proofHardware = chosen.Identity;
            return chosen.Device;
        }
    }

    /// <summary>A connected phone as a person names it: the name set in its settings, else its market name or model.</summary>
    public sealed record PhoneEntry(string Serial, string Identity, string Name, IReadOnlyList<string> Names, bool Registered, bool IsUsb);

    private const string NameMark = "@@NEXUS-NAME@@";

    /// <summary>Every phone ADB reaches right now (emulators only when NEXUS_ANDROID_SERIAL names one), read-only:
    /// nothing is selected, connected or remembered.</summary>
    public List<PhoneEntry> Phones()
    {
        lock (connectionGate)
        {
            var state = ReadConnectionState();
            var known = KnownIdentity(state);
            var phones = new List<PhoneEntry>();
            foreach (var device in GetDevices().Where(d => d.State == "device" && (!d.Serial.StartsWith("emulator-", StringComparison.Ordinal) || d.Serial == ForcedDeviceSerial)))
            {
                string[] parts;
                try
                {
                    parts = TargetedRead(device.Serial, "sh -c " + NativeSafety.Quote($"getprop ro.serialno; echo {NameMark}; settings get global device_name; echo {NameMark}; getprop ro.product.marketname; echo {NameMark}; getprop ro.product.model")).Split(NameMark).Select(part => part.Trim()).ToArray();
                }
                catch (Exception error) when (error is IOException or InvalidOperationException or TimeoutException)
                {
                    NativeSafety.Cancellation.Value.ThrowIfCancellationRequested();
                    parts = [];
                }
                string Part(int index) => index < parts.Length && parts[index] is { Length: > 0 } value && value != "null" ? value : "";
                var names = new[] { Part(1), Part(2), Part(3), device.Model }.Where(name => name.Length > 0).Distinct(StringComparer.Ordinal).ToList();
                var identity = Part(0);
                // An unreadable identity on the transport the registered phone was last seen on is still that phone:
                // never "the other phone" with its own screen state and accords.
                var registered = known.Length > 0 && (identity == known || identity.Length == 0 && (device.Serial == StateText(state, "usb") || device.Serial == StateText(state, "address")));
                phones.Add(new(device.Serial, registered && identity.Length == 0 ? known : identity, names.FirstOrDefault() ?? device.Serial, names, registered, device.IsUsb));
            }
            return phones;
        }
    }

    private static string PhoneKey(PhoneEntry phone) => phone.Identity.Length > 0 ? phone.Identity : phone.Serial;
    /// <summary>One entry per phone (the same phone over USB and Wi-Fi counts once), USB first.</summary>
    public static List<PhoneEntry> OnePerPhone(IEnumerable<PhoneEntry> phones) => phones.GroupBy(PhoneKey, StringComparer.Ordinal).Select(g => g.OrderBy(p => !p.IsUsb).First()).ToList();
    // Case, spaces, punctuation and accents ignored: "Téléphone pro" is "telephonepro".
    private static string NameKey(string name) => NativeSafety.Normalize(name).Replace(" ", "", StringComparison.Ordinal);
    public static string Describe(IEnumerable<PhoneEntry> phones) => string.Join(" · ", OnePerPhone(phones).Select(p => $"{p.Name} ({(p.Registered ? "registered, " : "")}{(p.IsUsb ? "USB" : "Wi-Fi")}, serial {p.Serial})")) is { Length: > 0 } list ? list : "none";

    /// <summary>The phone a call's `device` argument names: its exact ADB serial, else a name it reports (whole name,
    /// then part of it, case and spaces ignored). Null when nothing is named or the name is the registered phone's,
    /// which then keeps its usual route (USB first, its Wi-Fi otherwise), unless NEXUS_ANDROID_SERIAL sends that route
    /// to another phone. Several phones matching, or none: refused,
    /// with the phones connected, never a guess.</summary>
    public PhoneEntry? ResolveDevice(string? wanted)
    {
        if (wanted is null)
            return null;
        wanted = wanted.Trim();
        // A blank name is a mistake, not "the registered phone": refused rather than sent to the wrong phone.
        if (wanted.Length == 0)
            throw new ArgumentException("device is blank: give a phone's name or serial, or leave it out for the registered phone");
        var phones = Phones();
        var matches = phones.Where(p => p.Serial == wanted).ToList();
        var key = NameKey(wanted);
        if (matches.Count == 0 && key.Length > 0)
            matches = phones.Where(p => p.Names.Any(n => NameKey(n) == key)).ToList();
        if (matches.Count == 0 && key.Length >= 3)
            matches = phones.Where(p => p.Names.Any(n => NameKey(n).Contains(key, StringComparison.Ordinal))).ToList();
        if (matches.Count == 0)
            throw new IOException($"No connected phone matches device \"{wanted}\"; nothing done. Connected: {Describe(phones)}");
        // The same phone over USB and Wi-Fi is one phone: USB first, as for the registered phone.
        if (matches.Select(PhoneKey).Distinct(StringComparer.Ordinal).Count() > 1)
            throw new IOException($"Several phones match device \"{wanted}\"; nothing done. Name one by its serial: {Describe(matches)}");
        var chosen = matches.OrderBy(m => !m.IsUsb).First();
        if (chosen.Registered && (ForcedDeviceSerial is not { } forced || matches.Any(m => m.Serial == forced)))
            return null;
        // Its screen state, last input, video and accords follow the phone by its identity: without it, the same phone
        // could count as another one at the next call.
        if (chosen.Identity.Length == 0)
            throw new IOException($"{chosen.Name} ({chosen.Serial}) did not report its hardware identity; nothing done, try again");
        return chosen;
    }
}
