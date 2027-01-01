// A screen that nobody sees: a virtual display of the phone where the agent opens and drives an app while the user keeps
// their own screen, even when the phone is asleep and locked. Same identity as the rest of the helper (the adb shell, no
// installation, no video stream): the display is created by DisplayManager, drawn into memory (ImageReader), read by the
// accessibility connection of NexusQuery and touched by events that carry its number.
//
// Requests (`hidden <verb> <name> ...`; name: one screen per conversation; Android 14 or later):
//   start <name> <packages, by commas> <arguments of `am start`>   opens the screen if needed, starts the activity there, as from
//                                                            the icon: an app left open comes with its place
//   screen <name> none|full                                  same answer as `screen`
//   input <name> tap|swipe|scroll|draganddrop|pinch|keyevent|keycombination <numbers or keys>
//   type <name> <package> <expected content> <text>          same as `type`
//   closeall -                                               the same for all, and waits for it: before another copy of the
//                                                            helper takes over
//   close <name>                                             closes it: its apps go back behind the user's screen, still open
// Errors the PC understands: "unsupported:" (no hidden screen on this phone), "in-use:" (the user has
// this app in front, or "in-use elsewhere:<name>:<seconds unused>", another hidden screen has it, or none any more but time ran out), "closed:" (no such screen any more), "asleep:" (nothing sent: Android drops touches while the
// phone sleeps, and no accessibility action does the same thing there).
//
// Asleep, the phone drops every touch: a press, a long press and a scroll then go through the accessibility action of the
// element under the point, which needs no awake screen. Keys pass in both cases.

import android.app.UiAutomation;
import android.content.AttributionSource;
import android.content.Context;
import android.content.ContextWrapper;
import android.graphics.Bitmap;
import android.graphics.PixelFormat;
import android.graphics.Rect;
import android.hardware.display.DisplayManager;
import android.hardware.display.VirtualDisplay;
import android.media.Image;
import android.media.ImageReader;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.HandlerThread;
import android.os.SystemClock;
import android.util.SparseArray;
import android.view.InputEvent;
import android.view.KeyEvent;
import android.view.MotionEvent;
import android.view.accessibility.AccessibilityNodeInfo;

import java.io.ByteArrayOutputStream;
import java.io.InputStream;
import java.lang.reflect.Constructor;
import java.lang.reflect.InvocationTargetException;
import java.lang.reflect.Method;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collections;
import java.util.HashMap;
import java.util.HashSet;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.concurrent.atomic.AtomicInteger;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

final class HiddenScreen {
    static final int WIDTH = 1080, HEIGHT = 2000;  // sent to the agent pixel for pixel (images.md: 2000 at most)
    private static final int DENSITY = 420;
    private static final int MOST = 4;  // screens open at once
    private static final long IDLE_MS = 20 * 60_000L;  // unused: closed, with its apps
    private static final long HELD_MS = 30_000L;  // unused for longer, a screen gives its app to who asks for it
    private static final long STILL_MS = 100, STILL_AT_MOST_MS = 1_000, ALIKE_AT_MOST_MS = 300, RESTING_MS = 200;
    private static final int STATE_ON = 2;  // Display.STATE_ON
    private static final long LIGHT_MS = 1_000, RESUME_MS = 1_500;
    private static final long START_WAIT_MS = 5_500, START_ANSWER_MS = 7_000, START_LATEST_MS = 4_500;
    private static final String IN_FRONT = "in-use: the user has this app in front";
    private static final long ANSWER_MS = 1_500;  // a refusal comes at once; later, the app was busy and may still act
    private static final long FRAME_MS = 50;
    private static final long CAPTURE_REST_MS = 10_000;  // a capture without an answer takes seconds: the frames until then
    private static final long CLOSE_WAIT_MS = 3_000, CLOSE_REST_MS = 700;
    private static final int FIRST_API = 34;  // Android 14: a display with a focus of its own, that never takes the user's
    // DisplayManager flags, as the scrcpy server sets them; and the content goes with the screen, and it never takes the
    // focus of the user's screen. Without ROTATES_WITH_CONTENT: a turned picture would no longer match the tree read with it.
    private static final int PUBLIC = 1, PRESENTATION = 1 << 1, OWN_CONTENT_ONLY = 1 << 3, SUPPORTS_TOUCH = 1 << 6,
            DESTROY_CONTENT_ON_REMOVAL = 1 << 8, TRUSTED = 1 << 10,
            OWN_DISPLAY_GROUP = 1 << 11, ALWAYS_UNLOCKED = 1 << 12, TOUCH_FEEDBACK_DISABLED = 1 << 13,
            OWN_FOCUS = 1 << 14, STEAL_TOP_FOCUS_DISABLED = 1 << 16;
    private static final int IME_HIDE = 2;  // WindowManager.DISPLAY_IME_POLICY_HIDE: the keyboard stays with the user
    // FLAG_ACTIVITY_NEW_TASK | FLAG_ACTIVITY_NO_ANIMATION. Never MULTIPLE_TASK: a second copy is a new window for Chrome, which
    // then closed the one that held the user's tabs (30/12/2026).
    private static final int START_FLAGS = 0x10010000;
    private static final int ACTION_FOCUS = 1, ACTION_CLICK = 16, ACTION_LONG_CLICK = 32, ACTION_SCROLL_FORWARD = 0x1000,
            ACTION_SCROLL_BACKWARD = 0x2000;
    private static final int SCROLL_UP = 0x01020038, SCROLL_LEFT = 0x01020039, SCROLL_DOWN = 0x0102003a,
            SCROLL_RIGHT = 0x0102003b;  // android.R.id.accessibilityActionScroll*
    private static final int DOWN = 0, UP = 1, MOVE = 2, CANCEL = 3, POINTER_DOWN = 5, POINTER_UP = 6;
    private static final int TOUCHSCREEN = 0x1002, KEYBOARD = 0x101;
    private static final int ASYNC = 0, WAIT_FOR_FINISH = 2;  // InputManager.INJECT_INPUT_EVENT_MODE_*

