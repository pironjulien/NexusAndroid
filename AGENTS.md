# Development instructions

## Pitfalls

- Tests never reach a phone or the network: they drive the real engine and MCP server against the fixture phones, adb
  transports and DevTools pages of `tests/`. Build output and test data go to `~\.nexus\build\nexus-android`, never
  into the clone. A real phone is only for the bench (`benchmarks/`), whose raw results stay local.
- Outward gestures (send, call, pay, publish, transfer) stay behind `confirm=true` plus a single-use accord bound to
  the exact action, re-read and compared right before each ADB injection; codes stay masked in reads, OCR and
  screenshots. Any change to gestures, targets or masking keeps these checks and comes with a test that fails without
  it.
- `native/NexusAndroid.csproj` sets the version; the release workflow refuses and names any file that does not follow
  (list in `CONTRIBUTING.md`).
- AI apps keep the engine running for hours while updates land: an install goes to a new
  `~\.nexus\nexus-android\native\<fingerprint>` folder, never over a running one, and older versions are removed only
  once `engine.txt` names the new install and no AI app runs them. Releases ship the Native AOT engine, so renaming a
  running exe aside is safe (`UpdateWhileRunningTests`); keep it AOT-clean (zero AOT analyzer warnings,
  source-generated JSON).
- A gesture on the home screen depends on the maker: the Pixel launcher shrinks its page, One UI moves the neighbour aside.
  Before a release, such a change is tried on both: the emulator, and a Samsung with its owner's agreement, the home screen put
  back as it was (1.5.1 worked on the emulator only).
- Every build, tests included, compiles the phone helper (`phone/*.java`) with `phone/build.ps1` (JDK 17+). A
  JDK update moves `JAVA_HOME` while running apps keep the old value: the script ignores a `JAVA_HOME` without
  `javac.exe`.
- `Microsoft.DotNet.ILCompiler` and `Microsoft.NET.ILLink.Tasks` follow the runtime of the SDK pinned by
  `global.json`: they move together and never to a new major alone (Dependabot ignores their majors).
- The Claude Code hooks (HTTP, `/hook` of the service) are written in `plugin/.claude-plugin/plugin.json`, never in `plugin/hooks/hooks.json`: Codex
  reads that file when its own manifest names no hooks. A hook never waits for the engine's lock, and a lost one leaves the 30 s and 20 minutes of the phone.
  It may come in the middle of a gesture: what waits on the screen (`unsent`, `asked`) is judged when another asks for it, never by the hook.
- Whose call it is, and when its turn ends (`native/HiddenTurns.cs`), seen on Claude Code 2.1.358 and in the source of Codex 0.180.0:
  - Claude Code: `_meta["claudecode/toolUseId"]` is the `tool_use_id` its PreToolUse hook has just posted (undocumented key; without it, no
    owner and no refusal). Only `Stop` has `background_tasks`; `Interrupt` and `StopFailure` never do, and `SubagentStop` still lists itself.
  - Codex: `_meta.threadId` and `sessionId`. The desktop app speaks MCP 2026-07-28 without a session, its command line with one: try both. Its
    `mcp_tool` hooks call `turn_ended`, whose answer must be an empty text; an interruption gives it 3 s, and `SessionEnd` takes none.
  - Antigravity: `_meta["antigravity.google/root_conversation_id"]`, one session for all its conversations. Its hook is a command, started in the
    folder of the plugin: keep that line as it is (`plugin/antigravity/hooks.json`), a change sends the plugin back to review in the Marketplace.
    The plugin and the engine are updated apart: the script answers `{}` itself, whatever the engine prints.
- Android allows one accessibility automation client at a time: an empty UI tree on a real phone can mean another
  tool (mobile-mcp, Appium, uiautomator2...) holds it, not an engine bug.
- Background screen (`phone/HiddenScreen.java`, `native/HiddenScreens.cs`), learnt on a Fold, Android 17:
  - Samsung puts it in the display group of the phone whatever its flags: asleep, `InputDispatcher` drops touches there
    ("Display not interactive") while keys and accessibility actions pass. Hence the two ways of each gesture.
  - For the same reason it goes off with the phone's own screen, minutes after the phone fell asleep (`mWakefulness=Dozing` lasts while
    the clock shows, and longer): the apps stop, `mCurrentFocus=null`. `requestDisplayPower` turns it on alone, before each request. A trial
    right after the phone falls asleep proves nothing: wait for `dumpsys display` to say `state OFF`.
  - Turned on that way it stays under a black veil (`ColorFade_dN` in `dumpsys SurfaceFlinger`): the tree is read, every frame is black. Its
    picture is asked of `IWindowManager.captureDisplay`, which draws the windows without it. Check the image too, not only the list.
  - `dumpsys window displays` lists it before display 0: anything that reads the user's focus keeps the section of
    display 0 only, or the app of the agent passes for the user's.
  - Released with its apps still there, Android keeps an empty shell of the display until the phone restarts: tasks first,
    the display once they are gone.
  - A page read while it slides in stays at those places in the accessibility cache: cleared before each read.
  - A session whose background screen has gone gets an error at each call, never the user's screen instead.
