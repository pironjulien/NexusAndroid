using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace NexusAndroid;

/// <summary>Client of the adb server of this PC, over its loopback socket: what adb.exe does, without starting a process
/// for each command. Only reads the device list and runs commands (shell, exec-out); everything else stays with adb.exe.
/// <para>Null from any method: the command was not sent, adb.exe can run it (and start the server). Once its bytes have
/// left, an answer always comes back, never null: running it again could repeat a gesture.</para></summary>
internal sealed class AdbServer(int port)
{
    /// <summary>What a command left behind, as adb.exe gives it.</summary>
    internal sealed record Answer(int ExitCode, byte[] Output, byte[] Error);

    private const int DefaultPort = 5037;
    // A closed loopback port is refused after 2 s of silent retries by Windows; a listening one answers at once.
    private const int ConnectMs = 250;
    // The protocol writes the length of a request in four hexadecimal digits.
    private const int MaxRequest = 0xFFFF;
    private const string ShellService = "shell,v2,raw:", ExecService = "exec:";
    private const byte StdoutPacket = 1, StderrPacket = 2, ExitPacket = 3;
    // adb.exe leaves with 1 when the device cannot be reached, with 255 when the link ends before the exit code.
    private const int RefusedExit = 1, LostExit = 255;

    /// <summary>Per serial, asked again once its link was lost: the phone has the shell protocol that separates stderr and
    /// gives the exit code.</summary>
    private readonly ConcurrentDictionary<string, bool> shellV2 = new(StringComparer.Ordinal);

    /// <summary>The server adb.exe would use; null when NEXUS_ANDROID_ADB_SOCKET turns this client off, or when that
    /// server is not a TCP port of this PC.</summary>
    internal static AdbServer? FromEnvironment()
    {
        if (Environment.GetEnvironmentVariable("NEXUS_ANDROID_ADB_SOCKET")?.Trim().ToLowerInvariant() is "0" or "off" or "false" or "no")
            return null;
        return Port(Environment.GetEnvironmentVariable("ADB_SERVER_SOCKET"), Environment.GetEnvironmentVariable("ANDROID_ADB_SERVER_ADDRESS"), Environment.GetEnvironmentVariable("ANDROID_ADB_SERVER_PORT")) is { } port ? new(port) : null;
    }
    /// <summary>Loopback port named by adb's own variables (the socket one wins, as in adb); null for another PC, another
    /// kind of socket or an invalid value, which adb.exe then handles itself.</summary>
    internal static int? Port(string? socket, string? address, string? port)
    {
        var (host, number) = (address, port);
        if (socket is { Length: > 0 })
        {
            if (!socket.StartsWith("tcp:", StringComparison.Ordinal))
                return null;
            var colon = socket.LastIndexOf(':');
            (host, number) = (colon > 3 ? socket[4..colon] : "", socket[(colon + 1)..]);
        }
        if (host is { Length: > 0 } and not ("localhost" or "127.0.0.1"))
            return null;
        if (number is not { Length: > 0 })
            return socket is { Length: > 0 } ? null : DefaultPort;
        return int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value is > 0 and <= 65535 ? value : null;
    }

    /// <summary>A command adb.exe would send as it is: not an option of its own (-t, -x), not the interactive shell an
    /// empty one opens, and within the protocol's limit.</summary>
    internal static bool Takes(string command) => !string.IsNullOrWhiteSpace(command) && command[0] != '-' && !command.Contains('\0')
        && ShellService.Length + Encoding.UTF8.GetByteCount(command) <= MaxRequest;

    /// <summary>The lines of `adb devices -l`; null when the server did not give them.</summary>
    public async Task<string?> DevicesAsync(CancellationToken cancellation)
    {
        var (text, refusal) = await QueryAsync("host:devices-l", cancellation);
        return refusal is null ? text : null;
    }

    public async Task<Answer?> ShellAsync(string serial, string command, CancellationToken cancellation)
    {
        if (!shellV2.TryGetValue(serial, out var supported))
        {
            var (features, refusal) = await QueryAsync("host-serial:" + serial + ":features", cancellation);
            if (refusal is not null)
                return Refused(refusal);
            if (features is null)
                return null;
            shellV2[serial] = supported = features.Split(',').Any(feature => feature.Trim() == "shell_v2");
        }
        return supported ? await RunAsync(serial, ShellService + command, ReadPacketsAsync, cancellation) : null;
    }

    public Task<Answer?> ExecAsync(string serial, string command, CancellationToken cancellation) => RunAsync(serial, ExecService + command, async (stream, token) =>
    {
        // Raw bytes to the end of the connection: no exit code in this service, as with adb.exe.
        using var output = new MemoryStream();
        await stream.CopyToAsync(output, token);
        return new Answer(0, output.ToArray(), []);
    }, cancellation);