    private static final Map<String, HiddenScreen> OPEN = Collections.synchronizedMap(new LinkedHashMap<>());
    private static HandlerThread frames;

    private final VirtualDisplay display;
    private final ImageReader reader;
    private final int id;
    /** The tasks that existed before this screen: never ours to remove. */
    private final Set<String> earlier = new HashSet<>();
    /** The task that was in front of the user's sleeping screen when it was taken here: it goes back there, as long as
     *  that screen still shows what stood behind it. */
    private String front = "", shownInstead = "";
    private Image latest;
    private volatile long drawnAt;
    private long noCaptureUntil;
    private boolean veiled;  // turned on alone once: its frames are black since
    private String resting = "";
    private volatile long used = System.currentTimeMillis();

    /** Screens being closed count: the helper must not end before Android has taken their apps back. */
    private static final AtomicInteger CLOSING = new AtomicInteger();

    static boolean anyOpen() {
        return !OPEN.isEmpty() || CLOSING.get() > 0;
    }

    static byte[] run(String[] argv) {
        synchronized (NexusQuery.SCREEN_LOCK) {
            NexusQuery.lastScreen = System.currentTimeMillis();
            HiddenScreen screen = OPEN.get(argv[2]);
            try {
                if ("closeall".equals(argv[1])) {
                    for (String open : new ArrayList<>(OPEN.keySet())) {
                        OPEN.remove(open).close();
                    }
                    awaitClosed();
                    return NexusQuery.empty();
                }
                if ("close".equals(argv[1])) {
                    if (screen != null) {
                        OPEN.remove(argv[2]);
                        screen.close();
                    }
                    return NexusQuery.empty();
                }
                if ("start".equals(argv[1]) && argv.length > 4) {
                    return start(argv, screen);
                }
                if (screen == null) {
                    return NexusQuery.failure("closed: no such hidden screen");
                }
                screen.used = System.currentTimeMillis();
                screen.lightUp(true);
                switch (argv[1]) {
                    case "screen":
                        if ("full".equals(argv[3])) {
                            screen.still();
                        }
                        return NexusQuery.snapshot("full".equals(argv[3]), false, screen);
                    case "input":
                        screen.input(Arrays.copyOfRange(argv, 3, argv.length));
                        return NexusQuery.empty();
                    case "type": {
                        AccessibilityNodeInfo root = screen.root();
                        return NexusQuery.type(root == null ? null : root.findFocus(NexusQuery.FOCUS_INPUT), argv[3], argv[4],
                                argv[5]);
                    }
                    default:
                        return NexusQuery.failure("Error: hidden start|screen|input|type|close");
                }
            } catch (Dropped e) {
                return NexusQuery.failure("scroll-dropped: ");
            } catch (Asleep e) {
                return NexusQuery.failure("asleep: " + e.getMessage());
            } catch (InvocationTargetException e) {
                return NexusQuery.failure("Error: hidden " + argv[1] + " (" + e.getCause() + ")");
            } catch (Throwable e) {
                return NexusQuery.failure("Error: hidden " + argv[1] + " (" + e + ")");
            } finally {
                NexusQuery.lastScreen = System.currentTimeMillis();
            }
        }
    }

    /** Closed when unused for a while, by the watchdog of the helper. */
    static void closeIdle() {
        for (Map.Entry<String, HiddenScreen> open : new ArrayList<>(OPEN.entrySet())) {
            if (System.currentTimeMillis() - open.getValue().used > IDLE_MS) {
                synchronized (NexusQuery.SCREEN_LOCK) {
                    if (System.currentTimeMillis() - open.getValue().used > IDLE_MS && OPEN.remove(open.getKey()) != null) {
                        open.getValue().close();
                    }
                }
            }
        }
    }

    // ---------------------------------------------------------------- opening, closing

