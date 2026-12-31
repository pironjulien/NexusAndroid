"""One driver per tool: the same steps, played through that tool's own calls. None of them chooses anything."""
import json
import os
import re
import time

from mcp_client import Client

BENCH, SERIAL = os.environ["BENCH"], os.environ["SERIAL"]


class Missed(Exception):
    """The tool could not play a step."""


def short(label):
    return label[3:] if label.startswith("id:") else label


class Tool:
    def __init__(self):
        self.calls = self.accords = 0
        self.trace = []
        self.client = self.start()

    def call(self, name, **arguments):
        self.calls += 1
        failed, text = self.client.call(name, **arguments)
        self.trace.append((name, json.dumps(arguments, ensure_ascii=False)[:160], text[:3000]))
        return failed, text

    def warm_up(self):
        """A first call without effect, off the clock: in a real session the server already runs. True if it failed."""
        failed, _ = self.call(self.WARM_UP)
        self.calls = 0
        return failed

    def close(self):
        self.client.close()


class NexusAndroid(Tool):
    """Several gestures per call; each answer holds the screen that follows."""
    name, WARM_UP = "NexusAndroid", "phone"

    def start(self):
        return Client([os.environ["NEXUS_ANDROID_EXE"], "--mcp"],
                      {"NEXUS_JOURNAL": "0", "USERPROFILE": os.path.join(BENCH, "profile"),
                       "NEXUS_ANDROID_SERIAL": SERIAL, "NEXUS_ANDROID_ADB": os.environ["ADB"]},
                      os.path.join(BENCH, "nexus.log"))

    def open(self, app):
        failed, self.seen = self.call("launch", app=app, then="elements")
        if failed:
            raise Missed(self.seen[:200])
        for _ in range(4):
            if "\n[" in self.seen and 'OCR "' not in self.seen:
                break
            time.sleep(1)
            self.seen = self.call("look")[1]

    def shows(self, label):
        return re.search(r'["(#/]' + re.escape(short(label)) + r'(?:["\)]|\s*$)', self.seen, re.M) is not None

    def play(self, steps):
        batch = []
        for kind, label, *value in steps:
            if kind == "tap":
                batch.append({"do": "tap", "target": label})
            elif kind == "long":
                batch.append({"do": "long_press", "target": label})
            elif kind == "type":
                batch.append({"do": "type", "target": label, "text": value[0]})
            elif kind == "replace":
                batch += [{"do": "clear", "target": label}, {"do": "type", "text": value[0]}]
            else:  # needs to see the screen first
                self.act(batch)
                batch = []
                if kind == "maybe":
                    if self.shows(label):
                        self.act([{"do": "tap", "target": label}])
                elif kind == "find":
                    self.find(label)
                elif kind == "slide":
                    self.slide(label, value[0])
        self.act(batch)

    def find(self, label):
        for i in range(18):
            if self.shows(label):
                return
            self.act([{"do": "scroll", "direction": "down" if i < 6 else "up"}])
        raise Missed("not found: " + label)

    def slide(self, label, share):
        if not self.shows(label):
            self.seen = self.call("look")[1]
        lines = [line for line in self.seen.split("\n") if line.rstrip().endswith(("/" + short(label), "#" + short(label)))]
        if not lines:
            raise Missed("not found: " + label)
        x, y = map(int, re.search(r"@(\d+),(\d+)", lines[0]).groups())
        self.act([{"do": "swipe", "target": f"{x},{y}", "to": f"{int(x * 2 * share)},{y}"}])

    def act(self, steps):
        retries = 0
        while steps:
            _, self.seen = self.call("act", steps=steps)
            report = [line for line in self.seen.split("\n") if line and line[0] in "✓~✗?="]
            if not report:
                raise Missed(self.seen[:200])
            steps = steps[sum(line[0] in "✓~=" for line in report):]
            last = report[-1]
            if last[0] not in "✗?":
                continue
            token = re.search(r"accord=([\w-]+)", self.seen)
            if "onfirm" in last or token:  # what a user would be asked, answered yes
                self.accords += 1
                if self.accords > 6:
                    raise Missed("asked again and again: " + last[:200])
                steps[0] = {**steps[0], "confirm": True, **({"accord": token[1]} if token else {})}
            elif retries < 2 and re.search("not found|disabled|covered", last):  # read again, then once more
                retries += 1
                target = short(str(steps[0].get("target")))
                point = [re.search(r"@(\d+,\d+)", line) for line in self.seen.split("\n")
                         if line.rstrip().endswith(("/" + target, "#" + target)) or '"' + target + '"' in line]
                if "covered" in last and point and point[0]:  # what the message says to do
                    steps[0] = {**steps[0], "target": point[0][1]}
                else:
                    time.sleep(.5)
            else:
                raise Missed(last[:200])