    private async Task<Answer?> RunAsync(string serial, string service, Func<Stream, CancellationToken, Task<Answer>> read, CancellationToken cancellation)
    {
        using var socket = await ConnectAsync(cancellation);
        if (socket is null)
            return null;
        using var stream = new NetworkStream(socket);
        try
        {
            await SendAsync(stream, "host:transport:" + serial, cancellation);
            if (await RefusalAsync(stream, cancellation) is { } refusal)
            {
                shellV2.TryRemove(serial, out _);  // the device that comes back may be another one
                return Refused(refusal);
            }
        }
        catch (IOException) { return null; /* closed before the command: nothing was sent */ }
        try
        {
            await SendAsync(stream, service, cancellation);
            return await RefusalAsync(stream, cancellation) is { } refusal ? Lost(serial, refusal) : await read(stream, cancellation);
        }
        catch (IOException) { return Lost(serial, "closed"); }
    }

    private async Task<(string? Text, string? Refusal)> QueryAsync(string request, CancellationToken cancellation)
    {
        using var socket = await ConnectAsync(cancellation);
        if (socket is null)
            return (null, null);
        using var stream = new NetworkStream(socket);
        try
        {
            await SendAsync(stream, request, cancellation);
            return await RefusalAsync(stream, cancellation) is { } refusal ? (null, refusal) : (await ReadTextAsync(stream, cancellation), null);
        }
        catch (IOException) { return (null, null); }
    }

    private async Task<Socket?> ConnectAsync(CancellationToken cancellation)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(ConnectMs);
        try
        {
            await socket.ConnectAsync(new IPEndPoint(IPAddress.Loopback, port), limit.Token);
            return socket;
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException)
        {
            socket.Dispose();
            cancellation.ThrowIfCancellationRequested();
            return null;
        }
    }

    private static async Task SendAsync(Stream stream, string request, CancellationToken cancellation) =>
        await stream.WriteAsync(Encoding.UTF8.GetBytes(Encoding.UTF8.GetByteCount(request).ToString("x4", CultureInfo.InvariantCulture) + request), cancellation);

    /// <summary>Null when the server accepts the request, else its reason.</summary>
    private static async Task<string?> RefusalAsync(Stream stream, CancellationToken cancellation)
    {
        var status = new byte[4];
        await stream.ReadExactlyAsync(status, cancellation);
        if (status.AsSpan().SequenceEqual("OKAY"u8))
            return null;
        return status.AsSpan().SequenceEqual("FAIL"u8) ? await ReadTextAsync(stream, cancellation) : throw new IOException("Not an adb server answer");
    }

    private static async Task<string> ReadTextAsync(Stream stream, CancellationToken cancellation)
    {
        var size = new byte[4];
        await stream.ReadExactlyAsync(size, cancellation);
        if (!int.TryParse(Encoding.ASCII.GetString(size), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var length))
            throw new IOException("Not an adb server answer");
        var text = new byte[length];
        await stream.ReadExactlyAsync(text, cancellation);
        return Encoding.UTF8.GetString(text);
    }

    /// <summary>Packets of the shell protocol (one byte of kind, four of length) up to the exit code, always the last.</summary>
    private static async Task<Answer> ReadPacketsAsync(Stream stream, CancellationToken cancellation)
    {
        using var reader = new BufferedStream(stream, 65536);
        using var output = new MemoryStream();
        using var error = new MemoryStream();
        var header = new byte[5];
        var buffer = new byte[65536];
        while (true)
        {
            await reader.ReadExactlyAsync(header, cancellation);
            var left = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(1));
            if (header[0] == ExitPacket)
            {
                await reader.ReadExactlyAsync(buffer.AsMemory(0, 1), cancellation);
                return new Answer(buffer[0], output.ToArray(), error.ToArray());
            }
            var target = header[0] switch { StdoutPacket => output, StderrPacket => error, _ => null };
            while (left > 0)
            {
                var read = await reader.ReadAsync(buffer.AsMemory(0, (int)Math.Min(left, buffer.Length)), cancellation);
                if (read == 0)
                    throw new EndOfStreamException();
                target?.Write(buffer, 0, read);
                left -= (uint)read;
            }
        }
    }

    /// <summary>The device cannot be reached: adb.exe would only say it again. Any other refusal is left to it (null).</summary>
    private static Answer? Refused(string reason) => AdbClient.LinkLost(reason) || reason.Contains("unauthorized", StringComparison.Ordinal) || reason.Contains("more than one device", StringComparison.Ordinal)
        ? new(RefusedExit, [], Encoding.UTF8.GetBytes("adb.exe: " + reason)) : null;

    /// <summary>The link ended after the command left: worded for <see cref="AdbClient.LinkLost"/>, which makes the effect
    /// of a gesture unknown. What the phone had already written is dropped: it is not the whole answer.</summary>
    private Answer Lost(string serial, string reason)
    {
        shellV2.TryRemove(serial, out _);
        return new(LostExit, [], Encoding.UTF8.GetBytes("error: " + reason + " (transport closed after the command was sent, its effect is unknown)"));
    }
}