    private static byte[] start(String[] argv, HiddenScreen screen) throws Exception {
        long begun = SystemClock.uptimeMillis();
        if (Build.VERSION.SDK_INT < FIRST_API) {
            return NexusQuery.failure("unsupported: a hidden screen needs Android 14 or later");
        }
        String[] intent = Arrays.copyOfRange(argv, 4, argv.length);
        String[] apps = argv[3].split(",");
        // A screen being closed takes its apps back to the user's: one started meanwhile would leave with them.
        awaitClosed();
        String shown = inFront();
        boolean theirs = names(shown, apps);
        if (theirs && awake()) {
            return NexusQuery.failure(IN_FRONT);
        }
        Set<String> holders = elsewhere(apps, screen);
        for (String holder : holders) {
            long unused = System.currentTimeMillis() - OPEN.get(holder).used;
            if (unused < HELD_MS) {
                return NexusQuery.failure("in-use elsewhere:" + holder + ":" + unused / 1000);
            }
        }
        if (!holders.isEmpty()) {
            // Left alone (a conversation that is over, a script that failed), they block nobody. Closed, and not only emptied: their next
            // call must hear so, never press on the page of the other.
            for (String holder : holders) {
                OPEN.remove(holder).close();
            }
            awaitClosed();
            // The app the user had left in front is back there.
            shown = inFront();
            theirs = names(shown, apps);
            if (theirs && awake()) {
                return NexusQuery.failure(IN_FRONT);
            }
        }
        if (SystemClock.uptimeMillis() - begun > START_LATEST_MS) {
            return NexusQuery.failure("in-use elsewhere::0");  // no time left to start it and say so: asked again
        }
        boolean opened = screen == null;
        if (opened) {
            while (OPEN.size() >= MOST) {
                String oldest = Collections.min(new ArrayList<>(OPEN.entrySet()),
                        (a, b) -> Long.compare(a.getValue().used, b.getValue().used)).getKey();
                OPEN.remove(oldest).close();
            }
            try {
                screen = new HiddenScreen();
            } catch (InvocationTargetException e) {
                return NexusQuery.failure("unsupported: " + e.getCause());
            } catch (ReflectiveOperationException | RuntimeException | LinkageError e) {
                return NexusQuery.failure("unsupported: " + e);
            }
            OPEN.put(argv[2], screen);
        }
        screen.used = System.currentTimeMillis();
        Set<String> left = tasks("recents", null);
        left.removeAll(tasks("activities", "Display #" + screen.id + " "));
        screen.earlier.addAll(left);
        if (theirs) {
            screen.front = focusedTask(shown);
            screen.shownInstead = "";
        }
        screen.lightUp(false);  // another page comes: the old one is not waited for
        List<String> command = new ArrayList<>(Arrays.asList("am", "start", "--display", String.valueOf(screen.id), "-f",
                String.valueOf(START_FLAGS)));
        command.addAll(Arrays.asList(intent));
        java.lang.Process process = new ProcessBuilder(command).redirectErrorStream(true).start();
        process.getOutputStream().close();
        ByteArrayOutputStream out = new ByteArrayOutputStream();
        // `am start -W` ends once the page is drawn, which the PC could not tell from the one before in the same app. Not awaited
        // longer than the PC waits for an answer.
        Thread reading = new Thread(() -> {
            byte[] chunk = new byte[4096];
            try (InputStream in = process.getInputStream()) {
                for (int n; (n = in.read(chunk)) > 0; ) {
                    synchronized (out) {
                        out.write(chunk, 0, n);
                    }
                }
            } catch (java.io.IOException e) {
                // ended
            }
        });
        reading.setDaemon(true);
        reading.start();
        // The answer leaves before the 8 s after which nobody reads it any more.
        reading.join(Math.max(1, Math.min(START_WAIT_MS, begun + START_ANSWER_MS - SystemClock.uptimeMillis())));
        String said;
        synchronized (out) {
            said = new String(out.toByteArray(), StandardCharsets.UTF_8);
        }
        if (!screen.front.isEmpty() && screen.shownInstead.isEmpty()) {
            screen.shownInstead = focusedTask(inFront());
        }
        if (opened && Pattern.compile("(?m)^(Error|Exception|SecurityException)").matcher(said).find()) {
            OPEN.remove(argv[2]);
            screen.close();
        }
        return NexusQuery.table(new String[] {"output"}, Collections.singletonList(new String[] {said}));
    }

    private static boolean names(String shown, String[] apps) {
        for (String app : apps) {
            if (!app.isEmpty() && shown.contains(" " + app + "/")) {
                return true;
            }
        }
        return false;
    }

    private static void awaitClosed() {
        for (long end = SystemClock.uptimeMillis() + CLOSE_WAIT_MS + CLOSE_REST_MS;
                CLOSING.get() > 0 && SystemClock.uptimeMillis() < end; ) {
            SystemClock.sleep(50);
        }
    }

    private static String focusedTask(String shown) {
        Matcher task = Pattern.compile("mFocusedApp=.* t(\\d+)[ }]").matcher(shown);
        return task.find() ? task.group(1) : "";
    }

    /** The names of the other hidden screens that have one of these apps: starting it here would take it from there. */
    private static Set<String> elsewhere(String[] apps, HiddenScreen here) throws Exception {
        Map<String, String> others = new HashMap<>();
        for (Map.Entry<String, HiddenScreen> open : new ArrayList<>(OPEN.entrySet())) {
            if (open.getValue() != here) {
                others.put("Display #" + open.getValue().id + " ", open.getKey());
            }
        }
        Set<String> holders = new HashSet<>();
        if (others.isEmpty()) {
            return holders;
        }
        String holder = null;
        for (String line : NexusQuery.dump("activity", new String[] {"Display #", "ActivityRecord{"}, "activities").split("\n")) {
            if (line.startsWith("Display #")) {
                holder = others.get(line.substring(0, line.indexOf(' ', 9) + 1));
            }
            for (String app : apps) {
                // The activities of the tasks alone: general lines on every display follow the last section.
                if (holder != null && !app.isEmpty() && line.contains("* Hist ") && line.contains(" " + app + "/")) {
                    holders.add(holder);
                }
            }
        }
        return holders;
    }

    /** What the user's screen shows: the focus, and every app at work there (both halves of a split screen, the app under a
     *  menu or the notification shade, which have the focus without naming it). */
    private static String inFront() throws Exception {
        StringBuilder shown = new StringBuilder(NexusQuery.dump("window", NexusQuery.WINDOW_LINES, "displays"));
        boolean ours = false;
        for (String line : NexusQuery.dump("activity", new String[] {"Display #", "Resumed"}, "activities").split("\n")) {
            if (line.startsWith("Display #")) {
                ours = line.startsWith("Display #0 ");
            } else if (ours) {
                shown.append(line).append('\n');
            }
        }
        return shown.toString();
    }

