"""python summary.py results.jsonl: the tables of the README."""
import json
import statistics
import sys

with open(sys.argv[1], encoding="utf-8") as lines:
    results = [json.loads(line) for line in lines]
tools = list(dict.fromkeys(["NexusAndroid", *sorted(r["tool"] for r in results)]))
tasks = list(dict.fromkeys(r["task"] for r in results))


def of(tool, task=None):
    return [r for r in results if r["tool"] == tool and task in (None, r["task"])]


def middle(rows, key):
    return statistics.median(r[key] for r in rows) if rows else 0


def best(rows, key):
    """The middle, over the tasks, of each task's best round: without the waits and rereads of a slow moment."""
    return statistics.median(min(r[key] for r in rows if r["task"] == task) for task in {r["task"] for r in rows})


def row(title, value):
    print(f"| {title} |", " | ".join(str(value(of(tool))) for tool in tools), "|")


print("| |", " | ".join(tools), "|\n| --- |" + " --- |" * len(tools))
row("Tasks done, by AndroidWorld's judge", lambda r: f"{sum(x['success'] for x in r)} / {len(r)}")
row("Said done, was not", lambda r: sum(x["claimed"] and not x["success"] for x in r))
row("Median time of a task", lambda r: f"{middle(r, 'seconds'):.1f} s")
row("The same, best round of each task", lambda r: f"{best(r, 'seconds'):.1f} s")
row("Median calls per task", lambda r: f"{middle(r, 'calls'):g}")
row("The same, best round of each task", lambda r: f"{best(r, 'calls'):g}")
row("User's agreement asked", lambda r: sum(x["accords"] for x in r))
row("Trials that stopped the phone's accessibility services", lambda r: f"{sum(x['services_after'] < x['services_before'] for x in r)} / {sum(x['services_before'] > 0 for x in r)}")
row("Trials that replaced the keyboard", lambda r: f"{sum(x['keyboard_changed'] for x in r)} / {len(r)}")
print("\n| Task (done, median time, median calls) |", " | ".join(tools), "|\n| --- |" + " --- |" * len(tools))
for task in tasks:
    print(f"| {task} |", " | ".join(
        f"{sum(x['success'] for x in r)}/{len(r)}, {middle(r, 'seconds'):.1f} s, {middle(r, 'calls'):g}"
        for r in (of(tool, task) for tool in tools)), "|")
print("\nFailures:")
for r in results:
    if not r["success"]:
        print("-", r["round"], r["tool"], r["task"], "said done" if r["claimed"] else r["error"])
