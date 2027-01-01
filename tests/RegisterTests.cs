using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace NexusAndroid.Tests.Registration;

/// <summary>Server declaration to the AI apps (Register, native/Setup.cs; former test_register.py). Every test runs in a
/// temporary home under TestPaths.Root (APPDATA and LOCALAPPDATA inside it), with a PATH holding no `claude` or `codex`
/// CLI: the real user profile and the real CLIs are never touched.</summary>
public sealed class RegisterTests : IDisposable
{
    private readonly string home;
    private readonly string executable;
    private readonly (string Home, string Executable, string PluginSource, string? Launcher, Func<Action<string>, string> FindAdb) saved = (Register.Home, Register.Executable, Register.PluginSource, Register.Launcher, Setup.FindAdb);
    private readonly Dictionary<string, string?> environment = new(StringComparer.Ordinal);

    public RegisterTests()
    {
        home = Path.Join(TestPaths.Root, "register", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(home);
        var noTools = Path.Join(home, "empty-path");
        Directory.CreateDirectory(noTools);
        executable = Path.Join(home, "Program Files", "NexusAndroid", "NexusAndroid.exe");
        Set("APPDATA", Path.Join(home, "AppData", "Roaming"));
        Set("LOCALAPPDATA", Path.Join(home, "AppData", "Local"));
        Set("PATH", noTools);  // never the real `claude` or `codex` CLI
        foreach (var name in new[] { "NEXUS_PACK", "NEXUS_PACK_APPS", "NEXUS_PACK_TARGETS" })
            Set(name, null);
        Register.Home = home;
        Register.Executable = executable;
        Register.PluginSource = PluginFiles();
    }

    public void Dispose()
    {
        (Register.Home, Register.Executable, Register.PluginSource, Register.Launcher, Setup.FindAdb) = saved;
        foreach (var (name, value) in environment)
            Environment.SetEnvironmentVariable(name, value);
    }

    private void Set(string name, string? value)
    {
        if (!environment.ContainsKey(name))
            environment[name] = Environment.GetEnvironmentVariable(name);
        Environment.SetEnvironmentVariable(name, value);
    }

    /// <summary>Antigravity plugin files as shipped next to the executable, else the repository's plugin folder.</summary>
    private static string PluginFiles([CallerFilePath] string source = "")
    {
        var shipped = Path.Join(AppContext.BaseDirectory, "plugin");
        if (File.Exists(Path.Join(shipped, "plugin.json")))
            return shipped;
        var repository = Path.GetFullPath(Path.Join(Path.GetDirectoryName(source)!, "..", "plugin"));
        Assert.True(File.Exists(Path.Join(repository, "plugin.json")), "plugin files not found: " + repository);
        return repository;
    }

    private string At(params string[] parts) => Path.Join([home, .. parts]);

    private static void WriteText(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private static string ReadText(string path) => File.ReadAllText(path);

    private static JsonObject ReadJson(string path) => JsonNode.Parse(ReadText(path))!.AsObject();

    private static void AssertJson(string expected, JsonNode? actual) =>
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), actual), $"expected {expected}\nactual   {actual?.ToJsonString() ?? "null"}");

    private JsonObject Entry() => new() { ["command"] = executable, ["args"] = new JsonArray("--mcp") };

    private static void AssertResults(Dictionary<string, string> actual, params (string Client, string Result)[] expected) =>
        Assert.Equal(expected.ToDictionary(e => e.Client, e => e.Result).OrderBy(p => p.Key, StringComparer.Ordinal), actual.OrderBy(p => p.Key, StringComparer.Ordinal));

    // ------------------------------------------------------------------ scenarios

    [Fact]
    public void CodexKeepsWhatTheUserAddedAndEveryTableOfTheirs()
    {
        var folder = Path.Join(Register.Home, ".codex");
        Directory.CreateDirectory(folder);
        var file = Path.Join(folder, "config.toml");
        const string hook = "[[hooks.PreToolUse.hooks]]\ntype = \"command\"\ncommand = \"check\"\n";
        File.WriteAllText(file, $"[[hooks.PreToolUse]]\nmatcher = \"a\"\n{hook}[[hooks.PreToolUse]]\nmatcher = \"b\"\n{hook}[mcp_servers.nexus-android]\ncommand = 'C:\\old\\NexusAndroid.exe'\nargs = [\n  \"--mcp\",\n]\nenabled = false\n[mcp_servers.nexus-android.env]\nNEXUS_JOURNAL = \"0\"\n");
        Assert.Equal("declared", Register.Codex());
        var text = File.ReadAllText(file);
        Assert.Equal(2, text.Split(hook).Length - 1);
        Assert.Contains("args = [\"--mcp\"]\nstartup_timeout_sec = 60\ntool_timeout_sec = 900\nenabled = false\n", text);
        Assert.Contains("[mcp_servers.nexus-android.env]\nNEXUS_JOURNAL = \"0\"", text);
        Assert.DoesNotContain("\n]", text);
        Assert.Equal("already declared", Register.Codex());
    }

    [Fact]
    public void WhatTheUserAddedToOurEntryOutlivesAnUpdate()
    {
        var file = Path.Join(Register.Home, "user-entry.json");
        File.WriteAllText(file, """{"mcpServers": {"nexus-android": {"command": "C:\\old\\NexusAndroid.exe", "args": ["--mcp"], "env": {"NEXUS_JOURNAL": "0"}, "disabled": true}}}""");
        Assert.Equal("declared", Register.SetJsonServer(file, Register.Entry()));
        var entry = JsonNode.Parse(File.ReadAllText(file))!["mcpServers"]!["nexus-android"]!;
        Assert.Equal("0", entry["env"]!["NEXUS_JOURNAL"]!.ToString());
        Assert.True(entry["disabled"]!.GetValue<bool>());
        Assert.Equal(Register.Command, entry["command"]!.ToString());
        Assert.Equal("already declared", Register.SetJsonServer(file, Register.Entry()));
    }

    [Fact]
    public void NothingInstalled()
    {
        Assert.Empty(Register.DeclareAll());
    }

    [Fact]
    public void EveryClientDeclared()
    {
        WriteText(At(".claude.json"), """{"mcpServers": {"other": {"command": "x"}}}""");
        WriteText(At(".codex", "config.toml"), "model = \"gpt\"\n\n[mcp_servers.other]\ncommand = \"x\"\n");
        Directory.CreateDirectory(At(".gemini", "antigravity"));
        Directory.CreateDirectory(At("AppData", "Roaming", "Claude"));
        var store = At("AppData", "Local", "Packages", "AnthropicPBC.Claude_abc", "LocalCache", "Roaming", "Claude");
        Directory.CreateDirectory(store);

        AssertResults(Register.DeclareAll(), ("Claude Code", "declared"), ("Codex", "declared"), ("Antigravity", "plugin"),
            ("Claude Desktop", "declared"), ("Claude Desktop (2)", "declared"));

        var claude = ReadJson(At(".claude.json"))["mcpServers"]!.AsObject();
        AssertJson("""{"command": "x"}""", claude["other"]);
        var declared = Entry();
        declared.Insert(0, "type", "stdio");
        Assert.True(JsonNode.DeepEquals(declared, claude["nexus-android"]), claude["nexus-android"]?.ToJsonString());

        var codex = Toml.Parse(ReadText(At(".codex", "config.toml")));
        Assert.Equal("gpt", codex[""]["model"]);
        Assert.Equal(new Dictionary<string, object> { ["command"] = "x" }, codex["mcp_servers.other"]);
        var server = codex["mcp_servers.nexus-android"];
        Assert.Equal(["args", "command", "startup_timeout_sec", "tool_timeout_sec"], server.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(executable, server["command"]);
        Assert.Equal(new List<string> { "--mcp" }, server["args"]);
        Assert.Equal(60L, server["startup_timeout_sec"]);
        Assert.Equal(900L, server["tool_timeout_sec"]);

        var plugin = At(".gemini", "config", "plugins", "nexus-android");
        Assert.True(File.Exists(Path.Join(plugin, "plugin.json")));
        Assert.True(File.Exists(Path.Join(plugin, "skills", "nexus-android", "SKILL.md")));
        Assert.Equal(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A }, File.ReadAllBytes(Path.Join(plugin, "logo.png"))[..8]);
        var timed = Entry();
        timed["timeoutSeconds"] = 900;
        AssertJson(timed.ToJsonString(), ReadJson(Path.Join(plugin, "mcp_config.json"))["mcpServers"]!["nexus-android"]);
        Assert.True(File.Exists(Path.Join(plugin, "hooks.json")));
        Assert.True(File.Exists(Path.Join(plugin, "scripts", "turn-ended.cmd")));
        Assert.False(File.Exists(At(".gemini", "config", "mcp_config.json")));  // never a global entry
        Assert.True(JsonNode.DeepEquals(Entry(), ReadJson(Path.Join(store, "claude_desktop_config.json"))["mcpServers"]!["nexus-android"]));

        var codexText = ReadText(At(".codex", "config.toml"));
        var again = Register.DeclareAll();
        Assert.Equal("already declared", again["Codex"]);
        Assert.Equal("plugin (already installed)", again["Antigravity"]);
        Assert.Equal("already declared", again["Claude Code"]);
        Assert.Equal("already declared", again["Claude Desktop"]);
        Assert.Equal(codexText, ReadText(At(".codex", "config.toml")));  // idempotent
        Assert.NotEmpty(Directory.EnumerateFiles(At(".nexus", "nexus-android", "backups")));
    }

    [Fact]
    public void ClaudeDesktopStoreDataFolder()
    {
        var left = At("AppData", "Local", "Packages", "AnthropicPBC.Claude_x", "LocalCache", "Roaming", "Claude");
        WriteText(Path.Join(left, ".user-data-left.anthropicpbc.claude_x"), "");
        var data = At("AppData", "Local", "Claude-Data", "anthropicpbc.claude_x");
        WriteText(Path.Join(data, "claude_desktop_config.json"), """{"preferences": {"theme": "dark"}}""");
        AssertResults(Register.DeclareAll(), ("Claude Desktop", "declared"));
        var config = ReadJson(Path.Join(data, "claude_desktop_config.json"));
        AssertJson("""{"theme": "dark"}""", config["preferences"]);
        Assert.True(JsonNode.DeepEquals(Entry(), config["mcpServers"]!["nexus-android"]));
        Assert.False(File.Exists(Path.Join(left, "claude_desktop_config.json")));
    }

    [Fact]
    public void ClaudeDesktopWithTheClaudeCodePluginGetsNoSecondServerAndNoEntryBack()
    {
        // 18/12/2026: the Claude app loaded the plugin and this entry (two servers per session); the entry the user
        // removed came back at the next update.
        WriteText(At(".claude", "settings.json"), """{"enabledPlugins": {"nexus-android@nexus-plugins": true}}""");
        var data = At("AppData", "Local", "Claude-Data", "anthropicpbc.claude_x");
        var former = new JsonObject { ["command"] = At(".nexus", "nexus-android", "releases", "1.0.0", "NexusAndroid.exe"), ["args"] = new JsonArray("--mcp") };
        WriteText(Path.Join(data, "claude_desktop_config.json"), """{"preferences": {"theme": "dark"}, "mcpServers": {"nexus-android": """ + former.ToJsonString() + "}}");
        Assert.Equal(Register.CodePlugin + " (our own entry removed)", Register.DeclareAll()["Claude Desktop"]);
        var config = ReadJson(Path.Join(data, "claude_desktop_config.json"));
        Assert.False(((JsonObject)config["mcpServers"]!).ContainsKey("nexus-android"));
        AssertJson("""{"theme": "dark"}""", config["preferences"]);
        Assert.Equal(Register.CodePlugin, Register.DeclareAll()["Claude Desktop"]);
        Assert.False(((JsonObject)ReadJson(Path.Join(data, "claude_desktop_config.json"))["mcpServers"]!).ContainsKey("nexus-android"));
    }

    public static TheoryData<string> CustomizedDesktopEntries() => new()
    {
        """{"command": "{stable}", "args": ["--mcp"], "env": {"ADB": "x"}}""",
        """{"command": "{stable}", "args": ["--mcp", "--verbose"]}""",
        """{"command": "{stable}", "args": ["--mcp"], "disabled": true}""",
        """{"command": "C:\\Tools\\NexusAndroid.exe", "args": ["--mcp"]}""",
        """{"command": "{state}\\NexusAndroid.exe", "args": []}""",
    };

    [Theory]
    [MemberData(nameof(CustomizedDesktopEntries))]
    public void ClaudeDesktopEntryTheUserCustomizedIsKeptWithThePlugin(string entry)
    {
        // Only the exact entry setup writes is removed when the Claude Code plugin provides the server: one the user
        // changed (env, args, disabled, an exe elsewhere) stays as written.
        WriteText(At(".claude", "settings.json"), """{"enabledPlugins": {"nexus-android@nexus-plugins": true}}""");
        var state = At(".nexus", "nexus-android");
        entry = entry.Replace("{stable}", JsonEncodedText.Encode(Register.StableLauncher).ToString()).Replace("{state}", JsonEncodedText.Encode(state).ToString());
        var data = At("AppData", "Local", "Claude-Data", "anthropicpbc.claude_x");
        var original = """{"mcpServers": {"nexus-android": """ + entry + "}}";
        WriteText(Path.Join(data, "claude_desktop_config.json"), original);
        Assert.Equal(Register.Kept, Register.DeclareAll()["Claude Desktop"]);
        Assert.Equal(original, ReadText(Path.Join(data, "claude_desktop_config.json")));
    }

    [Fact]
    public void ClaudeDesktopStableLauncherEntryRemovedWithThePlugin()
    {
        WriteText(At(".claude", "settings.json"), """{"enabledPlugins": {"nexus-android@nexus-plugins": true}}""");
        var data = At("AppData", "Local", "Claude-Data", "anthropicpbc.claude_x");
        var stable = new JsonObject { ["command"] = Register.StableLauncher, ["args"] = new JsonArray("--mcp") };
        WriteText(Path.Join(data, "claude_desktop_config.json"), """{"mcpServers": {"nexus-android": """ + stable.ToJsonString() + "}}");
        Assert.Equal(Register.CodePlugin + " (our own entry removed)", Register.DeclareAll()["Claude Desktop"]);
        Assert.False(((JsonObject)ReadJson(Path.Join(data, "claude_desktop_config.json"))["mcpServers"]!).ContainsKey("nexus-android"));
    }

    [Fact]
    public void UserEntriesAndPluginsKept()
    {
        WriteText(At(".claude", "settings.json"), """{"enabledPlugins": {"nexus-android@nexus-plugins": true}}""");
        const string toml = "[mcp_servers.nexus-android]\ncommand = \"python\"\nargs = [\"-m\", \"nexus_android\"]\n";
        WriteText(At(".codex", "config.toml"), toml);
        const string daemon = """{"mcpServers": {"nexus-android": {"serverUrl": "http://127.0.0.1:16180/mcp"}}}""";
        var plugin = At(".gemini", "config", "plugins", "nexus-android");
        WriteText(Path.Join(plugin, "mcp_config.json"), daemon);
        var results = Register.DeclareAll();
        Assert.Equal(Register.Plugin, results["Claude Code"]);
        Assert.Equal(Register.Kept, results["Codex"]);
        Assert.StartsWith("plugin", results["Antigravity"]);  // the shared daemon route is kept, the guide refreshed
        Assert.Equal(toml, ReadText(At(".codex", "config.toml")));
        Assert.Equal(Tagged, ReadJson(Path.Join(plugin, "mcp_config.json"))["mcpServers"]!["nexus-android"]!["serverUrl"]!.ToString());
    }

    private const string Tagged = "http://127.0.0.1:16180/mcp?agent=antigravity";

    [Fact]
    public void CodexPluginAndOldEntryReplaced()
    {
        WriteText(At(".codex", "config.toml"), "[plugins.\"nexus-android@personal\"]\nenabled = true\n");
        Assert.Equal(Register.Plugin, Register.Codex());
        const string old = "[mcp_servers.nexus-android]\ncommand = \"uvx\"\nargs = [\"nexus-android\"]\n\n[mcp_servers.nexus-android.env]\nA = \"1\"\n";
        WriteText(At(".codex", "config.toml"), old + "\n[other]\nx = 1\n");
        Assert.Equal("declared", Register.Codex());
        var text = ReadText(At(".codex", "config.toml"));
        var data = Toml.Parse(text);
        Assert.Equal(new Dictionary<string, object> { ["x"] = 1L }, data["other"]);
        Assert.False(data.ContainsKey("mcp_servers.nexus-android.env"));
        Assert.Equal(executable, data["mcp_servers.nexus-android"]["command"]);
        Assert.Equal("already declared", Register.Codex());  // idempotent: nothing rewritten
        Assert.Equal(text, ReadText(At(".codex", "config.toml")));
        Assert.NotEmpty(Directory.EnumerateFiles(At(".nexus", "nexus-android", "backups")));
    }

    [Fact]
    public void CodexPluginTurnedOffIsNotTheServer()
    {
        WriteText(At(".codex", "config.toml"), "[plugins.\"nexus-android@personal\"]\nenabled = false\n");
        Assert.Equal("declared", Register.Codex());
        var data = Toml.Parse(ReadText(At(".codex", "config.toml")));
        Assert.Equal(false, data["plugins.nexus-android@personal"]["enabled"]);
        Assert.Equal(executable, data["mcp_servers.nexus-android"]["command"]);
    }

    /// <summary>[[tables]] and quoted keys holding brackets end the table before them: they were taken for a part of our
    /// entry, and removed with it.</summary>
    [Fact]
    public void CodexSettingsAfterOurOldEntryAreKept()
    {
        const string others = "[[skills.config]]\nname = \"mine\"\nenabled = false\n\n[hooks.state.\"plugin.json#hooks[0]:stop:0:0\"]\ntrusted = true\n";
        WriteText(At(".codex", "config.toml"), "[mcp_servers.nexus-android]\ncommand = \"uvx\"\nargs = [\"nexus-android\"]\n\n" + others);
        Assert.Equal("declared", Register.Codex());
        var text = ReadText(At(".codex", "config.toml"));
        Assert.Contains(others, text);
        Assert.DoesNotContain("uvx", text);
        Assert.Equal("already declared", Register.Codex());
        // The `enabled = false` of the next table is not the plugin's.
        WriteText(At(".codex", "config.toml"), "[plugins.\"nexus-android@personal\"]\nenabled = true\n\n" + others);
        Assert.Equal(Register.Plugin, Register.Codex());
    }

    /// <summary>Claude Desktop entry already present: an old `uvx nexus-android` entry (or ours) is replaced by the
    /// executable entry, a foreign one is kept untouched.</summary>
    [Theory]
    [InlineData("""{"command": "uvx", "args": ["nexus-android"]}""", true)]
    [InlineData("""{"command": "C:\\uv\\uvx.exe", "args": ["nexus-android==0.20.3"]}""", true)]
    [InlineData("""{"command": "D:\\Old\\NexusAndroid.exe", "args": ["--mcp"]}""", true)]
    [InlineData("""{"command": "python", "args": ["-m", "nexus_android"]}""", false)]
    [InlineData("""{"command": "uvx", "args": ["nexus-android-fork"]}""", false)]
    [InlineData("""{"serverUrl": "http://127.0.0.1:16180/mcp"}""", false)]
    public void ExistingEntryReplacedOnlyWhenOurs(string existing, bool ours)
    {
        Assert.Equal(ours, Register.Ours(JsonNode.Parse(existing)));
        var folder = At("AppData", "Roaming", "Claude");
        var original = "{\"mcpServers\": {\"nexus-android\": " + existing + ", \"x\": {\"command\": \"y\"}}}";
        WriteText(Path.Join(folder, "claude_desktop_config.json"), original);
        AssertResults(Register.DeclareAll(new HashSet<string> { "claude-desktop" }), ("Claude Desktop", ours ? "declared" : Register.Kept));
        var config = ReadJson(Path.Join(folder, "claude_desktop_config.json"));
        AssertJson("""{"command": "y"}""", config["mcpServers"]!["x"]);
        if (ours)
            Assert.True(JsonNode.DeepEquals(Entry(), config["mcpServers"]!["nexus-android"]));
        else
            Assert.Equal(original, ReadText(Path.Join(folder, "claude_desktop_config.json")));
    }

    [Fact]
    public void OldGlobalAntigravityEntryRemoved()
    {
        var root = At(".gemini", "config");
        WriteText(Path.Join(root, "mcp_config.json"), """{"mcpServers": {"nexus-android": {"command": "uvx", "args": ["nexus-android"]}, "x": {"command": "y"}}}""");
        WriteText(Path.Join(root, "config.json"), """{"plugins": {"nexus-android": {"enabled": false}}}""");
        Assert.Equal("plugin, turned off in Antigravity's settings", Register.Antigravity());
        AssertJson("""{"x": {"command": "y"}}""", ReadJson(Path.Join(root, "mcp_config.json"))["mcpServers"]);
    }

    /// <summary>The route is kept and the manifest refreshed whatever key holds the address: the local installer and
    /// NexusSystem write `url` (0.23.0 left the 0.22.10 manifest in place when only `serverUrl` was recognized).</summary>
    [Theory]
    [InlineData("url")]
    [InlineData("serverUrl")]
    [InlineData("httpUrl")]
    public void SharedDaemonRouteKeptAndGuideRefreshed(string key)
    {
        var target = At(".gemini", "config", "plugins", "nexus-android");
        var route = "{\"mcpServers\": {\"nexus-android\": {\"" + key + "\": \"http://127.0.0.1:16180/mcp\", \"headers\": {\"Authorization\": \"Bearer x\"}}}}";
        WriteText(Path.Join(target, "mcp_config.json"), route);
        WriteText(Path.Join(target, "plugin.json"), """{"name": "nexus-android", "version": "0.0.1"}""");
        Assert.Equal("plugin", Register.Antigravity());
        var kept = ReadJson(Path.Join(target, "mcp_config.json"))["mcpServers"]!["nexus-android"]!;
        Assert.Equal(Tagged, kept[key]!.ToString());
        Assert.Equal("Bearer x", kept["headers"]!["Authorization"]!.ToString());
        Assert.DoesNotContain("0.0.1", ReadText(Path.Join(target, "plugin.json")));
    }

    /// <summary>A file copy takes up to ten minutes: an app cuts a call before unless told otherwise. A time of the user's is kept.</summary>
    [Theory]
    [InlineData("\"command\": \"C:\\\\old\\\\NexusAndroid.exe\", \"args\": [\"--mcp\"]", "", 900)]
    [InlineData("\"url\": \"http://127.0.0.1:16180/mcp?agent=antigravity\"", "", 900)]
    [InlineData("\"command\": \"C:\\\\old\\\\NexusAndroid.exe\", \"args\": [\"--mcp\"]", "240", 240)]
    [InlineData("\"url\": \"http://127.0.0.1:16180/mcp?agent=antigravity\"", "-1", -1)]
    public void LongCallsAreNotCutShort(string entry, string chosen, int expected)
    {
        var file = At(".gemini", "config", "plugins", "nexus-android", "mcp_config.json");
        WriteText(file, "{\"mcpServers\": {\"nexus-android\": {" + entry + (chosen.Length > 0 ? ", \"timeoutSeconds\": " + chosen : "") + "}}}");
        Assert.Equal("plugin", Register.Antigravity());
        Assert.Equal(expected, ReadJson(file)["mcpServers"]!["nexus-android"]!["timeoutSeconds"]!.GetValue<int>());
        Assert.Equal("plugin (already installed)", Register.Antigravity());

        // Codex, an entry of ours already up to date otherwise.
        var config = At(".codex", "config.toml");
        WriteText(config, $"[mcp_servers.nexus-android]\ncommand = {JsonSerializer.Serialize(Register.Command)}\nargs = [\"--mcp\"]\nstartup_timeout_sec = 60\n" + (chosen.Length > 0 ? "tool_timeout_sec = 240\n" : ""));
        Assert.Equal(chosen.Length > 0 ? "already declared" : "declared", Register.Codex());
        Assert.Equal(chosen.Length > 0 ? 240L : 900L, Toml.Parse(ReadText(config))["mcp_servers.nexus-android"]["tool_timeout_sec"]);
        Assert.Equal("already declared", Register.Codex());
    }

    /// <summary>A route already tagged, or tagged for another agent, is left byte for byte; a route with another query
    /// gets the tag appended.</summary>
    [Theory]
    [InlineData("http://127.0.0.1:16180/mcp?agent=antigravity", "http://127.0.0.1:16180/mcp?agent=antigravity", false)]
    [InlineData("http://127.0.0.1:16180/mcp?agent=claude", "http://127.0.0.1:16180/mcp?agent=claude", false)]
    [InlineData("http://127.0.0.1:16180/mcp", "http://127.0.0.1:16180/mcp?agent=antigravity", true)]
    [InlineData("http://127.0.0.1:16180/mcp?x=1", "http://127.0.0.1:16180/mcp?x=1&agent=antigravity", true)]
    [InlineData("https://example.com/mcp", "https://example.com/mcp", false)]
    public void AntigravityRouteTaggedOnce(string before, string after, bool changed)
    {
        var route = new JsonObject { ["url"] = before };
        Assert.Equal(changed, Register.TagAntigravityRoute(route));
        Assert.Equal(after, route["url"]!.ToString());
    }

    /// <summary>Files an earlier copy left in the plugin (Claude Code's .mcp.json, for example) are removed; the
    /// declaration of the shared daemon stays.</summary>
    [Fact]
    public void FilesNoLongerShippedLeaveThePlugin()
    {
        var target = At(".gemini", "config", "plugins", "nexus-android");
        var route = "{\"mcpServers\": {\"nexus-android\": {\"url\": \"http://127.0.0.1:16180/mcp\"}}}";
        WriteText(Path.Join(target, "mcp_config.json"), route);
        WriteText(Path.Join(target, "stale", "old.mcp.json"), "{}");
        Assert.Equal("plugin", Register.Antigravity());
        Assert.False(Directory.Exists(Path.Join(target, "stale")));
        Assert.Equal(Tagged, ReadJson(Path.Join(target, "mcp_config.json"))["mcpServers"]!["nexus-android"]!["url"]!.ToString());
        Assert.True(File.Exists(Path.Join(target, "skills", "nexus-android", "SKILL.md")));
        Assert.Equal("plugin (already installed)", Register.Antigravity());
    }

    // ------------------------------------------------------------------ stable launcher

    /// <summary>A release installed by get.ps1: releases\&lt;version&gt;\NexusAndroid.exe, here a copy of ping.exe (a
    /// program that runs from any folder), made distinct per version by bytes appended after its image.</summary>
    private string Release(string version, string? running = null)
    {
        var exe = At(".nexus", "nexus-android", "releases", version, "NexusAndroid.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
        var ping = Path.Join(Environment.SystemDirectory, "ping.exe");
        File.WriteAllBytes(exe, [.. File.ReadAllBytes(ping), .. System.Text.Encoding.ASCII.GetBytes(running ?? version)]);
        return exe;
    }

    /// <summary>16/12/2026: Claude Desktop kept an entry naming releases\1.0.7\NexusAndroid.exe after that folder was
    /// removed ("nexus-android could not start"). Every stdio entry now names ~\.nexus\nexus-android\NexusAndroid.exe,
    /// the same path across versions, and an entry of ours naming a version folder is rewritten to it.</summary>
    [Fact]
    public void EntriesNameTheStableLauncherWhichOutlivesTheVersionFolder()
    {
        var stable = At(".nexus", "nexus-android", "NexusAndroid.exe");
        var gone = At(".nexus", "nexus-android", "releases", "1.0.7", "NexusAndroid.exe");
        var data = At("AppData", "Local", "Claude-Data", "anthropicpbc.claude_x");
        WriteText(Path.Join(data, "claude_desktop_config.json"), "{\"mcpServers\": {\"nexus-android\": " + new JsonObject { ["command"] = gone, ["args"] = new JsonArray("--mcp") }.ToJsonString() + "}}");
        WriteText(At(".codex", "config.toml"), "[mcp_servers.nexus-android]\ncommand = " + JsonSerializer.Serialize(gone) + "\nargs = [\"--mcp\"]\n");

        Register.Executable = Release("1.0.9");
        Register.Launcher = Register.InstallLauncher();
        Assert.Equal(stable, Register.Launcher);
        Assert.Equal(File.ReadAllBytes(Register.Executable), File.ReadAllBytes(stable));
        var results = Register.DeclareAll(new HashSet<string> { "claude-desktop", "codex" });
        AssertResults(results, ("Claude Desktop", "declared"), ("Codex", "declared"));
        Assert.Equal(stable, ReadJson(Path.Join(data, "claude_desktop_config.json"))["mcpServers"]!["nexus-android"]!["command"]!.ToString());
        Assert.Equal(stable, Toml.Parse(ReadText(At(".codex", "config.toml")))["mcp_servers.nexus-android"]["command"]);

        // The next version, while an AI session runs the launcher: the running copy is set aside, never overwritten.
        using var session = Process.Start(new ProcessStartInfo(stable, "-n 60 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
        try
        {
            Thread.Sleep(300);
            Assert.False(session.HasExited);
            var previous = Register.Executable;
            Register.Executable = Release("1.0.10");
            Assert.Equal(stable, Register.InstallLauncher());
            Assert.Equal(File.ReadAllBytes(Register.Executable), File.ReadAllBytes(stable));
            Assert.Single(Directory.GetFiles(At(".nexus", "nexus-android"), "NexusAndroid.exe.old-*"));
            Assert.False(session.HasExited);
            // The older version folder goes (get.ps1, OldVersions): the declarations still name a file that exists.
            Directory.Delete(Path.GetDirectoryName(previous)!, true);
            Assert.Equal("already declared", Register.DeclareAll(new HashSet<string> { "claude-desktop" })["Claude Desktop"]);
            Assert.True(File.Exists(ReadJson(Path.Join(data, "claude_desktop_config.json"))["mcpServers"]!["nexus-android"]!["command"]!.ToString()));
        }
        finally
        {
            session.Kill();
            session.WaitForExit();
        }
        Register.InstallLauncher();  // same content: nothing copied, the launcher its session left is removed
        Assert.Empty(Directory.GetFiles(At(".nexus", "nexus-android"), "NexusAndroid.exe.old-*"));
        Assert.Empty(Directory.GetFiles(At(".nexus", "nexus-android"), "*.new"));
    }

    /// <summary>An executable outside the version folders (a portable copy, a development build) keeps its own path.</summary>
    [Fact]
    public void ExecutableOutsideTheVersionFoldersIsDeclaredAsIs()
    {
        Assert.Equal(executable, Register.InstallLauncher());
        Assert.False(File.Exists(At(".nexus", "nexus-android", "NexusAndroid.exe")));
    }

    /// <summary>setup puts the launcher in place before anything else can stop it (adb missing here), so a later
    /// declaration never names the version folder.</summary>
    [Fact]
    public void SetupPutsTheLauncherInPlaceFirst()
    {
        Register.Executable = Release("2.0.0");
        Setup.FindAdb = _ => throw new IOException("adb not found (test)");
        Assert.Equal(Setup.PhoneFailed, Setup.Run(["setup", "--no-wait", "--no-register"]));
        Assert.Equal(At(".nexus", "nexus-android", "NexusAndroid.exe"), Register.Launcher);
        Assert.Equal(Register.Launcher, Register.Entry()["command"]!.ToString());
    }

    private sealed class Download(Func<string, HttpContent?> file) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(file(request.RequestUri!.AbsolutePath) is { } content ? new HttpResponseMessage { Content = content } : new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
    }

    /// <summary>A body that starts, then brings nothing more.</summary>
    private sealed class Stalled : MemoryStream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }
    }

    /// <summary>setup expects an IOException: any other failure of the archive ended it on an unhandled error.</summary>
    [Theory]
    [InlineData("missing", "404")]
    [InlineData("stalled", "no data for")]
    [InlineData("not a zip", "winget install Google.PlatformTools")]
    [InlineData("other file", "does not match")]
    public void AFailedAdbDownloadSaysWhatToDo(string archive, string expected)
    {
        Set("USERPROFILE", home);
        var data = "not a zip"u8.ToArray();
#pragma warning disable CA5350 // the checksum Google publishes
        var sha1 = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(data));
#pragma warning restore CA5350
        var manifest = $"<r><remotePackage path=\"platform-tools\"><revision><major>1</major></revision><archives><archive><host-os>windows</host-os><complete><size>{data.Length}</size><checksum>{sha1}</checksum><url>tools.zip</url></complete></archive></archives></remotePackage></r>";
        var stall = Tools.Stall;
        try
        {
            Tools.Stall = TimeSpan.FromMilliseconds(200);
            using var http = new HttpClient(new Download(path => !path.EndsWith("tools.zip", StringComparison.Ordinal) ? new StringContent(manifest) : archive switch
            {
                "missing" => null,
                "stalled" => new StreamContent(new Stalled()),
                "not a zip" => new ByteArrayContent(data),
                _ => new StringContent("something else"),
            }));
            var error = Assert.Throws<IOException>(() => Tools.FetchAdb(http, _ => { }));
            Assert.Contains(expected, error.Message);
            Assert.Contains("winget install Google.PlatformTools", error.Message);
        }
        finally
        {
            Tools.Stall = stall;
        }
    }

    private sealed class SlowAdb(params Exception[] failures) : AdbClient("fixture-adb.exe", Engine.ConnectionFixtureState.New())
    {
        private readonly Queue<Exception> left = new(failures);
        protected override string? ForcedDeviceSerial => "PHONE-A";
        public override List<DeviceInfo> GetDevices() => left.TryDequeue(out var failure) ? throw failure : [new("PHONE-A", "device", "Fixture", true)];
    }

    /// <summary>The first `adb devices` starts adb's server: slow or refused, setup says so and asks again.</summary>
    [Fact]
    public void SetupWaitsForAnAdbThatFailsToAnswer()
    {
        var said = new List<string>();
        var adb = new SlowAdb(new TimeoutException("adb devices took too long"), new AdbFailure(1, "cannot connect to daemon"));
        var phone = Setup.WaitForPhone(adb, DateTime.UtcNow.AddMinutes(1), said.Add, TestContext.Current.CancellationToken);
        Assert.Equal("PHONE-A", phone?.Serial);
        Assert.Contains("cannot connect to daemon", Assert.Single(said));
    }

    [Fact]
    public void UnreadableFileReportedNotTouched()
    {
        WriteText(At(".codex", "config.toml"), "[broken");
        Assert.StartsWith("failed", Register.DeclareAll()["Codex"]);
        Assert.Equal("[broken", ReadText(At(".codex", "config.toml")));
    }

    [Fact]
    public void ScopeLeavesOtherAppsAlone()
    {
        Directory.CreateDirectory(At(".codex"));
        Directory.CreateDirectory(At(".gemini", "antigravity"));
        Directory.CreateDirectory(At("AppData", "Roaming", "Claude"));
        AssertResults(Register.DeclareAll(new HashSet<string> { "codex" }), ("Codex", "declared"));
        Assert.False(Directory.Exists(At(".gemini", "config", "plugins")));
        Assert.False(File.Exists(At("AppData", "Roaming", "Claude", "claude_desktop_config.json")));
        var error = Assert.Throws<ArgumentException>(() => Register.ParseApps("codex,chatgpt"));
        Assert.Contains("unknown AI app", error.Message);
    }

    /// <summary>Scope of `setup` from the Nexus pack: NEXUS_PACK_APPS, `--apps`, and NEXUS_PACK_TARGETS (pack 1.6.7
    /// name) first. The "defined but empty" NEXUS_PACK_TARGETS case is not portable in process: on Windows, setting a
    /// variable to "" removes it.</summary>
    [Fact]
    public void SetupScopeFromThePack()
    {
        Set("NEXUS_PACK", "1");
        Set("NEXUS_PACK_APPS", "claude-desktop, antigravity");
        Assert.Equal(new HashSet<string> { "claude-desktop", "antigravity" }, Setup.AppsScope([]));
        Assert.Equal(new HashSet<string> { "codex" }, Setup.AppsScope(["--apps", "codex"]));
        Assert.Throws<ArgumentException>(() => Setup.AppsScope(["--apps", "nope"]));
        Set("NEXUS_PACK_TARGETS", "codex,claude-code");
        Assert.Equal(new HashSet<string> { "codex", "claude-code" }, Setup.AppsScope([]));
        Set("NEXUS_PACK_TARGETS", null);
        Set("NEXUS_PACK_APPS", null);
        Assert.Null(Setup.AppsScope([]));  // no scope: every AI app
    }
}