    private HiddenScreen() throws Exception {
        if (frames == null) {
            frames = new HandlerThread("NexusFrames");
            frames.setDaemon(true);
            frames.start();
        }
        reader = ImageReader.newInstance(WIDTH, HEIGHT, PixelFormat.RGBA_8888, 3);
        // The last frame is kept, the others given back at once: a full queue would stop on an old picture.
        reader.setOnImageAvailableListener(ready -> {
            synchronized (reader) {
                try {
                    Image next = ready.acquireLatestImage();
                    if (next != null) {
                        if (latest != null) {
                            latest.close();
                        }
                        latest = next;
                        drawnAt = SystemClock.uptimeMillis();
                    }
                } catch (IllegalStateException e) {
                    // closed meanwhile
                }
            }
        }, new Handler(frames.getLooper()));
        Constructor<?> constructor = DisplayManager.class.getDeclaredConstructor(Context.class);
        constructor.setAccessible(true);
        DisplayManager manager = (DisplayManager) constructor.newInstance(new Shell((Context) NexusQuery.context()));
        int flags = PUBLIC | PRESENTATION | OWN_CONTENT_ONLY | SUPPORTS_TOUCH
                | DESTROY_CONTENT_ON_REMOVAL | TRUSTED | OWN_DISPLAY_GROUP | ALWAYS_UNLOCKED | TOUCH_FEEDBACK_DISABLED
                | OWN_FOCUS | STEAL_TOP_FOCUS_DISABLED;
        display = manager.createVirtualDisplay("nexus-hidden", WIDTH, HEIGHT, DENSITY, reader.getSurface(), flags);
        if (display == null) {
            reader.close();
            throw new IllegalStateException("Android gave no display");
        }
        id = display.getDisplay().getDisplayId();
        try {
            Object windows = service("window", "android.view.IWindowManager$Stub");
            windows.getClass().getMethod("setDisplayImePolicy", int.class, int.class).invoke(windows, id, IME_HIDE);
        } catch (ReflectiveOperationException e) {
            // The keyboard may then show there; the user's screen is not concerned.
        }
    }

    /** The apps first, back behind the user's screen as if they had left them for the home screen, then the screen once they
     *  have gone: removed under them, Android closed them and kept an empty shell of it. The caller does not wait for that. */
    private void close() {
        CLOSING.incrementAndGet();
        Thread closing = new Thread(() -> {
            String heading = "Display #" + id + " ";
            try {
                Object manager = service("activity_task", "android.app.IActivityTaskManager$Stub");
                Set<String> here = tasks("activities", heading);
                boolean asTheyLeftIt = !front.isEmpty() && !awake() && focusedTask(inFront()).equals(shownInstead);
                for (String task : here) {
                    try {
                        manager.getClass().getMethod("moveRootTaskToDisplayOnTopOrBottom", int.class, int.class, boolean.class)
                                .invoke(manager, Integer.parseInt(task), 0, asTheyLeftIt && task.equals(front));
                    } catch (InvocationTargetException e) {
                        continue;  // refused for this one: it goes with the screen
                    } catch (ReflectiveOperationException e) {
                        // A phone without it: what was opened here is closed; the user's own app starts again where it saved.
                        if (!earlier.contains(task)) {
                            manager.getClass().getMethod("removeTask", int.class).invoke(manager, Integer.parseInt(task));
                        }
                    }
                }
                for (long end = System.currentTimeMillis() + CLOSE_WAIT_MS; System.currentTimeMillis() < end; ) {
                    SystemClock.sleep(100);
                    if (tasks("activities", heading).isEmpty()) {
                        break;
                    }
                }
                SystemClock.sleep(CLOSE_REST_MS);  // the closing transition ends
            } catch (Exception e) {
                // They go with the screen.
            }
            try {
                display.release();
                synchronized (reader) {
                    if (latest != null) {
                        latest.close();
                        latest = null;
                    }
                    reader.close();
                }
            } finally {
                CLOSING.decrementAndGet();
            }
        });
        closing.start();
    }

    private static final Pattern TASK = Pattern.compile("Task\\{\\w+ #(\\d+)[ }]");

    /** Task numbers in `dumpsys activity <section>`, of one display when its heading is given. */
    private static Set<String> tasks(String section, String heading) throws Exception {
        Set<String> found = new HashSet<>();
        boolean here = heading == null;
        for (String line : NexusQuery.dump("activity", new String[] {"Task{", "Display #"}, section).split("\n")) {
            if (heading != null && line.startsWith("Display #")) {
                here = line.startsWith(heading);
            }
            Matcher task = TASK.matcher(line);
            // Root tasks only: "* Task{", at the first level of the display.
            if (here && line.matches(" {0,4}\\* .*") && task.find()) {
                found.add(task.group(1));
            }
        }
        return found;
    }

    private static Object service(String name, String stub) throws ReflectiveOperationException {
        Object binder = Class.forName("android.os.ServiceManager").getMethod("getService", String.class).invoke(null, name);
        return Class.forName(stub).getMethod("asInterface", Class.forName("android.os.IBinder")).invoke(null, binder);
    }

    /** The system's context under the name of the shell, which owns the permissions used here. */
    private static final class Shell extends ContextWrapper {
        Shell(Context base) {
            super(base);
        }

        @Override
        public String getPackageName() {
            return "com.android.shell";
        }

        @Override
        public String getOpPackageName() {
            return "com.android.shell";
        }

        @Override
        public Context getApplicationContext() {
            return this;
        }

        @Override
        public AttributionSource getAttributionSource() {
            return new AttributionSource.Builder(2000).setPackageName("com.android.shell").build();
        }
    }