class ByList(Tool):
    """Read the list, find the element by its label, act on it, one gesture per call.

    mobile-mcp can also group commands (mobile_batch_commands): not used here, so its calls are overcounted."""

    def look_for(self, label, wait=8.0):
        def clean(text):
            return text.replace("\u2011", "-").strip()
        end = time.time() + wait
        while True:
            for e in self.elements():
                if label.startswith("id:") and e["id"].split("/")[-1] == short(label):
                    return e
                if label in (clean(e["text"]), clean(e["label"])) or clean(e["label"]) == "File " + label:
                    return e
            if time.time() > end:
                return None

    def play(self, steps):
        before = None  # the last tap, played once more when it opened nothing, as an agent that reads again would
        for kind, label, *value in steps:
            if kind == "find":
                self.find(label)
                continue
            element = self.look_for(label, 1.5 if kind == "maybe" else 8)
            if element is None and kind != "maybe" and before:
                again = self.look_for(before, .1)
                before = None
                if again:
                    self.tap(again)
                    element = self.look_for(label)
            if element is None:
                if kind == "maybe":
                    continue
                raise Missed("not found: " + label)
            if kind in ("tap", "maybe"):
                self.tap(element)
                before = label if kind == "tap" else None
            elif kind == "long":
                self.long(element)
            elif kind == "slide":  # the brightness slider, at the top of a 1080 pixel wide screen
                self.swipe(540, 212, int(1080 * value[0]), 212)
            else:
                self.tap(element)
                self.write(value[0])

    def find(self, label):
        previous = None
        for _ in range(8):  # the app is still opening: two equal reads before scrolling
            now = [(e["text"], e["label"]) for e in self.elements()]
            if now == previous and len(now) > 5:
                break
            previous = now
        for i in range(18):  # down, then up: a list may open where it was left
            if self.look_for(label, .1):
                return
            self.swipe(540, 1700, 540, 900) if i < 6 else self.swipe(540, 900, 540, 1700)
        raise Missed("not found: " + label)

    def do(self, name, **arguments):
        failed, text = self.call(name, **arguments)
        if failed:
            raise Missed(name + " " + text[:200])
        return text


class MobileMcp(ByList):
    name, WARM_UP = "mobile-mcp", "mobile_list_available_devices"
    # Its list does not give the hint of an empty field ("First name"): an agent would look at the image. One is taken,
    # and the field the eye would see there is given by its rank.
    HINTS = {"First name": 0, "Last name": 1, "Phone": 3}

    def start(self):
        return Client(["node", os.path.join(BENCH, "npm/node_modules/@mobilenext/mobile-mcp/lib/index.js"), "--stdio"],
                      {"MOBILEMCP_DISABLE_TELEMETRY": "1"}, os.path.join(BENCH, "mobile.log"))

    def look_for(self, label, wait=8.0):
        element = super().look_for(label, min(wait, 1) if label in self.HINTS else wait)
        if element is None and label in self.HINTS:
            self.do("mobile_take_screenshot", device="AndroidWorldAvd")
            fields = [e for e in self.elements() if e["class"] == "EditText"]
            if len(fields) > self.HINTS[label]:
                return fields[self.HINTS[label]]
        return element

    def on_phone(self, name, **arguments):
        return self.do("mobile_" + name, device="AndroidWorldAvd", **arguments)

    def open(self, app):
        self.on_phone("launch_app", packageName=app)

    def elements(self):
        found = []
        for line in self.on_phone("list_elements_on_screen").split("\n"):
            parts = re.match(r"(@e\d+) (\S+)(.*) at=(-?\d+),(-?\d+) size=(\d+)x(\d+)", line)
            if parts:
                said = {k: json.loads('"' + v + '"') for k, v in re.findall(r'(\w+)="((?:[^"\\]|\\.)*)"', parts[3])}
                found.append({"ref": parts[1], "class": parts[2], "text": said.get("text", ""),
                              "label": said.get("label", ""), "id": said.get("id", "")})
        return found

    def tap(self, element):
        self.on_phone("click_on_screen_at_coordinates", ref=element["ref"])

    def long(self, element):
        self.on_phone("long_press_on_screen_at_coordinates", ref=element["ref"])

    def write(self, text):
        self.on_phone("fill_text", text=text)

    def swipe(self, x1, y1, x2, y2):
        self.on_phone("drag_on_screen", x1=x1, y1=y1, x2=x2, y2=y2)


class Mobilerun(ByList):
    name, WARM_UP = "mobilerun", "get_date"

    def start(self):
        return Client([os.path.join(BENCH, "vmob/Scripts/python.exe"),
                       os.path.join(os.path.dirname(os.path.abspath(__file__)), "mobilerun_server.py")],
                      log=os.path.join(BENCH, "mobilerun.log"))

    def open(self, app):
        self.do("start_app", package=app)

    def elements(self):
        found = []

        def visit(node):
            box = node["boundsInScreen"]
            if node.get("isVisibleToUser", True):
                found.append({"x": (box["left"] + box["right"]) // 2, "y": (box["top"] + box["bottom"]) // 2,
                              "text": node["text"], "label": node["contentDescription"], "id": node["resourceId"]})
            for child in node.get("children", []):
                visit(child)

        state = json.loads(self.do("get_ui_tree"))
        if "a11y_tree" in state:  # else "No active window": the app is still opening, the list is read again
            visit(state["a11y_tree"])
        return found

    def tap(self, element):
        self.do("tap", x=element["x"], y=element["y"])

    def long(self, element):
        x, y = element["x"], element["y"]
        self.do("swipe", x1=x, y1=y, x2=x, y2=y, duration_ms=1000)

    def write(self, text):
        self.do("input_text", text=text, clear=True)

    def swipe(self, x1, y1, x2, y2):
        self.do("swipe", x1=x1, y1=y1, x2=x2, y2=y2, duration_ms=1000)


TOOLS = [NexusAndroid, MobileMcp, Mobilerun]
