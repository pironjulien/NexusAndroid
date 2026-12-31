# NexusAndroid beside mobile-mcp and mobilerun, on AndroidWorld tasks

19 tasks of [AndroidWorld](https://github.com/google-research/android_world), each with its own setup and its own judge,
which reads the phone's state (files, databases, settings, the call to the SMS app) and never what the tool says. Three
tools play them on the same virtual phone, three rounds each, with the same parameters.

**No model takes part.** The way through each task is written once ([tasks.py](tasks.py)) and played through each tool's own
calls ([tools.py](tools.py)), without mobile-mcp's grouped calls (`mobile_batch_commands`): see
[the limits](#read-these-figures-with-care). What is measured is the tool alone: does the gesture land, does the
tool know it, how long and how many calls it takes. It says nothing about how well a model would find the way with it, and
**it is not an AndroidWorld score**: those are obtained by an agent, on all 116 tasks.

| Tool | Version | How it reads and acts |
| --- | --- | --- |
| NexusAndroid | 1.6.10 | ADB and a helper started from the shell; nothing installed; several gestures per call |
| [mobile-mcp](https://github.com/mobile-next/mobile-mcp) | 1.0.25 | ADB and its device server; list, then gestures, which it can group (`mobile_batch_commands`); played here one per call |
| [mobilerun](https://github.com/droidrun/mobilerun) (formerly DroidRun) | 2.0.0 | its Portal app: an accessibility service and a keyboard; tree, then one gesture per call |

## Results

171 trials on 31 December 2026, all counted ([results.jsonl](results.jsonl)).

| | NexusAndroid | mobile-mcp | mobilerun |
| --- | --- | --- | --- |
| Tasks done, by AndroidWorld's judge | 57 / 57 | 56 / 57 | 55 / 57 |
| Said done, was not | 0 | 0 | 2 |
| Median time of a task | 5.8 s | 6.3 s | 8.0 s |
| The same, best round of each task | 4.9 s | 5.6 s | 7.2 s |
| Median calls per task | 2 | 10 | 12 |
| The same, best round of each task | 2 | 10 | 12 |
| User's agreement asked | 13 | 0 | 0 |
| Trials that stopped the phone's accessibility services | 0 / 54 | 0 / 54 | 0 / 57 |
| Trials that replaced the keyboard | 0 / 57 | 0 / 57 | 57 / 57 |

**Success does not separate the three tools**: 57, 56 and 55 out of 57 is not a difference that 19 tasks can prove. The failure of
mobile-mcp is the one it already had with 1.6.6 below: a tap sent while the Files window was still sliding in landed on the
search field instead of the menu, and the fixed path has no way back from there, where an agent could have pressed back.
The two of mobilerun end on a tap sent without an error, after which the judge found the task not done: it answers nothing about
the effect of a tap, so the script took it as done, where an agent that read the screen again could have seen it.

**Calls do**: 2 per task, against 10 and 12, although those of mobile-mcp are higher than they need to be, since its gestures were
not grouped. **Time separates mobilerun, not mobile-mcp**: beside mobile-mcp, NexusAndroid is quicker on 11 tasks, by up to 4 s,
and slower on 8, by up to 0.9 s. What is left on the phone differs too: mobilerun puts its own keyboard in place of the user's.
mobile-mcp 1.0.23 stopped the accessibility services that were running; 1.0.25 no longer does.

| Task (done, median time, median calls) | NexusAndroid | mobile-mcp | mobilerun |
| --- | --- | --- | --- |
| ClockStopWatchRunning | 3/3, 3.2 s, 2 | 3/3, 3.7 s, 5 | 3/3, 3.5 s, 6 |
| ClockStopWatchPausedVerify | 3/3, 4.1 s, 2 | 3/3, 8.0 s, 7 | 2/3, 4.5 s, 8 |
| ClockTimerEntry | 3/3, 4.4 s, 2 | 3/3, 6.8 s, 13 | 3/3, 8.0 s, 14 |
| MarkorCreateFolder | 3/3, 5.2 s, 2 | 3/3, 4.8 s, 8 | 3/3, 6.6 s, 10 |
| ContactsAddContact | 3/3, 7.1 s, 3 | 3/3, 11.1 s, 37 | 3/3, 14.3 s, 19 |
| SimpleSmsSend | 3/3, 5.8 s, 5 | 3/3, 6.9 s, 13 | 3/3, 9.9 s, 15 |
| MarkorCreateNote | 3/3, 7.0 s, 2 | 3/3, 8.6 s, 16 | 3/3, 12.3 s, 18 |
| MarkorDeleteNote | 3/3, 5.4 s, 2 | 3/3, 4.7 s, 10 | 3/3, 9.2 s, 11 |
| SystemWifiTurnOff | 3/3, 6.3 s, 2 | 3/3, 5.9 s, 7 | 3/3, 7.8 s, 10 |
| SystemWifiTurnOn | 3/3, 6.0 s, 2 | 3/3, 5.7 s, 7 | 3/3, 7.4 s, 10 |
| SystemBluetoothTurnOn | 3/3, 6.5 s, 2 | 3/3, 6.2 s, 9 | 3/3, 7.8 s, 12 |
| SystemBluetoothTurnOff | 3/3, 6.4 s, 2 | 3/3, 6.4 s, 9 | 3/3, 8.0 s, 12 |
| SystemBrightnessMax | 3/3, 6.1 s, 4 | 3/3, 7.5 s, 12 | 3/3, 13.4 s, 14 |
| SystemBrightnessMin | 3/3, 6.0 s, 4 | 3/3, 7.6 s, 12 | 3/3, 13.5 s, 14 |
| CameraTakePhoto | 3/3, 3.4 s, 2 | 3/3, 3.1 s, 4 | 3/3, 3.9 s, 5 |
| SimpleSmsReply | 3/3, 4.4 s, 3 | 3/3, 4.8 s, 8 | 3/3, 6.5 s, 10 |
| RecipeDeleteSingleRecipe | 3/3, 7.1 s, 2 | 3/3, 6.1 s, 12 | 3/3, 9.7 s, 14 |
| ExpenseDeleteSingle | 3/3, 5.1 s, 2 | 3/3, 5.1 s, 10 | 2/3, 8.2 s, 12 |
| FilesDeleteFile | 3/3, 7.6 s, 4 | 2/3, 10.0 s, 31 | 3/3, 17.6 s, 22 |

### NexusAndroid became slower in 1.6.7

The same bench on the morning of the same day, with NexusAndroid 1.6.6, gave 57, 56 and 57 out of 57 and 4.5, 6.2 and 7.4 s:
NexusAndroid was then the quickest, or within 0.1 s of it, on every task. To know why it lost that lead, the published versions were
played in turn on 4 tasks, three times each (48 trials, all done):

| | 1.6.6 | 1.6.7 | 1.6.9 | 1.6.10 |
| --- | --- | --- | --- | --- |
| Median time of a task | 5.6 s | 6.8 s | 6.8 s | 6.8 s |

- About 1.2 s per task comes from 1.6.7, which waits on the user's own screen until a page has finished sliding in. On a Fold with
  Android 17, 3 lists out of 9 gave wrong places without that wait. It is kept: a second lost is better than a tap beside.
- The rest is the bench itself, slower in the evening than in the morning: 1.6.6 took 4.6 s on these 4 tasks, then 5.6 s.
- This virtual phone has no background screen (Android 14 or later needed), so every trial pays that wait. In the background,
  the default on a recent phone, it does not apply; that mode is not measured here.

The first run, on 22 December 2026 (NexusAndroid 1.1.1, mobile-mcp 1.0.23, mobilerun 1.0.0), gave 57, 55 and 56 out of 57.
Its times are not to be compared with these: the load of the PC was not the same.

## Read these figures with care

- We wrote the steps and we make one of the three tools. The scripts are here so that anyone can check or replay them.
- The 19 tasks are those that a fixed path can play: no reading to understand, no choice. They were not drawn at random.
- A trial round, not counted here, came first. NexusAndroid did 16 of its 19 tasks, the two others 19 of 19: two of the
  failures came from this bench's own script, one from a real defect (a tap on a sheet still sliding in, reported as
  done). That defect was fixed in 1.6.6. The two others were taken as published and got no such chance.
- mobile-mcp can run several commands in one call (`mobile_batch_commands`, since 1.0.3) and its instructions ask for it.
  The bench did not use it: each of its gestures is one call. Its number of calls is therefore higher than it needs to be,
  and its times may be too; how much was not measured. It still has to read the list before it aims at an element.
- Calls count every request to the tool. A model pays for each with a turn, usually much longer than the call itself: that
  time is not in these figures.
- For mobile-mcp and mobilerun, it is the script that waits for a late element: it reads the list again without a pause, for
  8 s at most, then plays the last tap once more. Those reads are in their calls and that wait in their time, most of all
  on the clock tasks of mobile-mcp. NexusAndroid waits by itself, inside the call. The "best round" lines leave out most of
  this and are the fairer ones.
- The run was paused once, after 36 trials, with the virtual phone turned off, then resumed from its file.
- The PC was also doing other work during part of the run. The tools take turns within each task, so the
  load falls on all three, but not evenly from one trial to the next: differences of a second or two mean nothing.
- NexusAndroid asks for the user's agreement before it sends, calls, pays or deletes for good. The bench answers yes, and
  the time is counted; in real use the user is asked.
- NexusAndroid waits until nobody has touched the phone for 15 s. The bench lets that time pass before the clock starts.
- mobile-mcp's list does not give the hint of an empty field: a screenshot is taken instead, and the field a reader would
  pick is given by its rank. mobilerun is driven through its local driver, without its agent.
- A virtual Pixel 6 on Android 13, drawn by the processor, is not a real phone: times compare the tools with each other.
- A trial whose phone, judge or tool did not start is played again and never counted; the log names each one.

## Replay it

Windows, Git Bash, Python 3.11 and 3.12, Node, the Android SDK (emulator, platform-tools). Everything goes to `$BENCH`. The
bench has its own adb server (port 5038, no network discovery): a real phone connected to the PC is never touched.

```bash
. ./env.sh && mkdir -p "$BENCH/avd" && cd "$BENCH"
git clone https://github.com/google-research/android_world repo && git -C repo checkout 55ddaf5
py -3.11 -m venv venv && venv/Scripts/pip install -r repo/requirements.txt && (cd repo && ../venv/Scripts/python setup.py install)
py -3.12 -m venv vmob && vmob/Scripts/pip install mobilerun==2.0.0
npm install --prefix npm @mobilenext/mobile-mcp@1.0.25
# A virtual device named AndroidWorldAvd: Pixel 6, system image android-33 google_apis x86_64.

bash emulator.sh &                               # from this folder, as all that follows
"$BENCH/venv/Scripts/python" world.py            # once: AndroidWorld's apps
"$BENCH/vmob/Scripts/python" -m mobilerun device setup     # once: mobilerun's Portal app
export NEXUS_ANDROID_EXE='C:\path\to\NexusAndroid.exe'
"$BENCH/venv/Scripts/python" bench.py --rounds 3 --output results.jsonl    # about two hours; resumes if interrupted
"$BENCH/venv/Scripts/python" summary.py results.jsonl
```
