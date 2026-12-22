"""Plays each task with each tool and lets AndroidWorld's own judge say whether it is done.

python bench.py --rounds 3 --output results.jsonl      (an interrupted run takes up where it stopped)"""
import argparse
import json
import logging
import os
import random
import socket
import subprocess
import time

import world  # first: it puts AndroidWorld on the path
from android_world import registry
from tasks import TASKS
from tools import TOOLS

only_one = socket.socket()
only_one.bind(("127.0.0.1", 58599))  # two benches on one phone would spoil each other
logging.disable(logging.CRITICAL)

KEYBOARD = "com.google.android.inputmethod.latin/com.android.inputmethod.latin.LatinIME"
FORWARDER = ("com.google.androidenv.accessibilityforwarder/"
             "com.google.androidenv.accessibilityforwarder.AccessibilityForwarder")  # AndroidWorld's own service
PORTAL = "com.mobilerun.portal/com.mobilerun.portal.service.MobilerunAccessibilityService"
HELPERS = "ps -A -o PID,ARGS | grep -E 'NexusQuery|DeviceServer' | grep -v grep"


def run(*command):
    return subprocess.run(command, capture_output=True, encoding="utf-8", errors="replace",
                          creationflags=0x08000000).stdout.strip()


def shell(command):
    return run(os.environ["ADB"], "-s", os.environ["SERIAL"], "shell", command)


def services():
    """How many accessibility services Android really runs."""
    count = shell('dumpsys accessibility | grep -c "Service\\[label="')
    return int(count) if count.isdigit() else -1


def running(expected):
    end = time.time() + 6
    while time.time() < end:
        if services() == expected:
            return True
        time.sleep(.5)
    return False


def clean(tool=""):
    """No helper of a previous tool, the phone's own keyboard, and the accessibility services this trial starts with."""
    run("taskkill", "/F", "/IM", "mobilecli*")
    for _ in range(20):
        shell(f"kill -9 $({HELPERS} | awk '{{print $1}}')")
        if not shell(HELPERS):
            break
        time.sleep(.3)
    shell("ime set " + KEYBOARD)
    wanted = [FORWARDER]
    if tool == "mobilerun":
        shell("monkey -p com.mobilerun.portal 1; sleep 1; input keyevent 3")
        wanted.append(PORTAL)
    put = "settings put secure enabled_accessibility_services "
    for _ in range(4):  # a service that crashed is started again only once turned off
        shell(put + "'\"\"'; sleep 1; " + put + ":".join(wanted) + "; settings put secure accessibility_enabled 1")
        if running(len(wanted)):
            return True
    return False


def trial(env, kinds, name, Tool, round_):
    clean()
    env.reset(go_home=True)
    random.seed(30 + round_)  # the same draw for every tool
    task = kinds[name](kinds[name].generate_random_params())
    task.initialize_task(env)
    ready = clean(Tool.name)
    shell("input keyevent 3")
    app, steps = TASKS[name](task.params)
    shell("am force-stop " + app)
    before = services()
    # NexusAndroid lets a phone's owner finish: nobody may have touched it for 15 s. Off the clock.
    time.sleep(16 if Tool.name == "NexusAndroid" else 3)
    tool = error = None
    seconds = 0
    try:
        tool = Tool()
        started = not tool.warm_up()
        clock = time.time()
        if started:
            try:
                tool.open(app)
                tool.play(steps)
            except Exception as problem:
                error = f"{type(problem).__name__}: {problem}"[:300]
            seconds = time.time() - clock
    except Exception as problem:
        started = False
        error = f"{type(problem).__name__}: {problem}"[:300]
    after, keyboard = services(), shell("settings get secure default_input_method")
    if tool:
        tool.close()
    alive = shell("echo alive") == "alive"
    judged = clean()
    if name.startswith("Clock"):  # these judges read the screen; elsewhere a refresh would turn Wi-Fi back on
        env.controller.refresh_env()
    time.sleep(1)
    try:
        success = task.is_successful(env) == 1
    except Exception as problem:
        success, judged = False, False
        error = f"{error or ''} judge: {problem!r}"[:300]
    try:
        task.tear_down(env)
    except Exception:
        pass  # the next trial starts from a reset phone
    result = {"task": name, "tool": Tool.name, "round": round_, "success": success, "claimed": error is None,
              "seconds": round(seconds, 2), "calls": tool.calls if tool else 0, "accords": tool.accords if tool else 0,
              "services_before": before, "services_after": after, "keyboard_changed": keyboard != KEYBOARD, "error": error}
    faults = [fault for fault, there in {"phone not ready": not ready, "tool not started": not started,
                                         "phone lost": not alive, "no judge": not judged}.items() if there]
    return result, faults, tool.trace if tool else []


def main():
    options = argparse.ArgumentParser()
    options.add_argument("--tools", default=",".join(t.name for t in TOOLS))
    options.add_argument("--tasks", default=",".join(TASKS))
    options.add_argument("--rounds", type=int, default=1)
    options.add_argument("--output", default="results.jsonl")
    options = options.parse_args()
    tools = [t for t in TOOLS if t.name in options.tools.split(",")]
    env = world.load()
    all_tasks = registry.TaskRegistry()
    kinds = all_tasks.get_registry(all_tasks.ANDROID_WORLD_FAMILY)
    done = set()
    if os.path.exists(options.output):
        with open(options.output, encoding="utf-8") as lines:
            done = {(r["task"], r["tool"], r["round"]) for r in map(json.loads, lines)}
    for round_ in range(options.rounds):
        for i, name in enumerate(options.tasks.split(",")):
            first = (round_ + i) % len(tools)  # each tool goes first in turn
            for Tool in tools[first:] + tools[:first]:
                if (name, Tool.name, round_) in done:
                    continue
                for _ in range(3):
                    result, faults, trace = trial(env, kinds, name, Tool, round_)
                    if not faults:
                        break
                    print("NOT COUNTED, played again:", ", ".join(faults), json.dumps(result), flush=True)
                print(json.dumps(result, ensure_ascii=False), flush=True)
                if not result["success"]:
                    for call, arguments, text in trace:
                        print("   >", call, arguments, "\n     " + text.replace("\n", "\n     "))
                if faults:
                    continue
                with open(options.output, "a", encoding="utf-8", newline="\n") as lines:
                    lines.write(json.dumps(result, ensure_ascii=False) + "\n")
    env.close()


if __name__ == "__main__":
    main()