    /** Some makers (Samsung) put this screen in the power group of the phone, whatever its flags: once the phone's own is wholly
     *  off, no longer showing its clock, this one goes off too and Android stops its apps. It is then turned on alone, the
     *  phone asleep all the same. Asked again before each request, since every change of the phone's own screen turns it off. */
    private void lightUp(boolean redrawn) throws Exception {
        Object manager = service("display", "android.hardware.display.IDisplayManager$Stub");
        if (lit(manager)) {
            return;
        }
        veiled = true;
        for (Method method : manager.getClass().getMethods()) {
            Class<?>[] takes = method.getParameterTypes();
            if (method.getName().equals("requestDisplayPower") && takes.length == 2 && takes[0] == int.class
                    && (takes[1] == int.class || takes[1] == boolean.class)) {
                method.invoke(manager, id, takes[1] == int.class ? (Object) STATE_ON : (Object) true);
            }
        }
        for (long end = SystemClock.uptimeMillis() + LIGHT_MS; !lit(manager) && SystemClock.uptimeMillis() < end; ) {
            SystemClock.sleep(20);
        }
        // Its app was stopped: it starts again, and its page fills in. Read before, it lacks what is not there yet.
        int before = -1;
        for (long end = SystemClock.uptimeMillis() + RESUME_MS; redrawn && SystemClock.uptimeMillis() < end
                && !tasks("activities", "Display #" + id + " ").isEmpty(); ) {
            int now = size(readRoot(), end);
            if (now > 1 && now == before) {
                return;
            }
            before = now;
            SystemClock.sleep(STILL_MS);
        }
    }

    /** What is visible there; counted no longer than that, an app that starts again answers slowly. */
    private static int size(AccessibilityNodeInfo node, long end) {
        if (node == null || !node.isVisibleToUser()) {
            return 0;
        }
        int count = 1;
        for (int i = 0; i < node.getChildCount() && SystemClock.uptimeMillis() < end; i++) {
            count += size(node.getChild(i), end);
        }
        return count;
    }

    /** Asked of the service itself: Display.getState answers from a copy that this process does not always refresh. */
    private boolean lit(Object manager) throws Exception {
        Object info = manager.getClass().getMethod("getDisplayInfo", int.class).invoke(manager, id);
        return info != null && info.getClass().getField("state").getInt(info) == STATE_ON;
    }

    // ---------------------------------------------------------------- reading

    /** The windows of this screen, as `getWindows` gives those of the user's. */
    List<?> windows() throws Exception {
        SparseArray<?> all = (SparseArray<?>) UiAutomation.class.getMethod("getWindowsOnAllDisplays")
                .invoke(NexusQuery.connect());
        Object ours = all.get(id);
        return ours == null ? Collections.emptyList() : (List<?>) ours;
    }

    private Object active() throws Exception {
        Object front = null;
        for (Object window : windows()) {
            if ((boolean) window.getClass().getMethod("isFocused").invoke(window)) {
                return window;
            }
            if (front == null || NexusQuery.number(window, "getLayer") > NexusQuery.number(front, "getLayer")) {
                front = window;
            }
        }
        return front;
    }

    AccessibilityNodeInfo root() throws Exception {
        // A window that slides in stands across an edge of the screen: read again until it is inside, or where it stays (a sheet,
        // a side panel), which is then known for the next reads.
        long end = SystemClock.uptimeMillis() + STILL_AT_MOST_MS, since = SystemClock.uptimeMillis();
        AccessibilityNodeInfo root = readRoot();
        String place = place(root);
        while (!place.isEmpty() && !place.equals(resting) && SystemClock.uptimeMillis() < end
                && (place.startsWith("!") || SystemClock.uptimeMillis() - since < RESTING_MS)) {
            SystemClock.sleep(40);
            root = readRoot();
            String now = place(root);
            if (!now.equals(place)) {
                since = SystemClock.uptimeMillis();
                place = now;
            }
        }
        resting = place.startsWith("!") ? "" : place;
        return root;
    }

    /** Empty when the window fills the screen or stands clear of its sides; else where it is, "!" first when part of it is outside:
     *  no window stays there. */
    private static String place(AccessibilityNodeInfo root) {
        if (root == null) {
            return "";
        }
        Rect box = new Rect();
        root.getBoundsInScreen(box);
        boolean fills = box.left <= 0 && box.top <= 0 && box.right >= WIDTH && box.bottom >= HEIGHT
                && box.right - box.left <= WIDTH && box.bottom - box.top <= HEIGHT;
        boolean clear = box.left > 0 && box.right < WIDTH && box.top > 0 && box.bottom < HEIGHT;
        boolean outside = box.left < 0 || box.top < 0 || box.right > WIDTH || box.bottom > HEIGHT;
        return fills || clear ? "" : (outside ? "!" : "") + box.left + "," + box.top + "," + box.right + "," + box.bottom;
    }

    /** Before a picture: what is drawn is the page read with it once nothing has been drawn for a moment. Not for ever: a video
     *  never stops, and its picture is then refused by the comparison of the two reads around it. */
    private void still() {
        long end = SystemClock.uptimeMillis() + STILL_AT_MOST_MS;
        for (long now; (now = SystemClock.uptimeMillis()) < end && now - drawnAt < STILL_MS; ) {
            SystemClock.sleep(STILL_MS - (now - drawnAt));
        }
    }

    private AccessibilityNodeInfo readRoot() throws Exception {
        // A page read while it slides in keeps those places in Android's cache, and nothing here moves again to correct them.
        NexusQuery.forget();
        Object window = active();
        return window == null ? null : (AccessibilityNodeInfo) window.getClass().getMethod("getRoot").invoke(window);
    }

    /** The state lines the PC judges a gesture on: this screen is never asleep nor locked, and its focus is its own. */
    String state() throws Exception {
        // mFocusedApp too: a menu that has the focus ("PopupWindow:1a2b") does not name its app.
        StringBuilder focus = new StringBuilder();
        boolean ours = false;
        for (String line : NexusQuery.dump("window", new String[] {"Display: mDisplayId=", "mCurrentFocus=",
                "mFocusedApp="}, "displays")
                .split("\n")) {
            if (line.contains("Display: mDisplayId=")) {
                ours = line.matches(".*mDisplayId=" + id + "(\\D.*)?");
            } else if (ours) {
                focus.append(line).append('\n');
            }
        }
        return "mWakefulness=Awake\nisKeyguardShowing=false\n" + withApp(focus.toString(), id,
                () -> NexusQuery.dump("activity", new String[] {"Display #", "topResumedActivity="}, "activities"));
    }

