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
| NexusAndroid | 1.1.1 | ADB and a helper started from the shell; nothing installed; several gestures per call |
| [mobile-mcp](https://github.com/mobile-next/mobile-mcp) | 1.0.23 | ADB and its device server; list, then gestures, which it can group (`mobile_batch_commands`); played here one per call |
| [mobilerun](https://github.com/droidrun/mobilerun) (formerly DroidRun) | 1.0.0 | its Portal app: an accessibility service and a keyboard; tree, then one gesture per call |

## Results

171 trials on 22 December 2026, all counted ([results.jsonl](results.jsonl)).

| | NexusAndroid | mobile-mcp | mobilerun |
| --- | --- | --- | --- |
| Tasks done, by AndroidWorld's judge | 57 / 57 | 55 / 57 | 56 / 57 |
| Said done, was not | 0 | 1 | 1 |
| Median time of a task | 11.6 s | 13.8 s | 14.0 s |
| The same, best round of each task | 9.4 s | 13.6 s | 11.4 s |
| Median calls per task | 2 | 13 | 14 |
| The same, best round of each task | 2 | 10 | 12 |
| User's agreement asked | 12 | 0 | 0 |
| Trials that stopped the phone's accessibility services | 0 / 55 | 56 / 56 | 0 / 57 |
| Trials that replaced the keyboard | 0 / 57 | 0 / 57 | 57 / 57 |

The three tools do these tasks: 57, 55 and 56 out of 57 is not a difference that 19 tasks can prove. Each of the three
failures happened once, on a task the same tool did in its two other rounds; their causes were not looked into. In two of
them the tool had reported no error: a camera tap that took no picture (mobile-mcp), an expense that was still there
(mobilerun).

The number of calls differs too, but this bench does not measure mobile-mcp at its best there: NexusAndroid's gestures were
grouped, mobile-mcp's were not, though it can group them. What is left on the phone does differ:
mobile-mcp stops the accessibility services that were running, mobilerun puts its own keyboard in place of the user's.
On time alone, the others are quicker on several tasks:

| Task (done, median time, median calls) | NexusAndroid | mobile-mcp | mobilerun |
| --- | --- | --- | --- |
| ClockStopWatchRunning | 3/3, 8.2 s, 2 | 3/3, 14.7 s, 34 | 3/3, 5.1 s, 6 |
| ClockStopWatchPausedVerify | 3/3, 10.1 s, 2 | 3/3, 20.4 s, 55 | 3/3, 9.2 s, 8 |
| ClockTimerEntry | 3/3, 8.8 s, 2 | 3/3, 19.8 s, 48 | 3/3, 10.0 s, 14 |
| MarkorCreateFolder | 3/3, 13.3 s, 2 | 3/3, 8.6 s, 10 | 3/3, 11.4 s, 10 |
| ContactsAddContact | 3/3, 17.5 s, 4 | 2/3, 19.4 s, 27 | 3/3, 20.0 s, 18 |
| SimpleSmsSend | 3/3, 11.6 s, 5 | 3/3, 10.6 s, 15 | 3/3, 14.0 s, 16 |
| MarkorCreateNote | 3/3, 15.5 s, 2 | 3/3, 15.0 s, 18 | 3/3, 22.1 s, 20 |
| MarkorDeleteNote | 3/3, 8.6 s, 2 | 3/3, 9.7 s, 11 | 3/3, 12.4 s, 12 |
| SystemWifiTurnOff | 3/3, 16.2 s, 2 | 3/3, 14.5 s, 9 | 3/3, 16.5 s, 12 |
| SystemWifiTurnOn | 3/3, 12.0 s, 2 | 3/3, 14.0 s, 9 | 3/3, 10.4 s, 10 |
| SystemBluetoothTurnOn | 3/3, 11.2 s, 2 | 3/3, 13.9 s, 11 | 3/3, 16.1 s, 14 |
| SystemBluetoothTurnOff | 3/3, 14.4 s, 2 | 3/3, 12.6 s, 11 | 3/3, 14.3 s, 14 |
| SystemBrightnessMax | 3/3, 9.6 s, 4 | 3/3, 13.7 s, 13 | 3/3, 19.6 s, 16 |
| SystemBrightnessMin | 3/3, 11.5 s, 4 | 3/3, 13.8 s, 13 | 3/3, 19.6 s, 16 |
| CameraTakePhoto | 3/3, 9.7 s, 2 | 2/3, 7.9 s, 4 | 3/3, 8.1 s, 6 |
| SimpleSmsReply | 3/3, 9.8 s, 3 | 3/3, 9.3 s, 9 | 3/3, 9.6 s, 10 |
| RecipeDeleteSingleRecipe | 3/3, 10.8 s, 2 | 3/3, 12.2 s, 13 | 3/3, 14.3 s, 15 |
| ExpenseDeleteSingle | 3/3, 8.6 s, 2 | 3/3, 9.2 s, 10 | 2/3, 10.6 s, 13 |
| FilesDeleteFile | 3/3, 19.4 s, 5 | 3/3, 24.9 s, 20 | 3/3, 31.5 s, 23 |

## Read these figures with care

- We wrote the steps and we make one of the three tools. The scripts are here so that anyone can check or replay them.
- The 19 tasks are those that a fixed path can play: no reading to understand, no choice. They were not drawn at random.
- The first runs found defects of NexusAndroid 1.1.0, fixed in 1.1.1, which is what is measured here. The two others
  were taken as published and got no such chance.
- mobile-mcp can run several commands in one call (`mobile_batch_commands`, since 1.0.3) and its instructions ask for it.
  The bench did not use it: each of its gestures is one call. Its number of calls is therefore higher than it needs to be,
  and its times may be too; how much was not measured. It still has to read the list before it aims at an element.
- Calls count every request to the tool. A model pays for each with a turn, usually much longer than the call itself: that
  time is not in these figures.
- For mobile-mcp and mobilerun, it is the script that waits for a late element: it reads the list again without a pause, for
  8 s at most, then plays the last tap once more. Those reads are in their calls and that wait in their time, most of all
  on the clock tasks of mobile-mcp. NexusAndroid waits by itself, inside the call. The "best round" lines leave out most of
  this and are the fairer ones.
- The PC was also compiling and testing other projects during part of the run. The tools take turns within each task, so the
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
py -3.12 -m venv vmob && vmob/Scripts/pip install mobilerun==1.0.0
npm install --prefix npm @mobilenext/mobile-mcp@1.0.23
# A virtual device named AndroidWorldAvd: Pixel 6, system image android-33 google_apis x86_64.

bash emulator.sh &                               # from this folder, as all that follows
"$BENCH/venv/Scripts/python" world.py            # once: AndroidWorld's apps
"$BENCH/vmob/Scripts/mobilerun" device setup     # once: mobilerun's Portal app
export NEXUS_ANDROID_EXE='C:\path\to\NexusAndroid.exe'
"$BENCH/venv/Scripts/python" bench.py --rounds 3 --output results.jsonl    # about two hours; resumes if interrupted
"$BENCH/venv/Scripts/python" summary.py results.jsonl
```