/// <summary>Reader for the TOML subset of the Codex config in these tests: [table] headers (dotted, quoted keys), and
/// key = "basic" | 'literal' | integer | boolean | one-line array of strings. Table names are rejoined with '.'
/// (quotes removed); the root table is "". Anything else throws, so a malformed file written by Register fails.</summary>
internal static class Toml
{
    public static Dictionary<string, Dictionary<string, object>> Parse(string text)
    {
        var tables = new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal) { [""] = new(StringComparer.Ordinal) };
        var current = tables[""];
        foreach (var line in text.ReplaceLineEndings("\n").Split('\n').Select(raw => raw.Trim()).Where(line => line.Length > 0 && !line.StartsWith('#')))
        {
            var header = Regex.Match(line, @"^\[(?<name>[^\[\]]+)\]$");
            if (header.Success)
            {
                var name = string.Join(".", Regex.Matches(header.Groups["name"].Value, @"\s*(""[^""]*""|'[^']*'|[A-Za-z0-9_-]+)\s*(\.|$)").Select(m => m.Groups[1].Value.Trim('"', '\'')));
                if (!tables.TryAdd(name, current = new(StringComparer.Ordinal)))
                    throw new FormatException("duplicate table " + name);
                continue;
            }
            var pair = Regex.Match(line, @"^(?<key>[A-Za-z0-9_-]+)\s*=\s*(?<value>.+)$");
            if (!pair.Success)
                throw new FormatException("not TOML: " + line);
            current.Add(pair.Groups["key"].Value, Value(pair.Groups["value"].Value.Trim()));
        }
        return tables;
    }

    private static object Value(string value)
    {
        if (value.StartsWith('"'))
            return JsonSerializer.Deserialize<string>(value) ?? throw new FormatException(value);
        if (value.StartsWith('\'') && value.EndsWith('\'') && value.Length >= 2)
            return value[1..^1];
        if (value is "true" or "false")
            return value == "true";
        if (long.TryParse(value, out var integer))
            return integer;
        if (value.StartsWith('[') && value.EndsWith(']'))
        {
            var items = Regex.Matches(value[1..^1], @"\s*(""(?:[^""\\]|\\.)*""|'[^']*')\s*(,|$)");
            if (string.Concat(items.Select(m => m.Value)).Trim() != value[1..^1].Trim())
                throw new FormatException("array: " + value);
            return items.Select(m => (string)Value(m.Groups[1].Value)).ToList();
        }
        throw new FormatException("value: " + value);
    }
}