    interface Reading {
        String read() throws Exception;
    }

    /** Android 14 names no app for this screen while a menu or a tip has its focus (mFocusedApp=null): the activity at work
     *  here does. Asked only then, this dump is a second one. */
    static String withApp(String focus, int id, Reading activities) throws Exception {
        if (!focus.contains("mCurrentFocus=Window{") || focus.matches("(?s).*(mCurrentFocus|mFocusedApp)=[^\n]* [\\w.]+/.*")) {
            return focus;
        }
        boolean ours = false;
        for (String line : activities.read().split("\n")) {
            if (line.contains("Display #")) {
                ours = line.matches(".*Display #" + id + "(\\D.*)?");
            } else if (ours && line.contains("topResumedActivity=ActivityRecord{")) {
                return focus + "mFocusedApp=" + line.substring(line.indexOf('=') + 1) + "\n";
            }
        }
        return focus;
    }

    /** What this screen holds at this moment, protected windows black, as in any capture. Asked of the window manager, which draws the
     *  windows themselves: once the phone's own screen has been off, Android leaves a black veil (ColorFade) over the display, and every
     *  frame that comes out of it is black. Without an answer, the last frame; null before the first one, or if it would be black. */
    Bitmap picture() {
        SystemClock.sleep(FRAME_MS);  // the page just read, not the one before
        Bitmap shot = SystemClock.uptimeMillis() < noCaptureUntil ? null : capture();
        // The frames may no longer say when the page has stopped moving: two pictures alike do. Not waited for long: some pages
        // never stop shimmering (Google Photos), and what moves for good is refused by the two reads of the tree.
        for (long end = SystemClock.uptimeMillis() + ALIKE_AT_MOST_MS; veiled && shot != null && SystemClock.uptimeMillis() < end; ) {
            SystemClock.sleep(FRAME_MS);
            Bitmap next = capture();
            if (next == null || next.sameAs(shot)) {
                break;
            }
            shot = next;
        }
        if (shot != null || veiled) {
            return shot;
        }
        synchronized (reader) {
            if (latest == null) {
                return null;
            }
            Image.Plane plane = latest.getPlanes()[0];
            Bitmap wide = Bitmap.createBitmap(plane.getRowStride() / plane.getPixelStride(), HEIGHT, Bitmap.Config.ARGB_8888);
            wide.copyPixelsFromBuffer(plane.getBuffer().rewind());
            return wide.getWidth() == WIDTH ? wide : Bitmap.createBitmap(wide, 0, 0, WIDTH, HEIGHT);
        }
    }

    private Bitmap capture() {
        try {
            Object windows = service("window", "android.view.IWindowManager$Stub");
            for (Method method : windows.getClass().getMethods()) {
                Class<?>[] takes = method.getParameterTypes();
                if (!method.getName().equals("captureDisplay") || takes.length != 3 || takes[0] != int.class) {
                    continue;
                }
                Object listener = takes[2].getEnclosingClass().getMethod("createSyncCaptureListener").invoke(null);
                method.invoke(windows, id, null, listener);
                Method answer = listener.getClass().getMethod("getBuffer");
                answer.setAccessible(true);
                Object taken = answer.invoke(listener);
                if (taken == null) {
                    break;
                }
                // Copied, then given back at once: each one holds the memory of a whole screen.
                try (AutoCloseable held = (AutoCloseable) taken.getClass().getMethod("getHardwareBuffer").invoke(taken)) {
                    Bitmap shot = (Bitmap) taken.getClass().getMethod("asBitmap").invoke(taken);
                    if (shot != null && shot.getWidth() == WIDTH && shot.getHeight() == HEIGHT) {
                        return shot.copy(Bitmap.Config.ARGB_8888, false);
                    }
                }
            }
        } catch (Exception e) {
            // another shape on this version: the frames
        }
        noCaptureUntil = SystemClock.uptimeMillis() + CAPTURE_REST_MS;
        return null;
    }

    // ---------------------------------------------------------------- gestures

    /** The phone sleeps and nothing else than a touch does this: nothing was sent. */
    private static final class Asleep extends Exception {
        Asleep(String gesture) {
            super("the phone sleeps and drops touches; no accessibility action for this " + gesture);
        }
    }

    private static boolean awake() throws Exception {
        Object power = service("power", "android.os.IPowerManager$Stub");
        return (boolean) power.getClass().getMethod("isInteractive").invoke(power);
    }

