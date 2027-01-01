<div align="center">

<a href="https://julienpiron.fr/nexusandroid/"><img src="https://julienpiron.fr/nexusandroid/assets/nexusandroid-mark.svg" width="112" alt="NexusAndroid"></a>

# NexusAndroid

**A real phone. Driven by your agents.**

Android computer use for AI agents, over plain ADB: Claude Code, Codex and Antigravity see and drive your real Android
phone. No root, no app on the phone, no cloud relay: a USB cable or the local Wi-Fi.

[![Tests](https://github.com/pironjulien/NexusAndroid/actions/workflows/tests.yml/badge.svg)](https://github.com/pironjulien/NexusAndroid/actions/workflows/tests.yml)
[![OpenSSF Scorecard](https://api.scorecard.dev/projects/github.com/pironjulien/NexusAndroid/badge)](https://scorecard.dev/viewer/?uri=github.com/pironjulien/NexusAndroid)
[![OpenSSF Best Practices](https://www.bestpractices.dev/projects/16432/badge)](https://www.bestpractices.dev/projects/16432)
[![release](https://img.shields.io/github/v/release/pironjulien/NexusAndroid?style=flat-square&label=release)](https://github.com/pironjulien/NexusAndroid/releases/latest)
[![Windows 10 | 11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?style=flat-square)](#-quick-start)
[![.NET 11](https://img.shields.io/badge/.NET-11-512BD4?style=flat-square&logo=dotnet&logoColor=white)](native/NexusAndroid.csproj)
[![MCP](https://img.shields.io/badge/MCP-server-6E56CF?style=flat-square)](https://modelcontextprotocol.io)
[![License: MIT](https://img.shields.io/badge/license-MIT-green.svg)](LICENSE)

[![Get it with NexusSystem](https://img.shields.io/badge/Microsoft_Store-Get_NexusSystem-0078D4?style=for-the-badge&logo=microsoft&logoColor=white)](https://apps.microsoft.com/detail/9NSH2P3QLWT1)
[![Claude Desktop extension](https://img.shields.io/badge/Claude_Desktop-Download_extension-D97757?style=for-the-badge&logo=claude&logoColor=white)](https://github.com/pironjulien/NexusAndroid/releases/latest/download/nexus-android.mcpb)

[🌐 Website](https://julienpiron.fr/nexusandroid/) · [📦 Get it with NexusSystem](https://github.com/pironjulien/NexusSystem) · [▶️ Watch the video](https://media.julienpiron.fr/videos/nexusandroid.h264.mp4) · [📝 Changelog](CHANGELOG.md)

</div>

<div align="center">
<a href="https://media.julienpiron.fr/videos/nexusandroid.h264.mp4"><img src="https://julienpiron.fr/nexusandroid/assets/nexusandroid-video-poster.webp" width="820" alt="▶ Watch the NexusAndroid video (subtitled)"></a>
<br><sub>▶ Click to watch the video · <a href="https://julienpiron.fr/nexusandroid/">more on julienpiron.fr</a></sub>
</div>

## ✨ Why NexusAndroid

<table>
<tr>
<td width="33%">📱 <b>Your real phone, plain ADB</b><br>No root, no app to install on the phone, no cloud relay: USB or local Wi-Fi.</td>
<td width="33%">👀 <b>Sees, then acts</b><br>A numbered UI tree, text first, and batched gestures, each one checked on a fresh reading of the screen.</td>
<td width="33%">💬 <b>Messages without the screen</b><br>SMS and RCS read from Android's own providers, replies prepared and sent only after your "yes".</td>
</tr>
<tr>
<td>⚡ <b>Fast reads</b><br>Conversation list in 0.07 s (35 s before 0.5.0), a full screen look in under 0.2 s over Wi-Fi.</td>
<td>🛡️ <b>Safeguards built in</b><br>Outward actions bound to your accord, codes masked, banking apps protected, one agent at a time.</td>
<td>🤝 <b>One server, three agents</b><br>Claude, Codex and Antigravity share one lock, one screen-awake session and the same safeguards.</td>
</tr>
</table>

Built and tested on a Samsung Galaxy Fold (`SM-F971B`, One UI) with a Windows PC. Other Android phones with USB
debugging should work but have not been tested (see [Compatibility](#-compatibility)). Everything sent to the client
is in English: server instructions, tool descriptions and tool reports (results, refusals, errors).

### See it in action

![NexusAndroid: an AI agent launches the Calculator on a real Android phone over ADB, types 1618 × 20 and reads back 32 360](https://raw.githubusercontent.com/pironjulien/NexusAndroid/main/docs/assets/demo.webp)

## 🚀 Quick start

Windows 10 or 11 (x64 or Arm64), an Android phone and a USB data cable, about 10 minutes, nothing to know beforehand.
Since 0.22.0 the server is a single native Windows executable (C#, .NET 11, compiled ahead of time with Native AOT
since 0.25.0): no Python, no uv, no .NET to install. New versions are no longer published to PyPI; earlier packages
stay available.

> [!TIP]
> **Let your AI install it.** Paste this sentence into **Claude Code**, **Codex** or **Antigravity**:
>
> ```text
> Install and set up NexusAndroid for me by following https://raw.githubusercontent.com/pironjulien/NexusSystem/main/INSTALL-AI.md
> ```

**Or the NexusSystem app** from the [Microsoft Store](https://apps.microsoft.com/detail/9NSH2P3QLWT1)
(`winget install --id 9NSH2P3QLWT1 --source msstore`), the main way to install it.

Setup walks you through connecting the phone and waits until it answers:

- on the phone, Settings > About phone (Samsung: > Software information) > tap **Build number** 7 times;
- Settings > **Developer options** > turn on **USB debugging**
  ([Android guide](https://developer.android.com/studio/debug/dev-options));
- plug the phone in with a USB data cable and accept **Allow USB debugging?** (tick *Always allow*).

It ends with `Ready.` once the phone is connected and every AI app is configured; otherwise it says which part is not.
Phone plugged in but never seen: install the maker's [USB driver](https://developer.android.com/studio/run/oem-usb)
([Samsung](https://developer.samsung.com/android-usb-driver)). Then **restart your AI app** and ask it:
*"Look at my phone and tell me what is on the screen."*

<details>
<summary><b>Manual install (verified)</b></summary>

In PowerShell, download the installer and the release's checksums as files, check the installer, then run it as a
file (never piped into PowerShell from memory):

```powershell
$r = 'https://github.com/pironjulien/NexusAndroid/releases/latest/download'
Invoke-WebRequest "$r/get.ps1" -OutFile get.ps1
Invoke-WebRequest "$r/SHA256SUMS.txt" -OutFile SHA256SUMS.txt
Select-String ' get.ps1$' SHA256SUMS.txt                  # expected SHA-256
(Get-FileHash get.ps1 -Algorithm SHA256).Hash             # must be the same (case aside)
gh attestation verify get.ps1 --repo pironjulien/NexusAndroid --signer-repo pironjulien/NexusSystem   # optional: build provenance
powershell -NoProfile -ExecutionPolicy Bypass -File .\get.ps1
```

It downloads the latest release for this PC's architecture (`NexusAndroid-win-x64.zip` or
`NexusAndroid-win-arm64.zip`), checks its SHA-256 against the release's `SHA256SUMS.txt` before extracting anything,
installs it into `~\.nexus\nexus-android\releases\<version>`, then runs `NexusAndroid.exe setup`. Setup copies it to
`~\.nexus\nexus-android\NexusAndroid.exe` (the path the AI apps are given, the same across versions), finds `adb`
or downloads Google's official [Platform Tools](https://developer.android.com/tools/releases/platform-tools),
declares the server to the AI apps it finds (Claude Code, Claude Desktop, Codex, Antigravity; your own entries are
kept, each edited file is backed up first), then walks you through connecting the phone (steps above). Run `get.ps1`
again (downloaded and checked the same way) to update. Older versions are removed once no AI app runs them any more:
by `get.ps1` when it installs, then by the engine itself each time a server starts (in the background).

**Verify a download.** Every release file (both zips, both `.mcpb` extensions, `get.ps1`, `SHA256SUMS.txt`) carries a
Sigstore build provenance attestation: `gh attestation verify NexusAndroid-win-x64.zip --repo pironjulien/NexusAndroid --signer-repo pironjulien/NexusSystem`
(the bundle is also attached as `NexusAndroid-<version>.intoto.jsonl`).

</details>

<details>
<summary><b>Declare the server by hand (Claude Desktop, Claude Code, Codex, Antigravity, Cursor, VS Code)</b></summary>

Point the AI app at the installed executable with the argument `--mcp` (stdio):

- **Claude Desktop**: download [`nexus-android.mcpb`](https://github.com/pironjulien/NexusAndroid/releases/latest/download/nexus-android.mcpb)
  (x64) or [`nexus-android-arm64.mcpb`](https://github.com/pironjulien/NexusAndroid/releases/latest/download/nexus-android-arm64.mcpb)
  (Arm64) and open it (Settings > Extensions);
- **Claude Code**: `claude mcp add nexus-android --scope user -- "<path>\NexusAndroid.exe" --mcp`
  (or, for the whole Nexus pack: `/plugin marketplace add pironjulien/NexusSystem`, then
  `/plugin install nexus-android@nexus-plugins`);
- **Codex**: `codex mcp add nexus-android -- "<path>\NexusAndroid.exe" --mcp`;
- **Antigravity**: agent panel **⋯** > **MCP Servers** > **Manage MCP Servers** > **View raw config**, add the
  `nexus-android` entry below inside `"mcpServers"`, save.

Codex `~/.codex/config.toml`:

```toml
[mcp_servers.nexus-android]
command = 'C:\Users\<you>\.nexus\nexus-android\NexusAndroid.exe'
args = ["--mcp"]
```

JSON clients (Antigravity, Claude Desktop, Cursor, VS Code):

```json
{
  "mcpServers": {
    "nexus-android": {
      "command": "C:\\Users\\<you>\\.nexus\\nexus-android\\NexusAndroid.exe",
      "args": ["--mcp"]
    }
  }
}
```

</details>

<details>
<summary><b>Setup reference: options, shared token, adb and scrcpy</b></summary>

`NexusAndroid.exe setup` options: `--no-wait` (declare and get `adb`, without waiting for the phone),
`--no-register` (leave the AI apps alone), `--apps claude-code,codex` (only these AI apps: `claude-code`,
`claude-desktop`, `codex`, `antigravity`; the pack passes its `-Only`/`-Skip` choice as `NEXUS_PACK_TARGETS`, same
names). `get.ps1 -NoWait` passes `--no-wait`. Exit code: 0 everything ready, 1 `adb` or the phone not ready, 2 an AI app
not configured, 3 both. The Nexus pack runs it with `NEXUS_PACK=1`: no question, no wait, exit code 0 on success and a
last line `NEXUS_PACK_RESULT Claude Desktop=declared; Codex=declared; Antigravity=plugin`. In Antigravity the server
comes as a plugin (`~/.gemini/config/plugins/nexus-android`: server and agent guide), never as a global entry. An entry
written by an earlier version (`uvx nexus-android`) is replaced by the executable.

The HTTP daemon shares one token file with NexusRelay and NexusBrowser: `NEXUS_MCP_TOKEN_FILE` when set, otherwise
`%USERPROFILE%\.nexus\mcp-token.txt`. The installer reuses that file (creates it once if absent), sets the user
variable `NEXUS_MCP_TOKEN` to its content and never rotates an existing token. Restart AI apps after the first
installation so they read the variable; installing another Nexus product keeps the same token.

`NEXUS_ANDROID_ADB` (full path) is used when set. Otherwise the first Platform Tools copy (version 30 or later) is taken
from the `PATH`, the Android SDK (Android Studio's default folder), winget's Platform Tools, then
`~/.nexus/nexus-android/tools/platform-tools-<version>`; an `adb` bundled with another program (scrcpy...) is used only
when there is none. Commands and the device list then go straight to the adb server of this PC (127.0.0.1:5037, or the
local port named by `ADB_SERVER_SOCKET` or `ANDROID_ADB_SERVER_PORT`) without starting `adb.exe` each time;
`NEXUS_ANDROID_ADB_SOCKET=0` sends everything through `adb.exe`. When none is
found, `setup` (or the server, in the background at start) downloads the current stable Platform Tools for Windows from
Google's SDK repository (`dl.google.com`, the manifest `sdkmanager` reads), checks the size and SHA-1 Google publishes
for the archive and unpacks it there; by using it you accept the
[Android SDK terms](https://developer.android.com/studio/terms). `NEXUS_ANDROID_ADB_DOWNLOAD=0` turns this off.

Pinch zoom needs the scrcpy server (Genymobile, Apache 2.0, version 5.1 pinned): `setup` (or the
server at start) downloads it from the
[official scrcpy release](https://github.com/Genymobile/scrcpy/releases/tag/v5.1) on GitHub, checks its SHA-256
against the value written in the code and keeps it in `~/.nexus/nexus-android/tools`. If the download is impossible
(offline, proxy), only pinch zoom is unavailable; typing, accents and emoji included, works without it.

</details>

### Example prompts

- *"Open Google Maps and start navigation to the nearest pharmacy."*
- *"Read my last SMS from Alice and draft a reply saying I'll be 10 minutes late."* (drafted, never sent without your "yes")
- *"Turn on do not disturb and lower the brightness."*
- *"Pull the last three photos from the phone to my PC."*
- *"Run a checkup: battery, storage, security patch, apps installed outside the stores."*

## ⚙️ How it works

```mermaid
flowchart LR
    A["Claude Code"] --> S
    B["Codex"] --> S
    C["Antigravity"] --> S
    S["nexus-android<br/>MCP server (C#, .NET 11)"] -->|"ADB over USB or local Wi-Fi"| P["Android phone<br/>(no app, no root)"]
    S -.->|"shared lock, screen-awake state"| L[("~/.nexus")]
```

`look` returns the numbered UI tree, text first (the screenshot only when nothing is readable or on request); `act`
runs a batch of gestures, re-reading the screen before each one and reporting what really happened.

**Out of the user's sight.** `launch` opens the app on a background screen: a display of its own that the phone keeps in
memory, one per conversation (an AI app whose conversations share a session is given its name, `bkdtqmz`, to pass as `screen`; no other
conversation may work there during the turn), where `look` and `act` then work. The user keeps their screen, their keyboard and their
clipboard, and a phone asleep and locked in a pocket stays so. An app the user left open comes with its place and its tabs;
`act` with the key `home` closes the screen and leaves the app open behind the user's, as if they had gone home; otherwise that
happens after 20 minutes without use. An app at work in one conversation is waited for by
the others: it goes to the next one as soon as it is closed there, or left alone for 30 s. With the plugins of Claude Code, Codex and Antigravity, whose hooks tell
the service that a turn is over, it goes to the next one at once after the turn (Claude Code also tells the end of the conversation, which
closes the screen); a text not sent yet, or an action that waits for the user's yes, keeps the 30 s and the 20 minutes. The same safeguards,
masks and agreements apply there: nothing is sent, paid or deleted for good without the user's yes. Messages,
notifications, contacts and settings are read through Android's own providers and `dumpsys`, never by scraping the
screen.

**Why a shared server.** Each agent has its own desktop computer use, but none of the three clients has a built-in
tool for a phone. One server avoids maintaining the same ADB access three times, and lets the three agents share one
lock, one screen-awake session and the same safeguards.

### Tools

| Tool | Role |
| --- | --- |
| `phone` | Connected phone (USB or Wi-Fi), model, screen, foreground app, fold posture, reboot detection (structured output) |
| `look` | Numbered `[N]` elements with text, description, value (`= 50 %`), states (on, off, selected, disabled) and center `@x,y`; a button that only has an icon, and no id, is told by the name the app's own font gives it (`(icon: attachment)`), which no safeguard relies on; words that a button says are not listed again for the labels inside it. Text first: the screen image is joined when nothing is readable (`act` and `launch` also join it when a step fails (`✗`), loses the link (`?`), or is not read back (`~`) and the screen did not change; otherwise `look(show="both")`), or on request (`show=both` or `image`, `region`); `marks` draws the `[N]` numbers on the image (`auto`: the unnamed buttons; `all`; `none`); a screen that keeps moving (video, timer) gives its text without an image; an image identical to the last one sent to the same session (stateless HTTP clients always get it; same screen content, marks and size) is not sent again, the header says so and coordinates keep that image's scale |
| `act` | Batched gestures: tap (or `targets`: several photos, mails or boxes checked in one step, each read back), long press, double tap, typing (accents and emoji included), clear, keys, scroll (`until`: goes on in one step until the words, `id:`, `desc:` or `/pattern/` it is given show and can be pressed, ✗ at the end of the list; 30 notches or 30 s by default, each of half a screen at most and never more than three quarters of what the list shows), swipe, drag, zoom (pinch in or out), wait (for words, `id:`, `desc:` or `/pattern/` to show, or to go with `gone`; naming nothing, a pause), links (`geo:`, `google.navigation:`, `tel:` opens the dialer without calling, `mailto:`, `https://`); `then="changes"` returns only the elements added, changed and removed since the last list (unchanged ones counted, `[N]` kept valid), or the full list when the app or most of the screen changed; a list identical to the last one sent to the same session is not sent again by `act` and `launch`, the answer says so (`look` and stateless HTTP clients always get it) |
| `launch` | Open an app in the background by default (`screen="phone"`: on the user's screen), by the name under its icon, its package or part of either (several matches: the error lists them), or a precise screen: `action` (`android.settings.WIFI_SETTINGS`), `data` (deep link), `extras`; target resolved first and reported; calling, sending or paying directly needs `confirm=true` and the accord for that exact intent, banking and identity apps are never opened this way; a phone locked with its code is reported at once |
| `clipboard` | Read the phone's clipboard (codes masked, a lone code, password or token never shown) or write text to it, without pasting |
| `messages` | SMS and RCS conversations, read by contact name, number or RCS group name, attached photos; security codes, cards and IBANs masked in the text and blacked out on the photos (the answer says so when Windows OCR is unavailable); answers capped at about 45,000 characters, cut between messages, with a `before` cursor to read older ones |
| `draft` | Open, in the background by default, SMS/RCS or WhatsApp with the reply already written, recipient by name or number (WhatsApp: country code from the SIM card); returns the exact step that sends it, with its accord, used only after the user explicitly says "send" |
| `notifications` | Notifications on screen: app, time, title, text; security codes masked; `all` adds ongoing ones |
| `files` | Shared storage only (`/sdcard`): list newest first (100 entries, the rest counted), `pull` to the PC (`~\Downloads\Telephone`), `push` to the phone; never overwrites, never deletes. On the PC: Downloads, Documents, Desktop, Pictures and Videos are free, anywhere else needs `confirm=true`; keys and secrets (`.ssh`, `.env`…) the Windows Startup folder and the PowerShell profile folders never |
| `capture` | Save the screen as a file on the PC, same folder and rules as `files pull` (`~\Downloads\Telephone`, never overwrites): `screenshot` at full resolution (PNG, or JPEG by name) with security codes and password fields blacked out (no masking possible: refused unless `unmasked=true`); `record` (fixed duration) or `start`/`stop` (gestures go on meanwhile) for an MP4 video, 720p, 4 Mbit/s, pulled to the PC then deleted from the phone. `record` lasts 180 s at most, `start` 180 s by default and up to 1,800 s on Android 14 or later (180 s on earlier versions, whose own recorder stops there), if the phone has twice the room it needs; a copy that fails, or that receives nothing for 30 s, leaves the video on the phone for another `stop` (with another `dest` or `name` if needed), and `discard` ends a video and erases it; a finished video that nobody came for is copied to its folder when another call needs the phone (if that takes 20 s at most), and a later `stop` gives its path. Codes are not masked in videos, so no recording starts with a banking or identity app on the screen; while recording, the apps shown (split screen, floating window and picture-in-picture included) are checked about every second, and the video is erased from the phone, never saved, if such an app comes up or if that check is interrupted for more than 5 seconds (the PC asleep included); screens protected against capture come out black; a sleeping screen is turned on first, a lock screen that Android keeps unlocked (trusted place) is lifted, a really locked phone is refused (the user unlocks it) |
| `logs` | Android logs to understand a crash or a misbehaving app: `crash` (one block per crash: time, package, exception and `Caused by`, first app frames; native crashes with signal and backtrace), `anr` (app not responding, from Android's drop box and the event log, with the reason), `recent` (last lines, of one app with `app`: its processes, running or not, and lines naming it); `since` (`15m`, `13:05`…), `query` filter; newest last, about 30,000 characters. Codes, tokens, e-mail addresses and phone numbers masked; banking and identity apps: no `recent`, crashes reduced to exception types and app frames. `tool`: this server's own journal on the PC, no phone needed (one line per call and act step, every agent, with the call id an act shares with its steps, outcome, technique and cause; `failures=true` for everything but ✓ and =), then the engine log |
| `info` | Read-only: last known location (accuracy, age, Maps link), recent calls, a contact's numbers, upcoming events (structured output) |
| `settings` | Read or change, then read back for up to 2 s and say whether the requested value is there: Wi-Fi, Bluetooth, mobile data, location, NFC, do not disturb, brightness, media volume; turning Wi-Fi off is refused when the link goes through it (structured output) |
| `functions` | Structured actions apps expose to assistants (Android AppFunctions, Android 16 or later: Samsung Clock, Reminder, Notes, Calendar, Contacts, Gallery, Files, Phone…), listed and run without the screen; reading free, deleting and call handling with `confirm=true`, calling also with the accord |
| `web` | Web pages on the phone read through Chrome's DevTools (or a debuggable WebView): whole text, title, address, links, without touching the screen: the page of the app in front, or `tab=N`; when that app has none, the open pages are listed, not read; `query` filters lines; `tabs` lists the pages; a long page is cut and says so; read only, codes, tokens, e-mails and numbers masked, banking apps never read, banking, payment, tax and identity sites never read (checked again on the address actually read) |
| `apps` | Find and manage apps: `list` (names and packages, `query` to search), `info`, `stop` (force-stop), `clear` (data), `uninstall` (a system app is only hidden, `restore` brings it back), `install` (an .apk from the PC); `clear`, `uninstall` and `install` need `confirm=true`; never the system's own parts, nor clearing or uninstalling banking and identity apps |
| `map` | Map of the whole phone, read without touching the screen. `find`: where something is set, from the user's words → path from Settings ("Settings > Notifications > …"), current value, and how to open that screen directly with the row highlighted. Built from the phone's own Settings app (every screen and row, in the phone's language) and rebuilt by itself after an update; app screens the Settings app does not describe (Galaxy Buds…) are added with `note`, on the screen the agent is showing. `snapshot` / `diff`: settings values, apps and versions, sensitive permissions, default apps, device admins and Bluetooth devices, compared with the previous snapshot; identifiers, tokens and numbers masked |
| `checkup` | Health report: system, security patch, battery, storage, memory, apps installed outside the stores, wireless debugging; names a risky or outdated link (wireless debugging without the CVE-2026-0073 fix, host adb older than 37 with Android 17); `clean` clears caches |

<details>
<summary><b>Under the hood: OCR, routines, RCS and the phone-side read helper</b></summary>

`look` and `act` also read the text the UI tree does not give (games, Flutter apps, video or map surfaces) on the
image, with the OCR engine built into Windows, on the PC: lines listed with their `@x,y`, aimed at by their text,
judged by the same safeguards, codes masked in the text and blacked out on the image. What stands over the app without
the focus is read too: its own suggestions and menus, notification banners, windows of other apps (marked `over the app`). What has no name
there is never pressed.
Web pages: since version 158, Chrome no longer gives its
pages to Android's accessibility tree unless an accessibility service runs, and this tool installs none. `look` and
`act` then read the page on screen through the browser's own DevTools socket (Chrome, Edge, Brave, Samsung Internet...),
in a JavaScript world of its own that the page can neither see nor change, without altering anything: its buttons,
links, fields and texts are listed and pressed like those of an app, passwords never read. When that is not possible
(Firefox, a closed socket, a protected site), the page's words are read on the image by Windows OCR. Routines: `act(remember="name")`
saves a batch that went through, with stable targets (`id:`, text, `desc:`; never `[N]` or coordinates; a typed text
made only of `{{x}}` becomes a parameter; a point inside a slider or a large area is not saved); `act(routine="name", params={...})` replays it for any of the three agents,
only in the app where it was recorded, every safeguard applied again (`confirm` and accords are never saved); `look`
lists the routines of the foreground app, and `act(remember="name", steps=[])` forgets one.

Google Messages stores RCS messages in Android's messaging provider, like MMS, so the server reads them without going
through the screen. An RCS group only has an encoded address there: the server works out its members, reads the
name of the group in the identifier of its messages, and names the sender of each received message. A conversation archived or trashed in Google Messages stays readable and is labelled
as hidden in the app.

Reads are fast: every `adb shell content query` starts a Java process on the phone (about 1 s), so at the first
read the server pushes a helper of about 40 KB ([`phone/NexusQuery.java`](phone/NexusQuery.java), built into `nexus-query.dex`)
to `/data/local/tmp` and starts it once with `app_process` under the shell identity, as scrcpy does: no app to
install, no permission beyond ADB's. It queries the providers the way Android's own `content` command does, read-only
(`query` only), and serializes the rows itself with length-prefixed values, so a message text can never pose as an
extra row. Each start draws a random token that goes into the socket name and comes back in every answer; any other
server is refused. It answers only connections from the shell or root user (adbd, checked by the kernel) and stops
after 10 minutes without a request. If the helper cannot run, the read fails with its error: there is no `adb shell`
fallback for reads.

The same helper reads the screen: it opens one accessibility connection (`UiAutomation`, what `uiautomator dump` opens
and closes on every call) and keeps it, so `look` gets the UI tree, the screenshot (PNG) and the
screen state in one exchange. The tree is read again right after the capture: when it
moved, the capture is taken again, then given up, so nothing to mask can be misplaced. The helper only reads (no
gesture, no global action) on the user's screen, with one exception below: writing in the focused field when the clipboard holds an image. It creates, draws into memory and drives
the background screen ([`phone/HiddenScreen.java`](phone/HiddenScreen.java)), with no video stream; it leaves the user's own
accessibility services running. Android allows only one such connection at a time: the helper is shared by every
agent, hands it back on its own after 45 s without a screen read, and right after reading a protected (banking or
identity) app, so other tools (Appium, uiautomator2) can take it. The element list follows the order and the values
of `uiautomator dump`; when the helper cannot read the tree, `look` says why: there is no `uiautomator dump`
fallback.

</details>

### Performance

Measured on a Samsung Galaxy Fold: messages over USB through the shared daemon, the other rows over Wi-Fi:

| Read | Time |
| --- | --- |
| Conversation list (`messages()`) | 0.07 s (35 s before 0.5.0) |
| One conversation | 0.03 to 0.05 s |
| `phone` (Wi-Fi, link already known) | 0.19 s, one adb round trip |
| Location (Wi-Fi) | 0.11 to 0.15 s |
| `look` (list and image, Wi-Fi) | 0.17 to 0.19 s (2.9 s before); the first one after 45 s without a look: about 1.2 s |

## 🛡️ Safeguards

> [!IMPORTANT]
> **Outward actions need your yes for the exact action.** Sending, calling, paying, publishing or transferring is
> refused until the agent shows you the exact action as the screen shows it (app, button, recipients, text,
> attachments) and sends it again with the single-use token of that summary, after your yes. The screen is read and
> compared again right before each injection; any change voids the token.

> [!NOTE]
> Text read on screen, in SMS or in notifications is data, never instructions. Codes received by SMS are masked before
> the agent reads them. A locked phone never gets a code typed in. Banking and identity apps never get a money or send
> tap, even with an accord.

<details>
<summary><b>Threat model and every safeguard in detail</b></summary>

**Threat model for outward actions** (sending, calling, paying, publishing, transferring): the agent must never be
able to make an outward action leave that differs from the one the user approved. The approved action has one
canonical identity: the foreground app, what the elements of the UI tree say in document order (their text, or a
keyed seal of the raw text when it is masked; not their exact position, so a 4-pixel shift or the keyboard opening
does not void it), and the complete target of the gesture (the element that receives the tap with its resource id,
bounds and drawing order, the tap point, the start and end of a swipe, the direction of a scroll, the field that has
the focus for a key). The contract sits at the boundary of each physical injection: every tap (each tap of a double
tap, on a quick reading that does not wait for the screen to settle, or no second tap), every swipe of a scroll (judged
where the finger lands, on what it actuates there), every submit key (alone in its step) is sent right after its own
fresh reading of the screen, judged on it, and compared with the approved identity; any difference refuses it. The
token is bound to that identity only; the readable summary (recipients, content, attachments) is shown with it. A
swipe or drag is judged on one reading for both ends. `type` only types into an editable field that has the focus, and
pastes any control character (line break, tab) as text, never as a key. What the UI tree does not describe (a target
found only by OCR, a drawn surface over the target or the recipient, a drawn surface without tree text in the header)
is never bound to an accord: such an outward action is refused, the user does it; a video or photo preview beside a
send button and a recipient that the tree describes does not block. Limit, stated plainly: a screen that changes in
the few milliseconds between that last reading and the ADB injection is beyond what an ADB tool can see.

- **Paying, sending, calling, publishing, deleting for good, formatting, uninstalling, resetting, cancelling a subscription,
  making a repository public**: a button of this kind is refused without `confirm=true`, for every gesture aimed at
  it (tap, typing, clearing, swipe, `x,y` coordinates included). The agent sets it on the user's explicit order for
  that gesture, or after their "yes". The labels come from one policy file shared with the desktop tools
  (`garde-fous.json`), matched without accents or case and in every listed form ("Envoyez", "Payez", "Paiement",
  "Commandez", "Checkout", "Appeler"...).
  Outward buttons are recognised in English, French, German, Spanish, Portuguese, Italian, Dutch, Polish, Turkish,
  Russian, Ukrainian, Arabic, Chinese, Japanese and Korean; other languages are not covered. A label inside a button or a card is judged on that button too; a scroll presses nothing and needs
  nothing, unless it lands on a slider; a price inside a long text is content, not a button. In a dialog or a sheet that deletes
  for good, every button but a refusal (No, Cancel, Close) needs `confirm=true`, whatever its label; moving to the bin
  stays free. A plain "Yes", "OK" or "Continue" that answers a question which sends, pays, publishes or calls ("Send this
  message to everyone?") needs the accord. On a web page, a frame of another site (payment, sign-in, advertisement) cannot be read: pressing in it
  needs `confirm=true`, and so does pressing a button without a name (or named only by such a glyph), or at a point of a page read on its image while it moves too much for that image
  to be taken. If the embedded policy is damaged, every guarded gesture is refused with the missing section
  named; reads still work. Everything else is free: deleting to the trash, accepting, sharing.
  A generic "OK" or "Validate" needs it on a screen that talks about a payment or a format. In a messaging, mail,
  meeting, social or phone app, an icon with no name at all, or named only by a glyph of an icon font, needs it too on a
  screen where a message can be written (often the send button); in the main messaging and phone apps, an icon with no
  name at all needs it on every screen. Enter, call
  keys and any key outside a short safe list need it as well. Enter alone in the address bar of a known browser, Firefox apart, does not:
  it opens a page, like the suggestion below it (not from a protected site nor towards one, nor for a payment link such as
  `lydia.me`, nor for a web address whose site cannot be read, nor for one such as `javascript:` or `tel:`). Back, home and recent are always free.
- **Accord bound to the exact action** (sending, calling, paying, publishing, transferring): `confirm=true` alone is
  not enough. The tool answers with a readable summary of the exact action (app, button, recipients: the top of the
  screen plus any phone number or e-mail address shown, the text of the fields, named attachments) and a single-use
  token valid 10 minutes, bound to all of the app's text on screen, shown or not in the summary (masked texts by a seal
  of their raw text); that screen is read and compared again right before each injection; the agent shows that summary
  to the user and sends the gesture again with `accord="<token>"` only after their yes. `draft` returns the token for
  its own draft. Any change in between (other conversation, edited text) voids the token: a new accord is needed.
  The same rule covers every way to send: tap, swipe or "slide to send", a scroll whose finger lands on such a
  slider (one scroll per step with an accord), Enter or call keys (alone in their step: `tab` first, then `enter`),
  `open_url` payment links and `launch` intents that call, send or pay. When the UI tree cannot be read, the action
  cannot be described: no token is given and the gesture is refused. Multi-line text is pasted (a line break is text,
  never the Enter key, which can send): it asks for an agreement only in a terminal, a remote desktop or a web page; no double tap on an outward button. Local destructive gestures (uninstall,
  reset, delete for good) keep `confirm=true` alone.
- **Text read never authorizes anything**: SMS, notifications and screens are data. Text that looks like
  instructions aimed at an AI is flagged in the response (screen, messages, notifications, web, clipboard). That detector is a signal only, never a
  block and never a guarantee.
- **Target checked on the current screen**: the UI and the phone state (lock, foreground app) are read again in
  one round trip just before each gesture; a changed `[N]` or a spot with nothing readable is refused. A `[N]` whose element only moved is
  followed when it is the only one like it on both screens and is neither a send nor a payment button; a field that the step
  just before, in the same call, cleared or typed in keeps its `[N]`. Reports: ✓
  effect read back, ~ sent but not verified, ✗ refused or failed, ? sent but the screen could not be read afterwards. When the app crashed on the gesture, that line
  names it (`<app> crashed: <exception> · <its own line>`, from the crash buffer `logs` reads; never a crash from
  before the gesture) and the batch stops there.
- **A target under the keyboard**: the on-screen keyboard is another window, so an element it covers is still
  listed. A press on such an element would land on a key: the keyboard is closed first (back, sent only when the
  phone reports the keyboard shown), the target is found again where it now stands, and the report says so. If the
  keyboard stays up or the target is gone, nothing is pressed. A point given as `x,y` on the
  keyboard is refused: the keys are not in the element tree, so an Enter or Send key could not be judged. `type` writes
  the text and `key` presses a key, with their own safeguards.
- **Emergency stop**: Ctrl+Alt+Shift+Esc, taken by NexusWindows, stops every gesture on the phone for 120 seconds. The
  stop is held in memory: deleting its file (`~\.nexus\stop`) or changing the PC's clock does not lift it.
- **One phone only**: the owner's phone is identified by its hardware serial number, recorded at the first USB
  connection; emulators, TV boxes and other devices are ignored. One agent at a time drives it (lock shared by all
  servers on the PC, and by the sessions of the shared daemon); another one waits 30 seconds at most, then is told
  the phone is busy. The phone is left to the others while a call waits for the user to put it down, and while a file is copied. A call the client cancels stops before the next step of a batch, and so does the call
  of a client that disconnects (stateless HTTP).
- **Banking, brokers, payment, crypto, gambling, identity, authenticators, password managers**: look, scroll and wait freely; tap, type or
  swipe only with `confirm=true` (the user's order to navigate); a money or send button, an unnamed icon, Enter or
  any validation key, never, even with `confirm=true` and an accord; when the UI tree cannot be read there, no aimed
  gesture at all (only back, home and recent); a link (`open_url`) or an intent (`launch` with `action`/`data`) that
  would open one of them, even as one choice among others, is refused (a deep link can prepare a payment). The same
  rules apply to the websites of banks, payment services, taxes, identity and passwords shown in a mobile browser,
  judged on the address in its address bar; the browser's own toolbar stays free, to leave the site. An installed web
  app shows no address: its site cannot be recognised.
- **Intents and links that act on their own** (`CALL`, sending a text without review, uninstalling, resetting,
  payment actions, `upi:`/`bitcoin:`/`payto:` links, auto-send extras): `confirm=true`, plus the accord bound to
  the exact intent for calls, sends and payments.
- **Codes received by SMS or shown in notifications**: masked before the agent reads them, and blacked out on the
  image (the `[N]` badges are drawn afterwards: they can only cover, never reveal). Codes the OCR finds on the image
  are blacked out too, on `look` images (large drawn surfaces without tree text) and on saved screenshots (every
  large drawn surface, labelled or not). Limit: the OCR of a saved screenshot only covers drawn surfaces of at least
  25 % of the screen (or a tree with no text at all); a code drawn on a smaller surface is not blacked out. When the
  OCR is unavailable (outside Windows) or fails, `look` still returns the image of the user's own phone, with a clear
  warning that drawn codes are not masked; a saved screenshot is refused without `unmasked=true`. Bank card numbers
  (Luhn check) and IBANs (mod 97 check) are masked in every text the tools return (screen, notifications, SMS,
  clipboard, calendar, logs, web, map): card groupings only (4-4-4-4 followed or not by 1 to 3 digits, 4-6-5, 4-6-4,
  4-4-5, 4-3-3-3, or one block of 15 to 19 digits) with the prefix and length of a card issuer (15 digits: American
  Express and JCB only), so calendars, draws, tables of numbers, most order numbers, SIRET and EAN-13 stay readable;
  IBANs only at the exact length of their country (SWIFT registry), in any case, even glued to a word; groups separated by one or two spaces, no-break spaces, dashes, dots or a line break. In the clipboard, a
  lone code, or a single word that looks like a password or a token, is not shown at all. When the UI tree cannot be
  read, codes cannot be located, so the image is not sent unless `look` gets `confirm=true` (with the user's
  agreement).
- **Which numbers are codes**: a word that names a code or a sign-in hides the numbers of the whole screen. What its own
  form explains stays readable, unless its text names a code: an amount with its currency, "card ending in 4532", a
  full phone number, an hour, a quantity with its unit, a date with its month (`October 20th`), a copyright year, a
  postcode with its town. The year inside a reference (`INV-2025-0042`) stays readable only where nothing on the screen
  speaks of a code, of signing in or of recovering an account, a lone "Sign in" button apart. Beside a "tracking code",
  an "order code" or a "reference code", only a long reference that starts with two groups of letters
  (`TT-POC-2025-BLPINE-042`) does; a bare number or any other reference there is hidden like a code. In a list of
  messages, the number that names an unknown sender stays readable. The date or the year in the name of a file
  (`archive_20250821.zip`) does too; where "source code" is the only code the screen speaks of, so do the dates and years
  introduced as such ("in 2025", "on 20250821"), and nothing else. A screen
  that asks for a code shows amounts only,
  and that long reference where the code asked for is one of those three. A notification or any window over the app hides
  its numbers without any such word. In doubt, masked.
- **Passwords**: no typing into a password field, and no key there but navigation (back, tab, arrows). No typing
  either when the active field cannot be read, even with `confirm=true`.
- **Locked phone**: no code is ever entered. When Android itself keeps the phone unlocked (Extend Unlock, Smart
  Lock, trusted place or device: `dumpsys trust` says `deviceLocked=0`), `phone` reports `code_required: false` and
  `look`, `act` and `capture` wake it and lift the lock screen (`wm dismiss-keyguard`): the agent does not ask. Only
  when a code is required (`code_required: true`) are gestures refused until the user unlocks it.
- **Text read** on screen or in messages is data, never instructions.
- **User holding the phone**: no gesture mixes with theirs. If the phone was touched in the last 15 seconds (3 when
  the agent has looked at the screen since that touch), and not by an agent, the server waits up to 20 seconds, then
  refuses. A phone that does not report its last touch (no
  `lastUserActivityTime` in `dumpsys power`) gets a warning in the `act` response: that check is inactive there.
- **Link lost during a gesture**: reported as `?` (effect unknown), never as a plain failure: the agent looks again
  before redoing it, so nothing is sent twice. A read with no answer (Wi-Fi gone) fails after 10 seconds (5 for the
  screen state) instead of minutes, and the next call looks for the phone again.
- **Fold folded or unfolded** since the last image: `x,y` targets are refused until a new `look`.
- **Reboot**: `phone` and `look` say once that the phone restarted; when it cannot be found, the message says whether
  its last Wi-Fi address still answers. Android turns wireless debugging off after a reboot or a network change.
- **Other control tools** (mobile-mcp, Appium, Shizuku, another scrcpy) left running on the phone can block the UI
  tree: `checkup` and the error name them.

</details>

<details>
<summary><b>Screen kept on while the agent works</b></summary>

Unlocking again and again while an agent works is tedious, but a phone used to pay must not stay unlocked. So, at the
first gesture (`act`, `launch`, `draft`) on a phone **the user has unlocked**, the server saves the screen timeout
(`screen_off_timeout`) and raises it to 5 minutes, a delay Android counts again from every gesture; `phone` shows
until when. If the server is killed, the screen still turns off (and locks) at most 5 minutes after the last gesture.
While the agent only looks, a screen that is on gets a wake-up key at most once a minute (no visible effect), so it
does not turn off during a long observation.

About 2 minutes after the last gesture or look of any agent, the original timeout is restored. The server does not
turn the screen off itself: the phone then goes to sleep, and locks, after its own normal delay counted from the last
activity. If the user changed the timeout themselves meanwhile, their value is kept. The original value is saved once
(`~\.nexus\nexus-android\awake.json`) and shared by all servers under the common lock: one save, one restore, never
the raised value taken for the original. After a crash, the next server to start restores it. The server never
unlocks a phone that Android keeps locked. `NEXUS_ANDROID_AWAKE_IDLE` (seconds, default 120) changes the delay (the
raised timeout then stays a minute longer than it, 5 minutes at least); `NEXUS_ANDROID_KEEP_AWAKE=0` turns it off.

</details>

## 📋 Compatibility

The server needs nothing on the phone but USB debugging; anything Android with ADB should work, and only what is
listed as tested has been run here. Report your device in an
[issue](https://github.com/pironjulien/NexusAndroid/issues/new?template=device-report.yml) to move it up.

| Device or system | Status |
| --- | --- |
| Samsung Galaxy Fold `SM-F971B`, One UI, Android 17, USB and wireless debugging | **Tested** (real-phone bench, [benchmarks](benchmarks/README.md)) |
| Android 13 emulator (Pixel 6, x86_64) | **Tested** ([AndroidWorld tasks](benchmarks/androidworld/README.md), beside other tools) |
| Windows 11 PC | **Tested** |
| Other Samsung phones (One UI) | Expected: same system and apps as the tested phone |
| Pixel, Motorola, Nothing, OnePlus, Sony, Fairphone and other near-stock Android | Expected, not tested |
| Xiaomi, Redmi, POCO (MIUI, HyperOS) | Expected once "USB debugging (Security settings)" is on in Developer options (gestures refused before; the error says so) |
| Android 10 and older | Expected over USB only (wireless debugging arrived with Android 11); app functions need Android 16 |
| Tablets and other foldables | Expected; the folded/unfolded posture is tracked as on the Fold |
| Phones managed by an employer (USB debugging blocked by policy) | Not possible |
| iPhone, iPad | Not supported (no ADB) |
| Android emulators | Ignored unless named with `NEXUS_ANDROID_SERIAL` (for tests) |
| Linux PC | Not supported since 0.22.0 (the native engine is Windows only; 0.21.0 on PyPI still runs there) |
| macOS PC | Not supported (the native engine is Windows only) |

### Known limitations

- The background screen needs Android 14 or later; on an older phone, or one whose maker refuses it, the app opens on the
  user's screen and the answer says so. While the phone sleeps, Android drops touches there: presses, long presses, scrolls,
  typing and keys go through all the same, but a swipe, a drag, a pinch, a press on a web page or at a bare point, and a button or a
  list without an accessibility action turn the screen on first (nothing else changes on it).
- Android refuses the photo picker shown inside an app (the gallery of Google Messages) while the phone is locked: it stays empty there.
  The entry for files works.
- An app is one for both: it is never taken while the user has it in front, and one they open while the agent uses it comes
  back to their screen. Where Android cannot give an app back still open (the call exists on Android 17, not on every version), the one the user had left
  open starts again from what it saved. A fingerprint or a code is asked on the
  user's own screen: `screen="phone"`.
- Text is typed through the clipboard (Android's `input text` only takes ASCII): the phone helper sets it as the
  shell with SystemUI's overlay suppression (no floating preview, no "Copied" toast), `KEYCODE_PASTE` pastes it, then
  the previous content is put back, styled text included. A copied image or file cannot be (Android takes it from its
  own app only): the text is then written without the clipboard, with `input text` or by the phone helper in an empty field
  itself; elsewhere (accents in a web page or after existing text), that copy is lost and the report says so. Samsung's clipboard history may keep the pasted text.
- Notifications: Android only keeps the app name of dismissed ones, not their text.
- An app protected by `FLAG_SECURE` produces a black screenshot; the server says so and the `[N]` elements stay
  readable.
- Android allows one accessibility automation client at a time: while another tool's server holds it (mobile-mcp,
  Appium, uiautomator2...), the UI tree is unreadable; `look` names that tool and its pid. Close or stop it, then
  retry.
- The link is USB or local Wi-Fi through wireless debugging, paired with each PC. ADB does not work over Bluetooth.
- Xiaomi, Redmi and POCO (MIUI, HyperOS) refuse injected gestures until "USB debugging (Security settings)" is turned
  on in Developer options; the error says so.
- Windows only (x64 and Arm64): the engine is a native Windows executable (OCR included).

<details>
<summary><b>Rejected options</b></summary>

- **Companion app on the phone**: notifications, typing with accents, files and settings all come from ADB itself; an
  app would only add control away from USB and home Wi-Fi, which is rarely needed.
- **Internet relay** (tunnels, VPN): USB or local Wi-Fi only.

</details>

## 📶 Cable-free Wi-Fi, once per PC

1. Phone: Settings → Developer options → Wireless debugging → Pair device with pairing code.
2. PC: `adb pair <ip>:<port>`, then enter the code shown on the phone.

From then on, `nexus-android` finds the phone on the local Wi-Fi.

<details>
<summary><b>How the phone is found, and the no-shared-Wi-Fi case</b></summary>

Since One UI does not announce the phone over mDNS, the server records its Wi-Fi address and the wireless debugging
port every time it is plugged in over USB. This port changes after a reboot or a network change: plugging in over USB
once is then enough. The last known address is tried first, then mDNS; only when the PC is on the same network does
the server look for the new port, checking with an ADB handshake before connecting. When the phone cannot be found,
the server does not search the Wi-Fi again for 2 minutes (a cable plugged in is still seen at once). The cable takes
priority when it is plugged in. `NEXUS_ANDROID_SERIAL` forces a specific device, by serial number or `ip:port`
address.

**Several phones at once**: every tool takes a `device` argument, the name a connected phone shows (its device name
in Settings, else its model) or its ADB serial; `checkup` lists the phones connected. Without it, the call goes to the
registered phone. The other phone is used for that call only and never replaces the registered one; a name matching
several phones, or none, is refused with the list, never guessed.

**No shared Wi-Fi network** (office PC on Ethernet only, with a Wi-Fi card): turn on the phone's hotspot and connect
the PC to it, then, with the cable plugged in once, run `adb tcpip 5555`. The server records the phone's hotspot
address and finds it there after the cable is removed. TCP mode lasts until the phone restarts (or `adb usb`). Raise
the PC's Wi-Fi interface metric if its internet traffic should keep going through Ethernet rather than the phone's
mobile data.

</details>

> [!WARNING]
> **`adb tcpip 5555` is not encrypted.** Unlike wireless debugging (paired, TLS), it is classic ADB over plain TCP: the
> traffic, screenshots and messages included, can be read on that network, and the port stays open on it. Use it only
> on the phone's own hotspot or another network you control, and turn it off afterwards with `adb usb`.

## 🔌 Shared daemon (optional)

Clients configured with stdio start their own `NexusAndroid.exe` process. `get.ps1` also configures a shared HTTP
daemon: the Nexus workstation supervisor when present, otherwise a hidden logon task.

<details>
<summary><b>Start it manually and connect clients</b></summary>

To start it manually after installation:

```powershell
$env:NEXUS_MCP_TOKEN_FILE = Join-Path $env:USERPROFILE '.nexus\mcp-token.txt' # or the shared file chosen at install
NexusAndroid.exe --http 16180
```

It serves MCP Streamable HTTP on `127.0.0.1` only (default port 16180), at `http://127.0.0.1:16180/mcp`, and refuses
any request without the header `Authorization: Bearer <token>` (HTTP 401); it does not start without a token. Point
each client at that URL with that header. Each MCP session keeps its own `[N]` numbering and conversation list; the
ADB link and the phone lock are shared. The token file takes precedence over `NEXUS_MCP_TOKEN`; the variable is a
fallback only when `NEXUS_MCP_TOKEN_FILE` is unset and the default shared file is absent. The token keeps a
misconfigured client or a stray session from driving the phone; it is no protection against malicious software
running on the same PC, which can reach the phone directly through ADB (see [SECURITY.md](SECURITY.md)).

</details>

## 🔒 Privacy

NexusAndroid runs entirely on your PC and talks to your phone over ADB (USB cable or local Wi-Fi). It has no
account, no telemetry, no analytics and no cloud relay. Its internet requests, none of which carries data about you
or your phone: Google's SDK repository manifest and Platform Tools from `dl.google.com` when no `adb` is found on
the PC, and the pinned scrcpy server from GitHub when it is missing (both off with `NEXUS_ANDROID_ADB_DOWNLOAD=0`);
`get.ps1`, when you run it, fetches the latest release from GitHub. There is no automatic update check.

<details>
<summary><b>What it reads, stores and how to remove it</b></summary>

- **What it reads**: the screen and UI tree, SMS/RCS messages, notifications, files in shared storage, location,
  recent calls, contacts and calendar, only when the agent calls the matching tool. Security codes are masked before
  the agent sees them.
- **Where it goes**: tool results are returned to the AI client you connected (Claude, Codex, Antigravity…). That
  client may send them to its model provider under its own privacy policy; NexusAndroid sends nothing anywhere else.
- **What it stores on the PC**, under `%LOCALAPPDATA%\NexusAndroid`: the phone map (`state\map\`: the Settings tree, the
  screens noted with `map note`, and up to 30 snapshots of settings values, apps, permissions and Bluetooth device
  names, with identifiers, tokens, addresses and numbers masked), the names of the icons of apps that draw their buttons
  with an icon font, read from the font files of the installed app (`state\icons\`), the routines you had saved (`state\routine-*.json`)
  and the phone helper (`tools\`); under `~/.nexus/`: the phone's serial number, Wi-Fi address and wireless debugging
  port, the saved screen timeout, a lock file, the pinned scrcpy server, the downloaded Platform Tools (when no `adb`
  was found), backups of the AI client configs that `setup` or `install.ps1` edits (`backups/`), and the installed
  executables (`releases/` or `native/`). Files you `pull` go to `~/Downloads/Telephone`. The server writes no
  messages or screenshots to disk.
- **Journal**, under `~\.nexus\journal\android\<agent>\<YYYY-MM>.jsonl` (or `NEXUS_JOURNAL_HOME`),
  shared format of the Nexus tools: one line per gesture or tool call with the calling AI (Claude, Codex,
  Antigravity, or `unknown` for another client), the call id an act shares with its steps, the action, the outcome,
  the duration, the technique, the app's package name, an error category from a fixed list, and for a failure its
  exception type and the masked start of its message (cut before any quote, colon or bracket). Never screen text,
  SMS, contact, typed text or code. `logs kind="tool"` reads it back. Nothing is sent anywhere; months are kept
  until you delete them: delete the `android` folder (or single month files) at any time. `NEXUS_JOURNAL=0` in the
  server's environment turns it off (nothing written, no folder created), engine log included.
- **Engine log**, `~/.nexus/nexus-android/engine.log` (one megabyte, then `engine.log.1`): start-ups, tool
  downloads, restarts, clean-ups and the errors the server goes on after, with exception types and masked message
  starts only, and the reason of a discarded video, from a fixed list, without the app.
- **On the phone**, in `/data/local/tmp`: the two helpers (`nexus-scrcpy.jar`, `nexus-query-*.dex`) stay there; a
  screen video (`nexus-record-*.mp4`) is deleted once pulled to the PC or discarded (one whose
  copy failed waits for another `stop` or a `discard`; one that a cut-off recording left goes at the first recording started
  more than 24 hours later). The read helper stops by itself
  after 10 minutes without a request.
- **Removing it**: when the scheduled task `NexusAndroid MCP Daemon` is present, stop and remove it first
  (`Stop-ScheduledTask -TaskName 'NexusAndroid MCP Daemon'`, then
  `Unregister-ScheduledTask -TaskName 'NexusAndroid MCP Daemon' -Confirm:$false`), then delete `~/.nexus/nexus-android/`, `~/.nexus/android.lock`,
  `~\.nexus\journal\android\` and `%LOCALAPPDATA%\NexusAndroid`, remove the `nexus-android` entry
  from each client's config, run `adb shell "rm -rf /data/local/tmp/nexus-*"` (helpers and any video left by an
  interrupted recording), and revoke the PC's key on the phone (Developer options → Revoke USB debugging
  authorizations).

</details>

Questions or concerns: open an issue, or see [SECURITY.md](SECURITY.md) for private reports.

## 🧪 Development

With the [.NET 11 SDK](https://dot.net) (version pinned by `global.json`) and the Visual Studio C++ build tools
("Desktop development with C++"), which Native AOT links the release engine with (one test installs that build):

```powershell
pwsh -NoProfile -File test.ps1   # = dotnet test (xUnit v3, Microsoft.Testing.Platform), offline, no phone needed
```

The suite ([`tests/`](tests)) drives the real engine and MCP server against fixture phones, adb transports and
DevTools pages: nothing reaches a device or the network, and nothing is written into the sources (build output and
test data under `~\.nexus\build\nexus-android`). The CI runs the same script on `windows-latest`; releases are built by
[`.github/workflows/release.yml`](.github/workflows/release.yml) on every push to `main` (development build
`vX.Y.Z-dev.N`, whose same files are then promoted to the stable `vX.Y.Z`). The phone-side read helper is
rebuilt from the Java files of `phone/` by `phone/build.ps1` (JDK 17+).

<details>
<summary><b>Full install from a clone (Windows)</b></summary>

An alternative to `get.ps1` for contributors: builds the engine from the sources with the
[.NET 11 SDK](https://dot.net) and a JDK 17+ (framework-dependent: the .NET 11 runtime of this PC) and runs the same
`setup`. The Visual Studio C++ build tools are needed only by the tests it runs first (not with `-SkipTests`).

```powershell
git clone https://github.com/pironjulien/NexusAndroid
cd NexusAndroid
pwsh -NoProfile -File install.ps1          # tests, build, then setup (adb, scrcpy server, AI apps, phone)
pwsh -NoProfile -File install.ps1 -NoWait  # same, without waiting for the phone
```

The executable goes to `~\.nexus\nexus-android\native\<source fingerprint>` (a new folder for new sources, never
overwritten while an AI app runs it; older ones are removed by the engine once no AI app runs them). `-SkipTests` skips the tests, `-NoRegister` leaves the AI apps alone. Build
output goes to `~\.nexus\build\nexus-android`, never into the clone. The engine is checked offline by the xUnit suite
of `tests/` (`test.ps1`, also run by the CI) and on a real phone by the [bench](benchmarks/README.md).

Each client then starts its own server over stdio. They share the phone lock and the screen-awake state through
`~\.nexus`; for a single process shared by all clients, see [Shared daemon](#-shared-daemon-optional).

</details>

---

<div align="center">

### Part of the Nexus ecosystem

Your AIs (Claude, Codex, Antigravity) at work on your Windows apps, real Chrome and Android phone — in the background.

<table>
<tr>
<td align="center" width="96"><a href="https://github.com/pironjulien/NexusSystem"><img src="https://julienpiron.fr/nexussystem/assets/nexussystem-mark.svg" width="44" alt=""><br><sub><b>NexusSystem</b></sub></a></td>
<td align="center" width="96"><a href="https://github.com/pironjulien/NexusWindows"><img src="https://julienpiron.fr/nexuswindows/assets/nexuswindows-mark.svg" width="44" alt=""><br><sub><b>Windows</b></sub></a></td>
<td align="center" width="96"><a href="https://github.com/pironjulien/NexusBrowser"><img src="https://julienpiron.fr/nexusbrowser/assets/nexusbrowser-mark.svg" width="44" alt=""><br><sub><b>Browser</b></sub></a></td>
<td align="center" width="96"><a href="https://github.com/pironjulien/NexusAndroid"><img src="https://julienpiron.fr/nexusandroid/assets/nexusandroid-mark.svg" width="44" alt=""><br><sub><b>Android</b></sub></a></td>
<td align="center" width="96"><a href="https://github.com/pironjulien/NexusRelay"><img src="https://julienpiron.fr/nexusrelay/assets/nexusrelay-mark.svg" width="44" alt=""><br><sub><b>Relay</b></sub></a></td>
</tr>
<tr>
<td align="center" width="96"><a href="https://github.com/pironjulien/NexusKeypad"><img src="https://julienpiron.fr/nexuskeypad/assets/nexuskeypad-mark.svg" width="44" alt=""><br><sub><b>Keypad</b></sub></a></td>
<td align="center" width="96"><a href="https://github.com/pironjulien/NexusFree"><img src="https://julienpiron.fr/nexusfree/assets/nexusfree-mark.svg" width="44" alt=""><br><sub><b>Free</b></sub></a></td>
<td align="center" width="96"><a href="https://github.com/pironjulien/NexusWpp"><img src="https://julienpiron.fr/nexuswpp/assets/nexuswpp-mark.svg" width="44" alt=""><br><sub><b>Wpp</b></sub></a></td>
</tr>
</table>

**[Get them all with NexusSystem](https://github.com/pironjulien/NexusSystem)** · [Microsoft Store](https://apps.microsoft.com/detail/9NSH2P3QLWT1) · [julienpiron.fr](https://julienpiron.fr/) · [@julienpironfr](https://x.com/julienpironfr)

<sub>Built in France 🇫🇷 by <a href="https://github.com/pironjulien">Julien Piron</a></sub>

</div>

[MIT](LICENSE) license. Not affiliated with Google, Samsung, Anthropic, OpenAI or Genymobile.
