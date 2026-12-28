using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace NexusAndroid.Tests;

/// <summary>Run the installer's real token function in separate Windows PowerShell 5.1 processes, without installing
/// anything or changing the user's environment. A barrier makes both installers enter token initialization together.</summary>
public sealed class InstallerTokenTests
{
    private static string InstallerSource([CallerFilePath] string source = "") =>
        File.ReadAllText(Path.Join(Path.GetDirectoryName(source)!, "..", "get.ps1"));

    private static string TokenFunction()
    {
        var installer = InstallerSource();
        var start = installer.IndexOf("function Get-SharedToken(", StringComparison.Ordinal);
        var end = installer.IndexOf("function Install-Daemon(", start, StringComparison.Ordinal);
        return installer[start..end];
    }

    [Fact]
    public async Task WindowsPowerShellPrefersItsOwnStandardModulesOverInheritedCoreModules()
    {
        var home = Path.Join(TestPaths.Root, "install-modules-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(home);
        var script = Path.Join(home, "module-fixture.ps1");
        var installer = InstallerSource();
        var prefix = installer[..installer.IndexOf("$Repository =", StringComparison.Ordinal)];
        File.WriteAllText(script, prefix + "\n(Get-FileHash -LiteralPath $env:NEXUS_TEST_READY -Algorithm SHA256).Hash | Set-Content -LiteralPath $env:NEXUS_TEST_RESULT\n");
        var input = Path.Join(home, "input.txt");
        File.WriteAllText(input, "synthetic checksum input");
        var result = Path.Join(home, "result.txt");
        var desktopModules = Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "Modules");
        var coreModules = Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PowerShell", "7", "Modules");
        Assert.True(Directory.Exists(coreModules), "PowerShell 7 is required for the inherited-module regression fixture.");
        var start = new ProcessStartInfo(Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe"))
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
        foreach (var arg in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script })
            start.ArgumentList.Add(arg);
        start.Environment["PSModulePath"] = coreModules + ";" + desktopModules;
        start.Environment["NEXUS_TEST_READY"] = input;
        start.Environment["NEXUS_TEST_RESULT"] = result;
        using var process = Process.Start(start)!;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        finally { if (!process.HasExited) process.Kill(true); }
        Assert.True(process.ExitCode == 0, await process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken));
        Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(input))), File.ReadAllText(result).Trim());
    }

    [Theory]
    [InlineData("releases\\2.0.0\\NexusAndroid.exe", true)]
    [InlineData("ABSOLUTE", true)]
    [InlineData("releases\\1.0.0\\NexusAndroid.exe", false)]  // setup stopped before recording the new engine
    [InlineData(null, false)]
    public async Task OlderReleasesGoOnlyOnceTheEnginePointerNamesTheNewOne(string? recorded, bool removed)
    {
        var installer = InstallerSource();
        // Order in the installer: setup (which writes engine.txt) runs before the older versions are removed.
        Assert.True(installer.IndexOf("& $exe @setup", StringComparison.Ordinal) < installer.IndexOf("Remove-OldReleases $exe", StringComparison.Ordinal));
        var start = installer.IndexOf("function Remove-OldReleases(", StringComparison.Ordinal);
        var function = installer[start..installer.IndexOf("function Get-SharedToken(", start, StringComparison.Ordinal)];
        // With the functions it calls to tell a folder still in use (Get-EngineImages, Test-FolderInUse).
        var inUse = installer.IndexOf("function Get-EngineImages", StringComparison.Ordinal);
        function = installer[inUse..installer.IndexOf("function Install-NexusAndroid", inUse, StringComparison.Ordinal)] + "\n" + function;
        var home = Path.Join(TestPaths.Root, "install-releases-" + Guid.NewGuid().ToString("N") + " A&B (x86)");
        var state = Path.Join(home, ".nexus", "nexus-android");
        var exe = Path.Join(state, "releases", "2.0.0", "NexusAndroid.exe");
        foreach (var version in new[] { "1.0.0", "2.0.0" })
        {
            Directory.CreateDirectory(Path.Join(state, "releases", version));
            File.WriteAllText(Path.Join(state, "releases", version, "NexusAndroid.exe"), "fixture");
        }
        if (recorded is not null)
            File.WriteAllText(Path.Join(state, "engine.txt"), (recorded == "ABSOLUTE" ? exe : recorded) + "\r\n");
        var script = Path.Join(home, "releases-fixture.ps1");
        File.WriteAllText(script, """
            $ErrorActionPreference = 'Stop'
            $Pack = $true
            $UserHome = $env:NEXUS_TEST_HOME
            function Say([string]$Text, [string]$Color = 'Gray') { }
            """ + "\n" + function + "\nRemove-OldReleases $env:NEXUS_TEST_EXE\n");
        var executable = Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");
        var info = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
        foreach (var arg in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script })
            info.ArgumentList.Add(arg);
        info.Environment["NEXUS_TEST_HOME"] = home;
        info.Environment["NEXUS_TEST_EXE"] = exe;
        using var process = Process.Start(info)!;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        finally { if (!process.HasExited) process.Kill(true); }
        Assert.True(process.ExitCode == 0, await process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken));
        Assert.True(File.Exists(exe));
        Assert.Equal(!removed, Directory.Exists(Path.Join(state, "releases", "1.0.0")));
    }

    /// <summary>An update started the new daemon while the former one still held the port: it ended at once. The scheduled
    /// tasks, the port and the waits are fixtures.</summary>
    [Theory]
    [InlineData(3, "request=force get.ps1 pid:4242 waits=3 started=1 result=task")]
    [InlineData(0, "request= waits=0 started=1 result=task")]
    [InlineData(1000, "request=force get.ps1 pid:4242 waits=60 started=0 result=waiting")]
    public async Task ANewDaemonStartsOnceTheFormerOneHasLeftThePort(int held, string expected)
    {
        var installer = InstallerSource();
        var start = installer.IndexOf("function Get-SharedToken(", StringComparison.Ordinal);
        var functions = installer[start..installer.IndexOf("$Results = [ordered]@{}", start, StringComparison.Ordinal)];
        var home = Path.Join(TestPaths.Root, "install-daemon-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(home);
        var script = Path.Join(home, "daemon-fixture.ps1");
        File.WriteAllText(script, "$held = " + held + "\n" + """
            $ErrorActionPreference = 'Stop'
            $Sandbox = $true
            $UserHome = $env:NEXUS_TEST_HOME
            $Results = @{}
            $script:registered = $true; $script:started = 0; $script:waits = 0
            function Say([string]$Text) { }
            """ + "\n" + functions + "\n" + """
            function Get-ScheduledTask($TaskName, $ErrorAction) {
                if ($TaskName -eq 'NexusAndroid MCP Daemon' -and $script:registered) { [pscustomobject]@{ State = 'Ready'; Actions = @([pscustomobject]@{ Arguments = $script:arguments }) } }
            }
            function New-ScheduledTaskAction($Execute, $Argument, $WorkingDirectory) { [pscustomobject]@{ Arguments = $Argument } }
            function New-ScheduledTaskSettingsSet { }
            function New-ScheduledTaskPrincipal { }
            function New-ScheduledTaskTrigger { }
            function Unregister-ScheduledTask { $script:registered = $false }
            function Register-ScheduledTask { $script:registered = $true }
            function Start-ScheduledTask { $script:started++ }
            function Start-Sleep { $script:waits++ }
            function Get-NetTCPConnection { if ($script:waits -lt $held) { [pscustomobject]@{ OwningProcess = 4242 } } }
            $script:arguments = 'the former build'
            Install-Daemon 'C:\fixture\NexusAndroid.exe' 3>$null
            $request = Join-Path $UserHome '.nexus\nexus-android\daemon-restart.request'
            $text = if (Test-Path -LiteralPath $request) { [IO.File]::ReadAllText($request) } else { '' }
            [IO.File]::WriteAllText($env:NEXUS_TEST_RESULT, "request=$text waits=$script:waits started=$script:started result=$($Results['Daemon'])")
            """);
        var result = Path.Join(home, "result.txt");
        using var process = Start(script, home, "", "", result);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        finally { if (!process.HasExited) process.Kill(true); }
        Assert.True(process.ExitCode == 0, await process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken));
        Assert.Equal(expected, File.ReadAllText(result));
    }

    private static Process Start(string script, string home, string ready, string go, string result)
    {
        var executable = Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script })
            start.ArgumentList.Add(arg);
        start.Environment["NEXUS_TEST_HOME"] = home;
        start.Environment["NEXUS_TEST_READY"] = ready;
        start.Environment["NEXUS_TEST_GO"] = go;
        start.Environment["NEXUS_TEST_RESULT"] = result;
        start.Environment["NEXUS_MCP_TOKEN_FILE"] = Path.Join(home, ".nexus", "mcp-token.txt");
        return Process.Start(start)!;
    }

    private static async Task WaitForFile(string file)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!File.Exists(file) && DateTime.UtcNow < deadline)
            await Task.Delay(10, TestContext.Current.CancellationToken);
        Assert.True(File.Exists(file), "PowerShell fixture did not reach the initialization barrier.");
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("preexisting-shared-token", false)]
    [InlineData("preexisting-shared-token", true)]
    public async Task SimultaneousInstallersKeepOneSharedToken(string? existing, bool daemonReading)
    {
        var home = Path.Join(TestPaths.Root, "install-token-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Join(home, ".nexus"));
        var file = Path.Join(home, ".nexus", "mcp-token.txt");
        if (existing is not null)
            File.WriteAllText(file, existing);
        // A daemon or caller may read the existing token while another installer resolves that same path.
        using var daemonRead = daemonReading ? File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read) : null;
        var script = Path.Join(home, "token-fixture.ps1");
        File.WriteAllText(script, """
            $ErrorActionPreference = 'Stop'
            $Sandbox = $true
            $UserHome = $env:NEXUS_TEST_HOME
            """ + "\n" + TokenFunction() + "\n" + """
            [IO.File]::WriteAllText($env:NEXUS_TEST_READY, 'ready')
            $deadline = [DateTime]::UtcNow.AddSeconds(30)
            while (-not (Test-Path -LiteralPath $env:NEXUS_TEST_GO)) {
                if ([DateTime]::UtcNow -ge $deadline) { throw 'Fixture barrier timed out.' }
                Start-Sleep -Milliseconds 10
            }
            $file = Get-SharedToken $false
            [IO.File]::WriteAllText($env:NEXUS_TEST_RESULT, [IO.File]::ReadAllText($file))
            """);
        var go = Path.Join(home, "go");
        var ready = new[] { Path.Join(home, "ready-1"), Path.Join(home, "ready-2") };
        var results = new[] { Path.Join(home, "result-1"), Path.Join(home, "result-2") };
        using var first = Start(script, home, ready[0], go, results[0]);
        using var second = Start(script, home, ready[1], go, results[1]);
        try
        {
            await Task.WhenAll(ready.Select(WaitForFile));
            File.WriteAllText(go, "go");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            await Task.WhenAll(first.WaitForExitAsync(timeout.Token), second.WaitForExitAsync(timeout.Token));
            foreach (var process in new[] { first, second })
                Assert.True(process.ExitCode == 0, await process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken));
            var token = File.ReadAllText(file);
            if (!string.IsNullOrEmpty(existing))
                Assert.Equal(existing, token);
            else
                Assert.Matches("^[a-f0-9]{64}$", token);
            Assert.All(results, result => Assert.Equal(token, File.ReadAllText(result)));
        }
        finally
        {
            foreach (var process in new[] { first, second }.Where(p => !p.HasExited))
                process.Kill(true);
        }
    }
}