    private void input(String[] gesture) throws Exception {
        String verb = gesture[0];
        if (verb.equals("keyevent") || verb.equals("keycombination")) {
            keys(Arrays.copyOfRange(gesture, 1, gesture.length));
            return;
        }
        // After "|": the control the PC judged, whose action stands for the touch (left, top, right, bottom, class, id).
        int end = Arrays.asList(gesture).indexOf("|");
        String[] judged = end < 0 ? null : Arrays.copyOfRange(gesture, end + 1, gesture.length);
        int[] at = new int[(end < 0 ? gesture.length : end) - 1];
        for (int i = 0; i < at.length; i++) {
            at[i] = Integer.parseInt(gesture[i + 1]);
        }
        boolean awake = awake();
        switch (verb) {
            case "tap":
                if (!awake) {
                    act(at[0], at[1], judged, ACTION_CLICK, "press");
                    return;
                }
                slide(at[0], at[1], at[0], at[1], 0, 1, 40, 0);
                return;
            case "swipe":
                if (at[0] == at[2] && at[1] == at[3]) {
                    if (!awake) {
                        act(at[0], at[1], judged, ACTION_LONG_CLICK, "long press");
                        return;
                    }
                    slide(at[0], at[1], at[0], at[1], 0, 1, at[4], 0);
                    return;
                }
                needAwake(awake, verb);
                slide(at[0], at[1], at[2], at[3], 0, Math.max(2, at[4] / 12), at[4], 0);
                return;
            case "scroll":
                if (!awake) {
                    needAwake(at.length < 5, verb);  // a fifth number: a page would jump over what is looked for, a finger does not
                    scroll(at[0], at[1], at[2], at[3]);
                    return;
                }
                // Stops where the finger stops: a hold, then a last move on the spot.
                try {
                    slide(at[0], at[1], at[2], at[3], 0, 12, 150, 60);
                } catch (Refused e) {
                    // The page was drawn anew under the finger (the size of the texts just changed): Android drops the rest of it.
                    // A scroll presses nothing: told apart, the PC reads the screen again and goes on.
                    throw new Dropped();
                }
                return;
            case "draganddrop":
                needAwake(awake, "drag");
                slide(at[0], at[1], at[2], at[3], 700, 30, at[4] - 1000, 300);
                return;
            case "pinch":
                needAwake(awake, "zoom");
                pinch(at);
                return;
            default:
                throw new IllegalArgumentException("unknown gesture " + verb);
        }
    }

    private static void needAwake(boolean awake, String gesture) throws Asleep {
        if (!awake) {
            throw new Asleep(gesture);
        }
    }

    /** The elements at this point of the topmost window there, what is drawn in front first, the inner ones before what
     *  holds them: a bare layer over a button lets the finger through, as it does on a screen. */
    private List<AccessibilityNodeInfo> under(int x, int y) throws Exception {
        AccessibilityNodeInfo top = null;
        int layer = Integer.MIN_VALUE;
        for (Object window : windows()) {
            AccessibilityNodeInfo root = (AccessibilityNodeInfo) window.getClass().getMethod("getRoot").invoke(window);
            if (root != null && holds(root, x, y) && NexusQuery.number(window, "getLayer") > layer) {
                layer = NexusQuery.number(window, "getLayer");
                top = root;
            }
        }
        List<AccessibilityNodeInfo> found = new ArrayList<>();
        if (top != null) {
            collect(top, x, y, found);
        }
        return found;
    }

    private static void collect(AccessibilityNodeInfo node, int x, int y, List<AccessibilityNodeInfo> found) {
        List<AccessibilityNodeInfo> children = new ArrayList<>();
        for (int i = node.getChildCount() - 1; i >= 0; i--) {
            AccessibilityNodeInfo child = node.getChild(i);
            if (child != null && child.isVisibleToUser() && holds(child, x, y)) {
                children.add(child);
            }
        }
        children.sort((a, b) -> Integer.compare(b.getDrawingOrder(), a.getDrawingOrder()));
        for (AccessibilityNodeInfo child : children) {
            collect(child, x, y, found);
        }
        found.add(node);
    }

    private static boolean holds(AccessibilityNodeInfo node, int x, int y) {
        Rect box = new Rect();
        node.getBoundsInScreen(box);
        return x >= box.left && x < box.right && y >= box.top && y < box.bottom;
    }

    /** The accessibility action of the very control the PC judged, and of no other one at that point: a layer in front, which a
     *  finger would meet first, was judged harmless for what it is. */
    private void act(int x, int y, String[] judged, int action, String gesture) throws Exception {
        for (AccessibilityNodeInfo node : judged == null ? new ArrayList<AccessibilityNodeInfo>() : under(x, y)) {
            if (!same(node, judged)) {
                continue;
            }
            boolean field = action == ACTION_CLICK && node.isEditable();
            if (!field && !(action == ACTION_CLICK ? node.isClickable() : node.isLongClickable())) {
                continue;
            }
            // A field pressed by a finger takes the focus; the action alone does not give it.
            boolean focused = field && (node.isFocused() || node.performAction(ACTION_FOCUS, null));
            if (node.performAction(action, null) || focused) {
                return;
            }
            // Refused, or not answered in time and done later: a touch sent after it could press twice.
            throw new IllegalStateException("the app did not confirm the " + gesture + ", which may have acted");
        }
        throw new Asleep(gesture);
    }

    private static boolean same(AccessibilityNodeInfo node, String[] judged) {
        Rect box = new Rect();
        node.getBoundsInScreen(box);
        return box.intersect(new Rect(0, 0, WIDTH, HEIGHT)) && String.valueOf(box.left).equals(judged[0])
                && String.valueOf(box.top).equals(judged[1]) && String.valueOf(box.right).equals(judged[2])
                && String.valueOf(box.bottom).equals(judged[3]) && String.valueOf(node.getClassName()).equals(judged[4])
                && (node.getViewIdResourceName() == null ? "" : node.getViewIdResourceName()).equals(judged[5]);
    }

    /** A finger from the first point to the second moves what the innermost list there shows, one page at most. */
    private void scroll(int x1, int y1, int x2, int y2) throws Exception {
        boolean vertical = Math.abs(y2 - y1) >= Math.abs(x2 - x1);
        boolean forward = vertical ? y2 < y1 : x2 < x1;
        int precise = vertical ? forward ? SCROLL_DOWN : SCROLL_UP : forward ? SCROLL_RIGHT : SCROLL_LEFT;
        boolean list = false;
        for (AccessibilityNodeInfo node : under((x1 + x2) / 2, (y1 + y2) / 2)) {
            if (!node.isScrollable()) {
                continue;
            }
            Set<Integer> known = new HashSet<>();
            for (AccessibilityNodeInfo.AccessibilityAction action : node.getActionList()) {
                known.add(action.getId());
            }
            boolean sideways = known.contains(SCROLL_LEFT) || known.contains(SCROLL_RIGHT);
            boolean upright = known.contains(SCROLL_UP) || known.contains(SCROLL_DOWN);
            if (sideways != upright && upright != vertical) {
                continue;  // a carousel across the way
            }
            list = true;
            int plain = forward ? ACTION_SCROLL_FORWARD : ACTION_SCROLL_BACKWARD;
            long asked = System.currentTimeMillis();
            if (node.performAction(known.contains(precise) ? precise : plain, null)) {
                SystemClock.sleep(250);  // it slides on by itself
                return;
            }
            if (System.currentTimeMillis() - asked > ANSWER_MS) {
                throw new IllegalStateException("the app did not confirm the scroll, which may still come");
            }
        }
        if (!list) {
            throw new Asleep("scroll");
        }
        // A list at its end does not move: nothing to do, as under a finger.
    }

    private void slide(int x1, int y1, int x2, int y2, int before, int steps, int duration, int hold) throws Exception {
        long down = SystemClock.uptimeMillis();
        touch(DOWN, down, ASYNC, new float[][] {{x1, y1}});
        boolean lifted = false;
        try {
            SystemClock.sleep(before);
            for (int i = 1; i <= steps; i++) {
                SystemClock.sleep(Math.max(1, duration / steps));
                if (x1 != x2 || y1 != y2) {
                    touch(MOVE, down, ASYNC, new float[][] {{x1 + (float) (x2 - x1) * i / steps,
                            y1 + (float) (y2 - y1) * i / steps}});
                }
            }
            if (hold > 0) {
                SystemClock.sleep(hold);
                touch(MOVE, down, ASYNC, new float[][] {{x2, y2}});
            }
            touch(UP, down, WAIT_FOR_FINISH, new float[][] {{x2, y2}});
            lifted = true;
        } finally {
            if (!lifted) {
                touch(CANCEL, down, ASYNC, new float[][] {{x2, y2}});
            }
        }
    }

    /** Two fingers around a centre: x, y, gap at the start, gap at the end, 1 when they lie side by side. */
    private void pinch(int[] at) throws Exception {
        long down = SystemClock.uptimeMillis();
        float[][] both = fingers(at, at[2]);
        touch(DOWN, down, ASYNC, new float[][] {both[0]});
        touch(POINTER_DOWN | 1 << 8, down, ASYNC, both);
        for (int i = 1; i <= 25; i++) {
            SystemClock.sleep(12);
            both = fingers(at, at[2] + (at[3] - at[2]) * i / 25);
            touch(MOVE, down, ASYNC, both);
        }
        touch(POINTER_UP | 1 << 8, down, ASYNC, both);
        touch(UP, down, WAIT_FOR_FINISH, new float[][] {both[0]});
    }

    private static float[][] fingers(int[] at, int gap) {
        float half = gap / 2f;
        return at[4] == 1 ? new float[][] {{at[0] - half, at[1]}, {at[0] + half, at[1]}}
                : new float[][] {{at[0], at[1] - half}, {at[0], at[1] + half}};
    }

    private void touch(int action, long down, int mode, float[][] points) throws Exception {
        MotionEvent.PointerProperties[] names = new MotionEvent.PointerProperties[points.length];
        MotionEvent.PointerCoords[] places = new MotionEvent.PointerCoords[points.length];
        for (int i = 0; i < points.length; i++) {
            names[i] = new MotionEvent.PointerProperties();
            names[i].id = i;
            names[i].toolType = 1;  // finger
            places[i] = new MotionEvent.PointerCoords();
            places[i].x = points[i][0];
            places[i].y = points[i][1];
            places[i].pressure = action == UP ? 0 : 1;
            places[i].size = 1;
        }
        inject(MotionEvent.obtain(down, SystemClock.uptimeMillis(), action, points.length, names, places, 0, 0, 1, 1, 0, 0,
                TOUCHSCREEN, 0), mode);
    }

    private void keys(String[] names) throws Exception {
        int[] codes = new int[names.length];
        int meta = 0;
        for (int i = 0; i < names.length; i++) {
            codes[i] = names[i].matches("\\d+") ? Integer.parseInt(names[i]) : KeyEvent.keyCodeFromString(names[i]);
            if (codes[i] == 0) {
                throw new IllegalArgumentException("unknown key " + names[i]);
            }
        }
        long now = SystemClock.uptimeMillis();
        for (int code : codes) {
            meta |= code == 113 ? 0x3000 : code == 59 ? 0x41 : code == 57 ? 0x12 : 0;  // ctrl, shift, alt (left)
            inject(new KeyEvent(now, SystemClock.uptimeMillis(), DOWN, code, 0, meta, -1, 0, 0, KEYBOARD), ASYNC);
        }
        for (int i = codes.length - 1; i >= 0; i--) {
            inject(new KeyEvent(now, SystemClock.uptimeMillis(), UP, codes[i], 0, meta, -1, 0, 0, KEYBOARD),
                    i == 0 ? WAIT_FOR_FINISH : ASYNC);
        }
    }

    private static final class Dropped extends Exception {
    }

    private static final class Refused extends IllegalStateException {
        Refused() {
            super("Android refused the gesture");
        }
    }

    private void inject(InputEvent event, int mode) throws Exception {
        InputEvent.class.getMethod("setDisplayId", int.class).invoke(event, id);
        Class<?> type;
        try {
            type = Class.forName("android.hardware.input.InputManagerGlobal");  // Android 14
        } catch (ClassNotFoundException e) {
            type = Class.forName("android.hardware.input.InputManager");
        }
        Object manager = type.getMethod("getInstance").invoke(null);
        if (!(boolean) type.getMethod("injectInputEvent", InputEvent.class, int.class).invoke(manager, event, mode)) {
            throw new Refused();
        }
    }
}
