// Read server kept alive on the phone: each `content query` started by adb shell boots its own Java VM
// (about 1 s); here a single VM, started by app_process under the shell identity (like the scrcpy
// server), runs the queries in parallel by the same path as the `content` command (provider obtained from the
// ActivityManager, query call) and serializes the rows of the cursor itself: no text of an SMS can pass for
// a row ("Row: 1 ..." in a message). Nothing to install, no permission beyond those of adb.
//
// Start: CLASSPATH=<this dex> app_process / NexusQuery <socket> <seconds of inactivity> <token>
// Reached through adb forward tcp:0 localabstract:<socket>. The socket carries the random token drawn by the PC at
// each start (unpredictable name) and the server sends it back at the head of every answer: the PC refuses any other.
// Safeguards: only connections of the shell user (adbd) or root are served (identity given by the kernel,
// SO_PEERCRED: an app of the phone cannot have it); content providers are only read (`query`), the only writes are the
// clipboard (`clip`) and the text of a field (`type`); stops after the period of inactivity.
//
// Clipboard (`clip get`, `clip set <text>`): set under the shell identity with the extra that SystemUI recognizes for
// this source (SUPPRESS_CLIPBOARD_OVERLAY): no floating preview (Android 13+) nor "Copied" toast (One UI) when the PC
// pastes a text then gives the former one back. The paste gesture stays with the PC (KEYCODE_PASTE), like the others.
//
// Screen reader (`screen` request): a single UiAutomation connection, opened at the first read and kept
// (`uiautomator dump` opens one per command, then waits for a second of calm; screencap comes on top). Android
// accepts only one UiAutomation client at a time: this server is unique per phone (same token, same takeover by the
// other processes), it gives the connection up on request (`release`, before any fallback to `uiautomator dump`) and by
// itself after UI_IDLE_MS without a screen read, to leave room for other tools. Read only: no gesture, no global
// action, no typing; the user's accessibility services are not suspended
// (FLAG_DONT_SUPPRESS_ACCESSIBILITY_SERVICES). While it is open, the toasts announced by Android are kept
// (the last TOAST_KEEP, for TOAST_KEEP_MS at most): `toasts [--after n]` gives those that came after number n.
//
// Hidden screen (`hidden` requests, HiddenScreen.java): a display of its own that nobody sees, where an app runs while the
// user keeps the phone. The only requests that act on the phone beyond the clipboard and a field, and only there.
//
// Protocol (4-byte integers, big-endian; texts in UTF-8 preceded by their length, -1 for NULL):
//   PC → phone: "NXQ2", number of requests, then for each: number of arguments, arguments
//   phone → PC: "NXQ2", token, then for each request in order:
//     0, number of columns, column names, number of rows, values (row by row)   successful read
//     1, message                                                                error
//     2, size, bytes                                                            screen read
//   `clip get` gives the column text (no row: empty or not text); `toasts` the columns seq, package, text,
//   age_ms (age in milliseconds by the phone's clock).
//   `clip keep` gives text, sensitive (1: marked so by the app that copied it, Android 13+), plain (1: plain text
//   only), linked (1: image or file lent by its app, which Android does not let anyone put back) and keeps the content
//   here; `clip restore <text>` puts it back with its formatting, the text being used only if nothing is kept, and says
//   when Android refused it.
//   `type <package> <expected content> <text>`: writes in the field that has the focus (see type).
//   `apps`: package, label (name under the icon, in the phone's language) (empty without an icon), launcher (1: has an
//   icon) and activity (the one the icon opens); one row per icon, one per package without an icon.
//   Screen read (screen [--image none|full]), in the bytes:
//     state (output of STATUS_SH), rotation, width, height of display 0,
//     tree: 0, number of nodes, then per node (document order of `uiautomator dump`) text, resource-id, class,
//             package, content-desc, state (stateDescription, else position of a slider), flags (bits in the order of walk), visible bounds x1 y1 x2 y2, depth
//             (0 for the root), drawing order among its siblings (getDrawingOrder); or 1, message
//     image: 0, width and height of the capture, size, bytes (PNG); 1, message; 2 (not requested); 3 (the screen
//             changed during every try: no image, the areas to mask could be out of date)
//     toasts: their number, then for each seq, package, text, age_ms (like `toasts`)
//     over: number of nodes, then the nodes (same format) of what lies over the active window without being it:
//             popup windows of the app, notification banners, windows of other apps

import android.accessibilityservice.AccessibilityServiceInfo;
import android.app.Notification;
import android.app.UiAutomation;
import android.content.ClipData;
import android.graphics.Bitmap;
import android.graphics.Point;
import android.graphics.Rect;
import android.net.LocalServerSocket;
import android.net.LocalSocket;
import android.net.LocalSocketAddress;
import android.os.Bundle;
import android.os.HandlerThread;
import android.os.Looper;
import android.os.ParcelFileDescriptor;
import android.os.PersistableBundle;
import android.view.Display;
import android.view.accessibility.AccessibilityEvent;
import android.view.accessibility.AccessibilityNodeInfo;

import java.io.BufferedReader;
import java.io.ByteArrayOutputStream;
import java.io.DataInputStream;
import java.io.DataOutputStream;
import java.io.FileDescriptor;
import java.io.IOException;
import java.io.InputStream;
import java.io.InputStreamReader;
import java.lang.reflect.Constructor;
import java.lang.reflect.InvocationTargetException;
import java.lang.reflect.Method;
import java.nio.ByteBuffer;
import java.nio.charset.StandardCharsets;
import java.util.ArrayDeque;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.List;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.Future;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.TimeoutException;
import java.util.zip.Adler32;
import java.util.zip.CRC32;
import java.util.zip.Deflater;

public final class NexusQuery {
    private static final byte[] MAGIC = "NXQ2".getBytes(StandardCharsets.US_ASCII);
    private static final int MAX_QUERIES = 512;
    private static final int MAX_ARGS = 128;
    private static final int MAX_ARG_BYTES = 256 * 1024;  // clipboard text included
    private static final long QUERY_WAIT_MS = 8_000;  // below the PC's 10 s: a frozen provider gives an error, not a cut
    private static final int GIVE_BACK_MS = 6_000;
    private static final int SHELL_UID = 2000;
    private static final int USER_SYSTEM = 0;

    private static volatile long lastUse = System.currentTimeMillis();

    // Screen reader.
    private static final long UI_IDLE_MS = 45_000;  // without a screen read: UiAutomation given back to other tools
    private static final int IMAGE_TRIES = 3;  // screen moving during the capture: another try, then no image
    private static final long STATUS_WAIT_MS = 3_000;
    private static final long WINDOWS_WAIT_MS = 1_000;
    private static final int MAX_NODES = 20_000;
    private static final int FLAG_DONT_SUPPRESS_ACCESSIBILITY_SERVICES = 1;  // UiAutomation
    private static final int FLAG_RETRIEVE_INTERACTIVE_WINDOWS = 0x40;  // AccessibilityServiceInfo: getWindows()
    private static final int FLAG_INCLUDE_NOT_IMPORTANT_VIEWS = 2;  // AccessibilityServiceInfo, like dump (not compressed)
    // State read in the same exchange: the command below, then the fold posture. Fixed text: the request puts nothing in
    // it. The InsetsSource line of the keyboard (type=ime, ITYPE_IME before Android 14) says whether it is shown and which
    // area it covers: it is not in the tree (another window).
    static final String STATE_SH = "dumpsys power | grep -E 'mWakefulness=|lastUserActivityTime='; { dumpsys window displays | sed '/Display: mDisplayId=[1-9]/,/Display: mDisplayId=0/{/mDisplayId=0/!d;}'; dumpsys window "
            + "policy; } | grep -E 'mCurrentFocus=|mFocusedApp=|isKeyguardShowing=|mShowingLockscreen=|"
            + "KeyguardShowing=|mIsShowing=|InsetsSource .*type=(ITYPE_IME|ime) '; true";
    static final String POSTURE_MARK = "@@NEXUS-POSTURE@@";
    private static final String STATUS_SH = STATE_SH + "; echo " + POSTURE_MARK
            + "; dumpsys device_state | grep mCommittedState=; true";
    static final Object SCREEN_LOCK = new Object();
    private static HandlerThread uiThread;
    private static volatile UiAutomation automation;
    static volatile long lastScreen;

    // Toasts seen by the UiAutomation connection: number, time, package, text.
    private static final int TOAST_KEEP = 32;
    private static final long TOAST_KEEP_MS = 120_000;
    private static final ArrayDeque<Object[]> TOASTS = new ArrayDeque<>();
    private static long toastSeq;

    // Clipboard (IClipboard, like the scrcpy server); extra read by SystemUI for a shell source.
    private static final String SUPPRESS_OVERLAY = "com.android.systemui.SUPPRESS_CLIPBOARD_OVERLAY";
    private static Object clipboard;

    // Hidden APIs, resolved once at start (same calls as com.android.commands.content.Content).
    private static Object activityManager;
    private static Method getProvider;
    private static Method removeProvider;
    private static boolean removeAsUser;
    private static Method providerQuery;
    private static int queryShape; // 31+: AttributionSource; 30: package + attribution; 26-29: package
    private static Object attribution;
    private static String callingPackage;
    private static Method uriParse;
    private static Method sqlBundle;
    private static Constructor<?> binder;
    private static Method columnNames, moveToNext, getType, getString, getLong, getDouble, close;

    public static void main(String[] args) throws Exception {
        String name = args[0];
        long idleMs = Long.parseLong(args[1]) * 1000L;
        byte[] token = args[2].getBytes(StandardCharsets.UTF_8);
        if (token.length < 32 || !name.endsWith(args[2])) {
            throw new IllegalArgumentException("jeton absent ou trop court");
        }
        prepare();
        try {
            Looper.prepareMainLooper();  // expected by UiAutomation's accessibility client (like uiautomator)
        } catch (Throwable e) {
            // already prepared
        }
        // Name already taken: someone else holds it. Exception, exit: the PC starts again with a new token.
        LocalServerSocket server = new LocalServerSocket(name);
        ExecutorService pool = Executors.newFixedThreadPool(8);

        Thread watchdog = new Thread(() -> {
            while (true) {
                try {
                    Thread.sleep(5000);
                } catch (InterruptedException e) {
                    return;
                }
                HiddenScreen.closeIdle();
                if (System.currentTimeMillis() - lastUse > idleMs && !HiddenScreen.anyOpen()) {
                    System.exit(0);
                }
                if (automation != null && System.currentTimeMillis() - lastScreen > UI_IDLE_MS) {
                    release();
                }
            }
        });
        watchdog.setDaemon(true);
        watchdog.start();

        while (true) {
            LocalSocket client = server.accept();
            lastUse = System.currentTimeMillis();
            Thread handler = new Thread(() -> serve(client, token, pool));
            handler.setDaemon(true);
            handler.start();
        }
    }

    private static void prepare() throws Exception {
        activityManager = Class.forName("android.app.ActivityManager").getMethod("getService").invoke(null);
        Class<?> binderClass = Class.forName("android.os.IBinder");
        for (Method m : activityManager.getClass().getMethods()) {
            Class<?>[] p = m.getParameterTypes();
            if (m.getName().equals("getContentProviderExternal") && p.length == 4 && p[0] == String.class
                    && p[1] == int.class && p[2] == binderClass && p[3] == String.class) {
                getProvider = m;
            } else if (m.getName().equals("removeContentProviderExternalAsUser") && p.length == 3) {
                removeProvider = m;
                removeAsUser = true;
            } else if (m.getName().equals("removeContentProviderExternal") && p.length == 2 && removeProvider == null) {
                removeProvider = m;
            }
        }
        if (getProvider == null) {
            throw new NoSuchMethodException("getContentProviderExternal");
        }
        int uid = (int) Class.forName("android.os.Process").getMethod("myUid").invoke(null);
        callingPackage = uid == 0 ? "root" : uid == SHELL_UID ? "com.android.shell" : null;
        Class<?> uriClass = Class.forName("android.net.Uri");
        Class<?> bundleClass = Class.forName("android.os.Bundle");
        for (Method m : Class.forName("android.content.IContentProvider").getMethods()) {
            Class<?>[] p = m.getParameterTypes();
            if (!m.getName().equals("query")) {
                continue;
            }
            if (p.length == 5 && p[0].getName().equals("android.content.AttributionSource") && p[1] == uriClass
                    && p[3] == bundleClass) {
                providerQuery = m;
                queryShape = 31;
                attribution = attributionSource(p[0], uid);
            } else if (p.length == 6 && p[0] == String.class && p[1] == String.class && p[2] == uriClass
                    && providerQuery == null) {
                providerQuery = m;
                queryShape = 30;
            } else if (p.length == 5 && p[0] == String.class && p[1] == uriClass && providerQuery == null) {
                providerQuery = m;
                queryShape = 26;
            }
        }
        if (providerQuery == null) {
            throw new NoSuchMethodException("IContentProvider.query");
        }
        uriParse = uriClass.getMethod("parse", String.class);
        sqlBundle = Class.forName("android.content.ContentResolver").getMethod(
                "createSqlQueryBundle", String.class, String[].class, String.class);
        binder = Class.forName("android.os.Binder").getConstructor();
        Class<?> cursor = Class.forName("android.database.Cursor");
        columnNames = cursor.getMethod("getColumnNames");
        moveToNext = cursor.getMethod("moveToNext");
        getType = cursor.getMethod("getType", int.class);
        getString = cursor.getMethod("getString", int.class);
        getLong = cursor.getMethod("getLong", int.class);
        getDouble = cursor.getMethod("getDouble", int.class);
        close = cursor.getMethod("close");
    }

    private static Object attributionSource(Class<?> type, int uid) throws Exception {
        try {
            return type.getConstructor(int.class, String.class, String.class).newInstance(uid, callingPackage, null);
        } catch (NoSuchMethodException e) {
            Class<?> builder = Class.forName("android.content.AttributionSource$Builder");
            Object b = builder.getConstructor(int.class).newInstance(uid);
            builder.getMethod("setPackageName", String.class).invoke(b, callingPackage);
            return builder.getMethod("build").invoke(b);
        }
    }

    private static void serve(LocalSocket client, byte[] token, ExecutorService pool) {
        try (LocalSocket socket = client) {
            int uid = socket.getPeerCredentials().getUid();
            if (uid != SHELL_UID && uid != 0) {
                return;
            }
            DataInputStream in = new DataInputStream(socket.getInputStream());
            byte[] magic = new byte[4];
            in.readFully(magic);
            if (!Arrays.equals(magic, MAGIC)) {
                return;
            }
            int count = in.readInt();
            if (count < 0 || count > MAX_QUERIES) {
                return;
            }
            List<String[]> queries = new ArrayList<>();
            for (int i = 0; i < count; i++) {
                int argc = in.readInt();
                if (argc < 1 || argc > MAX_ARGS) {
                    return;
                }
                String[] argv = new String[argc];
                for (int j = 0; j < argc; j++) {
                    int size = in.readInt();
                    if (size < 0 || size > MAX_ARG_BYTES) {
                        return;
                    }
                    byte[] data = new byte[size];
                    in.readFully(data);
                    argv[j] = new String(data, StandardCharsets.UTF_8);
                }
                queries.add(argv);
            }
            List<Future<byte[]>> results = new ArrayList<>();
            for (String[] argv : queries) {
                results.add(pool.submit(() -> run(argv)));
            }
            DataOutputStream out = new DataOutputStream(socket.getOutputStream());
            out.write(MAGIC);
            out.writeInt(token.length);
            out.write(token);
            // Frozen provider: the read gives an error after QUERY_WAIT_MS (all the reads of the batch included)
            // and its task is cancelled, instead of blocking a thread of the pool forever.
            long deadline = System.currentTimeMillis() + QUERY_WAIT_MS;
            for (Future<byte[]> result : results) {
                byte[] answer;
                try {
                    answer = result.get(Math.max(1, deadline - System.currentTimeMillis()), TimeUnit.MILLISECONDS);
                } catch (TimeoutException e) {
                    result.cancel(true);
                    answer = failure("Error: no answer from the provider after " + QUERY_WAIT_MS / 1000 + " s");
                }
                out.write(answer);
            }
            out.flush();
            lastUse = System.currentTimeMillis();
        } catch (Exception e) {
            // client gone or malformed request: connection closed, the server goes on
        }
    }

    private static void text(DataOutputStream out, String value) throws IOException {
        if (value == null) {
            out.writeInt(-1);
            return;
        }
        byte[] data = value.getBytes(StandardCharsets.UTF_8);
        out.writeInt(data.length);
        out.write(data);
    }

    static byte[] failure(String message) {
        ByteArrayOutputStream buffer = new ByteArrayOutputStream();
        try (DataOutputStream out = new DataOutputStream(buffer)) {
            out.writeInt(1);
            text(out, message);
        } catch (IOException e) {
            // in-memory buffer: does not happen
        }
        return buffer.toByteArray();
    }

    /** A read, arguments of the `content` command: query --uri U [--projection a:b] [--where W] [--sort S]. */
    private static byte[] run(String[] argv) {
        if ("screen".equals(argv[0])) {
            return screen(argv);
        }
        if ("hidden".equals(argv[0]) && argv.length >= 3) {
            return HiddenScreen.run(argv);
        }
        if ("release".equals(argv[0])) {
            release();
            return empty();
        }
        if ("toasts".equals(argv[0])) {
            return toasts(argv);
        }
        if ("clip".equals(argv[0])) {
            return clip(argv);
        }
        if ("apps".equals(argv[0])) {
            return apps();
        }
        if ("type".equals(argv[0]) && argv.length == 4) {
            return type(argv[1], argv[2], argv[3]);
        }
        if (!"query".equals(argv[0])) { // providers are read only: no insert, update, delete or call
            return failure("Error: only `query`, `screen`, `toasts`, `clip`, `apps`, `type`, `hidden` and `release` are served");
        }
        String uri = null, where = null, sort = null;
        String[] projection = null;
        for (int i = 1; i < argv.length; i += 2) {
            if (i + 1 >= argv.length) {
                return failure("Error: missing value for " + argv[i]);
            }
            switch (argv[i]) {
                case "--uri": uri = argv[i + 1]; break;
                case "--projection": projection = argv[i + 1].split(":"); break;
                case "--where": where = argv[i + 1]; break;
                case "--sort": sort = argv[i + 1]; break;
                default: return failure("Error: unsupported option " + argv[i]);
            }
        }
        if (uri == null) {
            return failure("Error: --uri required");
        }
        String authority = null;
        Object token = null;
        try {
            Object parsed = uriParse.invoke(null, uri);
            authority = (String) parsed.getClass().getMethod("getAuthority").invoke(parsed);
            token = binder.newInstance();
            Object holder = getProvider.invoke(activityManager, authority, USER_SYSTEM, token, "*cmd*");
            if (holder == null) {
                return failure("Error while accessing provider:" + authority + " (provider not found)");
            }
            Object provider = holder.getClass().getField("provider").get(holder);
            Object args = sqlBundle.invoke(null, where, null, sort);
            Object cursor;
            if (queryShape == 31) {
                cursor = providerQuery.invoke(provider, attribution, parsed, projection, args, null);
            } else if (queryShape == 30) {
                cursor = providerQuery.invoke(provider, callingPackage, null, parsed, projection, args, null);
            } else {
                cursor = providerQuery.invoke(provider, callingPackage, parsed, projection, args, null);
            }
            return rows(cursor);
        } catch (InvocationTargetException e) {
            return failure("Error while accessing provider:" + authority + " (" + e.getCause() + ")");
        } catch (Throwable e) {
            return failure("Error while accessing provider:" + authority + " (" + e + ")");
        } finally {
            if (token != null && authority != null && removeProvider != null) {
                try {
                    if (removeAsUser) {
                        removeProvider.invoke(activityManager, authority, token, USER_SYSTEM);
                    } else {
                        removeProvider.invoke(activityManager, authority, token);
                    }
                } catch (Throwable e) {
                    // provider already released
                }
            }
        }
    }

    /** Rows of the cursor, values written as `content` prints them (NULL, BLOB, numbers as text). */
    private static byte[] rows(Object cursor) throws Exception {
        ByteArrayOutputStream buffer = new ByteArrayOutputStream();
        DataOutputStream out = new DataOutputStream(buffer);
        out.writeInt(0);
        if (cursor == null) { // "No result found."
            out.writeInt(0);
            out.writeInt(0);
            return buffer.toByteArray();
        }
        try {
            String[] names = (String[]) columnNames.invoke(cursor);
            out.writeInt(names.length);
            for (String n : names) {
                text(out, n);
            }
            ByteArrayOutputStream body = new ByteArrayOutputStream();
            DataOutputStream values = new DataOutputStream(body);
            int count = 0;
            while ((boolean) moveToNext.invoke(cursor)) {
                for (int i = 0; i < names.length; i++) {
                    switch ((int) getType.invoke(cursor, i)) {
                        case 0: text(values, null); break; // FIELD_TYPE_NULL
                        case 1: text(values, String.valueOf((long) getLong.invoke(cursor, i))); break;
                        case 2: text(values, String.valueOf((double) getDouble.invoke(cursor, i))); break;
                        case 4: text(values, "BLOB"); break;
                        default: text(values, (String) getString.invoke(cursor, i)); break;
                    }
                }
                count++;
            }
            out.writeInt(count);
            body.writeTo(out);
            return buffer.toByteArray();
        } finally {
            close.invoke(cursor);
        }
    }

    static byte[] empty() {
        ByteArrayOutputStream buffer = new ByteArrayOutputStream();
        try (DataOutputStream out = new DataOutputStream(buffer)) {
            out.writeInt(0);
            out.writeInt(0);
            out.writeInt(0);
        } catch (IOException e) {
            // in-memory buffer: does not happen
        }
        return buffer.toByteArray();
    }

    // ---------------------------------------------------------------- screen reader

    static final int FOCUS_INPUT = 1, ACTION_SET_SELECTION = 0x20000, ACTION_SET_TEXT = 0x200000;

    /**
     * Writes in the empty field that has the focus, without the clipboard: only when the user has copied an image or a
     * file there, which nobody but its app can put back. The field must be the one the PC judged (same app, same
     * content), editable, and never a password; otherwise nothing is written and the error
     * says so.
     */
    private static byte[] type(String pkg, String before, String text) {
        synchronized (SCREEN_LOCK) {
            lastScreen = System.currentTimeMillis();
            try {
                return type(connect().findFocus(FOCUS_INPUT), pkg, before, text);
            } catch (Throwable e) {
                return failure("unknown: type (" + e + ")");
            }
        }
    }

    static byte[] type(AccessibilityNodeInfo field, String pkg, String before, String text) {
        if (field == null || !field.isEditable() && !field.isPassword()) {
            return failure("unsupported: no field here to write in");  // web page: the PC pastes
        }
        CharSequence shown = field.getText();
        String now = hint(field) || shown == null ? "" : shown.toString();
        if (field.isPassword() || !pkg.equals(String.valueOf(field.getPackageName()))
                || !xmlSafe(now).equals(before)) {
            return failure("changed: another field has the focus, or its content changed");
        }
        // The content is replaced as a whole: never when it could carry formatting, mentions or a continuation that
        // accessibility does not tell, nor when nothing tells the hint from the content (Android 7).
        if (!now.isEmpty()) {
            return failure("unsupported: the field already holds something");
        }
        if (shown != null && shown.length() > 0 && !hint(field)) {
            return failure("unsupported: the field already holds something");
        }
        Bundle whole = new Bundle();
        whole.putCharSequence("ACTION_ARGUMENT_SET_TEXT_CHARSEQUENCE", text);
        long asked = System.currentTimeMillis();
        if (!field.performAction(ACTION_SET_TEXT, whole)) {
            // Immediate refusal by a field still empty: nothing is written. An app that did not answer in time
            // may still write it: the effect is unknown, the PC does not start again.
            boolean prompt = System.currentTimeMillis() - asked < 1500 && field.refresh()
                    && (hint(field) || field.getText() == null || field.getText().length() == 0);
            return failure(prompt ? "unsupported: the field takes no text this way" : "unknown: the app did not answer in time");
        }
        Bundle cursor = new Bundle();
        cursor.putInt("ACTION_ARGUMENT_SELECTION_START_INT", text.length());
        cursor.putInt("ACTION_ARGUMENT_SELECTION_END_INT", text.length());
        field.performAction(ACTION_SET_SELECTION, cursor);
        return empty();
    }

    private static boolean hint(AccessibilityNodeInfo node) {
        try {
            return (boolean) AccessibilityNodeInfo.class.getMethod("isShowingHintText").invoke(node);
        } catch (ReflectiveOperationException e) {
            return false;  // Android 7.x has no hint-state API.
        }
    }

    /** All the text of the focused field is selected: the only effect of ctrl+a, which no other value shows. */
    private static boolean allSelected(AccessibilityNodeInfo node) {
        CharSequence text = node.isFocused() && node.isEditable() ? node.getText() : null;
        return text != null && text.length() > 0
                && Math.min(node.getTextSelectionStart(), node.getTextSelectionEnd()) == 0
                && Math.max(node.getTextSelectionStart(), node.getTextSelectionEnd()) == text.length();
    }

    /** UiAutomation connection kept; opened here when needed (like UiAutomationShellWrapper of `uiautomator`). */
    /** What was read of the pages before: one that slid or grew in keeps the places it had on the way, and a press lands beside. */
    static void forget() throws Exception {
        UiAutomation link = connect();
        try {
            UiAutomation.class.getMethod("clearCache").invoke(link);  // Android 14
            return;
        } catch (NoSuchMethodException e) {
            // older: straight to the client behind it
        }
        try {
            Class<?> client = Class.forName("android.view.accessibility.AccessibilityInteractionClient");
            Object cached = client.getMethod("getInstance").invoke(null);
            try {
                client.getMethod("clearCache", int.class).invoke(cached, UiAutomation.class.getMethod("getConnectionId").invoke(link));
            } catch (NoSuchMethodException e) {
                client.getMethod("clearCache").invoke(cached);
            }
        } catch (ReflectiveOperationException | LinkageError e) {
            // read as Android keeps it
        }
    }

    static UiAutomation connect() throws Exception {
        if (automation != null) {
            return automation;
        }
        if (uiThread == null) {
            uiThread = new HandlerThread("NexusScreen");
            uiThread.setDaemon(true);
            uiThread.start();
        }
        try {
            automation = open();
        } catch (IllegalStateException e) {
            // Another copy of this server still holds it: the engine has just been updated, or the link dropped and
            // the PC lost its own. It is of no use to anyone any more; another tool is never stopped.
            if (!stopOthers()) {
                throw e;
            }
            automation = open();
        }
        return automation;
    }

    /** Stops the other copies of this server; false if there were none. */
    private static boolean stopOthers() {
        try {
            int self = (int) Class.forName("android.os.Process").getMethod("myPid").invoke(null);
            giveBack(self);
            Process stop = new ProcessBuilder("sh", "-c", "n=1; for p in $(pgrep -f '[N]exusQuery nexus-query-'); do "
                    + "[ $p = " + self + " ] || { kill $p && n=0; }; done; [ $n = 0 ] && sleep 0.2; exit $n").start();
            return stop.waitFor() == 0;
        } catch (Exception e) {
            return false;
        }
    }

    /** Asks the other copies to give the apps of their hidden screens back first: killed with them, Android closes those apps. A copy
     *  too old to know the request answers so at once. */
    private static void giveBack(int self) throws Exception {
        Process list = new ProcessBuilder("pgrep", "-af", "[N]exusQuery nexus-query-").start();
        try (BufferedReader in = new BufferedReader(new InputStreamReader(list.getInputStream(), StandardCharsets.UTF_8))) {
            for (String line; (line = in.readLine()) != null; ) {
                String[] words = line.trim().split("\\s+");
                int name = Arrays.asList(words).indexOf("NexusQuery") + 1;
                if (name == 0 || name >= words.length || words[0].equals(String.valueOf(self))) {
                    continue;
                }
                try (LocalSocket other = new LocalSocket()) {
                    other.connect(new LocalSocketAddress(words[name]));
                    other.setSoTimeout(GIVE_BACK_MS);
                    DataOutputStream out = new DataOutputStream(other.getOutputStream());
                    out.write(MAGIC);
                    out.writeInt(1);
                    out.writeInt(3);
                    for (String word : new String[] {"hidden", "closeall", "-"}) {
                        text(out, word);
                    }
                    out.flush();
                    while (other.getInputStream().read() >= 0) {
                        // until it has answered
                    }
                } catch (IOException e) {
                    // ended meanwhile, or silent: stopped below all the same
                }
            }
        }
    }

    private static UiAutomation open() throws Exception {
        Object connection = Class.forName("android.app.UiAutomationConnection").getConstructor().newInstance();
        UiAutomation ua = UiAutomation.class.getConstructor(Looper.class,
                Class.forName("android.app.IUiAutomationConnection")).newInstance(uiThread.getLooper(), connection);
        try {
            UiAutomation.class.getMethod("connect", int.class).invoke(ua, FLAG_DONT_SUPPRESS_ACCESSIBILITY_SERVICES);
        } catch (InvocationTargetException e) {
            // Already taken (another tool: Appium, uiautomator2, a running `uiautomator dump`): Android's message.
            throw new IllegalStateException(String.valueOf(e.getCause()));
        }
        ua.setOnAccessibilityEventListener(NexusQuery::observe);
        AccessibilityServiceInfo info = ua.getServiceInfo();
        if (info != null) {
            info.flags |= FLAG_INCLUDE_NOT_IMPORTANT_VIEWS | FLAG_RETRIEVE_INTERACTIVE_WINDOWS;
            ua.setServiceInfo(info);
        }
        // Android gives the windows only a moment after the connection: read at once, the screen looks empty.
        for (long end = System.currentTimeMillis() + WINDOWS_WAIT_MS; System.currentTimeMillis() < end; Thread.sleep(20)) {
            if (ua.getRootInActiveWindow() != null
                    && !((List<?>) UiAutomation.class.getMethod("getWindows").invoke(ua)).isEmpty()) {
                break;
            }
        }
        return ua;
    }

    /** Gives the UiAutomation connection up (before a `uiautomator dump`, or after UI_IDLE_MS without a screen read). */
    private static void release() {
        synchronized (SCREEN_LOCK) {
            if (automation == null) {
                return;
            }
            try {
                UiAutomation.class.getMethod("disconnect").invoke(automation);
            } catch (Throwable e) {
                // already broken
            }
            automation = null;
        }
    }

    /** Listener on the accessibility thread: an error here would stop the server, so it only loses this toast. */
    private static void observe(AccessibilityEvent event) {
        try {
            keepToast(event);
        } catch (Throwable e) {
            // unreadable event: ignored
        }
    }

    /** An announced toast (TYPE_NOTIFICATION_STATE_CHANGED without a Notification attached), kept for `toasts`. */
    private static void keepToast(AccessibilityEvent event) {
        if (event.getEventType() != AccessibilityEvent.TYPE_NOTIFICATION_STATE_CHANGED
                || event.getParcelableData() instanceof Notification) {
            return;
        }
        StringBuilder text = new StringBuilder();
        for (CharSequence part : event.getText()) {
            if (part != null && part.length() > 0) {
                text.append(text.length() > 0 ? " " : "").append(part);
            }
        }
        if (text.length() == 0) {
            return;
        }
        CharSequence pkg = event.getPackageName();
        synchronized (TOASTS) {
            TOASTS.addLast(new Object[] {++toastSeq, System.currentTimeMillis(), pkg == null ? "" : pkg.toString(),
                    text.toString()});
            while (TOASTS.size() > TOAST_KEEP) {
                TOASTS.removeFirst();
            }
        }
    }

    /** Toasts that came after --after (all without it); opens the connection when needed to listen for the next ones. */
    private static byte[] toasts(String[] argv) {
        long after = 0;
        if (argv.length == 3 && "--after".equals(argv[1])) {
            try {
                after = Long.parseLong(argv[2]);
            } catch (NumberFormatException e) {
                return failure("Error: bad number for --after");
            }
        } else if (argv.length != 1) {
            return failure("Error: toasts [--after n]");
        }
        synchronized (SCREEN_LOCK) {
            try {
                connect();
            } catch (Throwable e) {
                return failure("Error: toasts unavailable (" + e + ")");
            }
            lastScreen = System.currentTimeMillis();
        }
        return table(new String[] {"seq", "package", "text", "age_ms"}, toastRows(after));
    }

    private static List<String[]> toastRows(long after) {
        List<String[]> rows = new ArrayList<>();
        long now = System.currentTimeMillis();
        synchronized (TOASTS) {
            TOASTS.removeIf(t -> now - (long) t[1] > TOAST_KEEP_MS);
            for (Object[] t : TOASTS) {
                if ((long) t[0] > after) {
                    rows.add(new String[] {String.valueOf(t[0]), (String) t[2], (String) t[3],
                            String.valueOf(now - (long) t[1])});
                }
            }
        }
        return rows;
    }

    static byte[] table(String[] names, List<String[]> rows) {
        ByteArrayOutputStream buffer = new ByteArrayOutputStream();
        try (DataOutputStream out = new DataOutputStream(buffer)) {
            out.writeInt(0);
            out.writeInt(names.length);
            for (String n : names) {
                text(out, n);
            }
            out.writeInt(rows.size());
            for (String[] row : rows) {
                for (String value : row) {
                    text(out, value);
                }
            }
        } catch (IOException e) {
            // in-memory buffer: does not happen
        }
        return buffer.toByteArray();
    }

    // ---------------------------------------------------------------- launcher apps

    private static Object packageManager, systemContext;

    /** The package manager with the resources of the apps (their displayed names): it takes a context, which
     *  scrcpy obtains the same way (the system's ActivityThread). Created once, on a thread that has its Looper. */
    static synchronized Object packages() throws Exception {
        if (packageManager == null) {
            packageManager = Class.forName("android.content.Context").getMethod("getPackageManager").invoke(context());
        }
        return packageManager;
    }

    static synchronized Object context() throws Exception {
        if (systemContext != null) {
            return systemContext;
        }
        Object[] found = {null};
        Throwable[] error = {null};
        Thread starter = new Thread(() -> {
            try {
                Looper.prepare();
                Class<?> type = Class.forName("android.app.ActivityThread");
                Object system = type.getMethod("systemMain").invoke(null);
                found[0] = type.getMethod("getSystemContext").invoke(system);
            } catch (Throwable e) {
                error[0] = e;
            }
        });
        starter.start();
        starter.join(QUERY_WAIT_MS);
        if (found[0] == null) {
            throw new IllegalStateException("system context unavailable (" + error[0] + ")");
        }
        systemContext = found[0];
        return systemContext;
    }

    private static byte[] apps() {
        try {
            Object manager = packages();
            Class<?> intentType = Class.forName("android.content.Intent");
            Object intent = intentType.getConstructor(String.class).newInstance("android.intent.action.MAIN");
            intentType.getMethod("addCategory", String.class).invoke(intent, "android.intent.category.LAUNCHER");
            Class<?> managerType = Class.forName("android.content.pm.PackageManager");
            Class<?> resolveType = Class.forName("android.content.pm.ResolveInfo");
            Method label = resolveType.getMethod("loadLabel", managerType);
            List<String[]> rows = new ArrayList<>();
            for (Object item : (List<?>) managerType.getMethod("queryIntentActivities", intentType, int.class)
                    .invoke(manager, intent, 0)) {
                Object activity = resolveType.getField("activityInfo").get(item);
                String name = (String) activity.getClass().getField("packageName").get(activity);
                rows.add(new String[] {name, String.valueOf(label.invoke(item, manager)), "1",
                        (String) activity.getClass().getField("name").get(activity)});
            }
            // The other packages (services, libraries) have no name under an icon: empty label, without the cost of
            // loading the resources of each one.
            for (Object item : (List<?>) managerType.getMethod("getInstalledPackages", int.class).invoke(manager, 0)) {
                String name = (String) item.getClass().getField("packageName").get(item);
                if (rows.stream().noneMatch(row -> row[0].equals(name))) {
                    rows.add(new String[] {name, "", "0", ""});
                }
            }
            return table(new String[] {"package", "label", "launcher", "activity"}, rows);
        } catch (InvocationTargetException e) {
            return failure("Error: apps (" + e.getCause() + ")");
        } catch (Throwable e) {
            return failure("Error: apps (" + e + ")");
        }
    }

    // ---------------------------------------------------------------- clipboard

    /** Whole content of the clipboard for the time of a paste: a copied image or file is not text. */
    private static volatile ClipData keptClip;

    /** ClipDescription.EXTRA_IS_SENSITIVE: set by password managers (Android 13+). */
    private static boolean sensitive(ClipData clip) {
        PersistableBundle extras = clip.getDescription().getExtras();
        return extras != null && extras.getBoolean("android.content.extra.IS_SENSITIVE");
    }

    /** At least one item is a file lent by its app (image, document): the shell cannot put it back. */
    private static boolean linked(ClipData clip) {
        for (int i = 0; i < clip.getItemCount(); i++) {
            if (clip.getItemAt(i).getUri() != null) {
                return true;
            }
        }
        return false;
    }

    private static boolean plain(ClipData clip) {
        return clip.getItemCount() == 1 && clip.getItemAt(0).getText() != null
                && clip.getItemAt(0).getHtmlText() == null && clip.getItemAt(0).getUri() == null
                && clip.getItemAt(0).getIntent() == null;
    }

    private static byte[] clip(String[] argv) {
        try {
            if (argv.length == 2 && ("get".equals(argv[1]) || "keep".equals(argv[1]))) {
                ClipData clip = (ClipData) clipboardCall("getPrimaryClip", null);
                CharSequence value = clip == null || clip.getItemCount() == 0 ? null : clip.getItemAt(0).getText();
                List<String[]> rows = new ArrayList<>();
                if ("get".equals(argv[1])) {
                    if (value != null) {
                        rows.add(new String[] {value.toString()});
                    }
                    return table(new String[] {"text"}, rows);
                }
                keptClip = clip;
                if (clip != null) {
                    rows.add(new String[] {value == null ? "" : value.toString(), sensitive(clip) ? "1" : "0",
                            plain(clip) ? "1" : "0", linked(clip) ? "1" : "0"});
                }
                return table(new String[] {"text", "sensitive", "plain", "linked"}, rows);
            }
            if (argv.length == 3 && ("set".equals(argv[1]) || "restore".equals(argv[1]))) {
                // `set` pastes a text while the kept content waits: only `restore` gives it back, then forgets it.
                boolean restore = "restore".equals(argv[1]);
                ClipData clip = restore ? keptClip : null;
                if (clip == null) {
                    clip = ClipData.newPlainText(null, argv[2]);
                }
                PersistableBundle extras = clip.getDescription().getExtras();
                if (extras == null) {
                    extras = new PersistableBundle();
                }
                extras.putBoolean(SUPPRESS_OVERLAY, true);
                clip.getDescription().setExtras(extras);
                clipboardCall("setPrimaryClip", clip);
                if (restore) {
                    keptClip = null;
                    // Android accepts then empties the clipboard when the content depends on a file that only its app can
                    // lend: no error, it has to be read again.
                    if (clipboardCall("getPrimaryClip", null) == null) {
                        return failure("Error: Android emptied the clipboard instead of taking the clip back");
                    }
                }
                return empty();
            }
            return failure("Error: clip get | keep | set <text> | restore <text>");
        } catch (InvocationTargetException e) {
            return failure("Error: clipboard (" + e.getCause() + ")");
        } catch (Throwable e) {
            return failure("Error: clipboard (" + e + ")");
        }
    }

    /**
     * IClipboard call whatever its shape (by version: package, attribution, user, display): the
     * clip, then the calling package, null for the attribution, 0 for the default user and display.
     */
    private static synchronized Object clipboardCall(String name, ClipData clip) throws Exception {
        if (clipboard == null) {
            Object service = Class.forName("android.os.ServiceManager").getMethod("getService", String.class)
                    .invoke(null, "clipboard");
            clipboard = Class.forName("android.content.IClipboard$Stub")
                    .getMethod("asInterface", Class.forName("android.os.IBinder")).invoke(null, service);
        }
        Method best = null;
        for (Method m : clipboard.getClass().getMethods()) {
            if (!m.getName().equals(name)) {
                continue;
            }
            boolean usable = true;
            for (Class<?> p : m.getParameterTypes()) {
                usable &= p == ClipData.class || p == String.class || p == int.class;
            }
            if (usable && (best == null || m.getParameterCount() > best.getParameterCount())) {
                best = m;
            }
        }
        if (best == null) {
            throw new NoSuchMethodException("IClipboard." + name);
        }
        Class<?>[] types = best.getParameterTypes();
        Object[] values = new Object[types.length];
        boolean packageGiven = false;
        for (int i = 0; i < types.length; i++) {
            if (types[i] == ClipData.class) {
                values[i] = clip;
            } else if (types[i] == String.class) {
                values[i] = packageGiven ? null : callingPackage;
                packageGiven = true;
            } else {
                values[i] = USER_SYSTEM;
            }
        }
        return best.invoke(clipboard, values);
    }

    private static byte[] screen(String[] argv) {
        boolean image = argv.length == 3 && "full".equals(argv[2]);
        boolean all = argv.length == 2 && "--windows".equals(argv[1]);
        if (argv.length != 1 && !all && (argv.length != 3 || !"--image".equals(argv[1]) || !image && !"none".equals(argv[2]))) {
            return failure("Error: screen [--image none|full] [--windows]");
        }
        synchronized (SCREEN_LOCK) {
            lastScreen = System.currentTimeMillis();
            try {
                return snapshot(image, all, null);
            } catch (Throwable e) {
                return failure("Error: screen read failed (" + e + ")");
            } finally {
                lastScreen = System.currentTimeMillis();
            }
        }
    }

    /** One read of the screen: state, size of display 0 and tree. */
    private static final class View {
        String state;
        int rotation, width, height, count, overCount;
        byte[] nodes, over = new byte[0];
        String error;

        /** Same screen, except for the time of the last touch (it moves on by itself). */
        boolean same(View other) {
            return error == null && other.error == null && rotation == other.rotation && width == other.width
                    && height == other.height && Arrays.equals(nodes, other.nodes) && Arrays.equals(over, other.over)
                    && steady(state).equals(steady(other.state));
        }

        private static String steady(String state) {
            return state == null ? "" : state.replaceAll("(?m)^.*lastUserActivityTime=.*$", "");
        }
    }

    /** all: the tree of every window of display 0, not only the one that has the focus (split screen). */
    private static View view(boolean all, HiddenScreen hidden) {
        View view = new View();
        Future<String> status = DUMPS.submit(hidden == null ? NexusQuery::status : hidden::state);
        if (hidden != null) {
            view.width = HiddenScreen.WIDTH;
            view.height = HiddenScreen.HEIGHT;
        } else try {
            Object global = Class.forName("android.hardware.display.DisplayManagerGlobal").getMethod("getInstance")
                    .invoke(null);
            Display display = (Display) global.getClass().getMethod("getRealDisplay", int.class).invoke(global, 0);
            view.rotation = display.getRotation();
            Point size = new Point();
            display.getRealSize(size);
            view.width = size.x;
            view.height = size.y;
        } catch (Throwable e) {
            // unknown size: the PC falls back to uiautomator (bounds that cannot be clipped)
        }
        ByteArrayOutputStream tree = new ByteArrayOutputStream();
        int[] count = {0};
        try {
            if (view.width <= 0 || view.height <= 0) {
                throw new IllegalStateException("display 0 size unknown");
            }
            if (hidden == null) {
                forget();
            }
            AccessibilityNodeInfo root = hidden != null ? hidden.root() : HiddenScreen.anyOpen() ? mainRoot()
                    : connect().getRootInActiveWindow();
            if (root == null) {
                view.error = "ERROR: null root node returned by UiTestAutomationBridge.";
            } else {
                DataOutputStream out = new DataOutputStream(tree);
                List<AccessibilityNodeInfo> roots = all ? windowRoots() : new ArrayList<>();
                // The active window, already read, even if Android did not give it with the others.
                boolean listed = false;
                for (AccessibilityNodeInfo window : roots) {
                    listed |= window.getWindowId() == root.getWindowId();
                }
                if (!listed) {
                    roots.add(root);
                }
                for (AccessibilityNodeInfo window : roots) {
                    walk(window, out, count, view.width, view.height, 0);
                }
                if (!all) {
                    over(root, view, hidden);
                }
            }
        } catch (Throwable e) {
            view.error = "UI tree unavailable (" + e + ")";
            release();  // doubtful connection: reopened at the next read, or left to `uiautomator dump`
        }
        view.nodes = tree.toByteArray();
        view.count = count[0];
        try {
            view.state = status.get(STATUS_WAIT_MS, TimeUnit.MILLISECONDS);
        } catch (Exception e) {
            status.cancel(true);  // no state: the PC refuses any gesture on a screen whose lock it does not know
        }
        return view;
    }

    private static final int TYPE_APPLICATION = 1, TYPE_INPUT_METHOD = 2, TYPE_SYSTEM = 3, TYPE_SPLIT_SCREEN_DIVIDER = 5;
    private static final String SYSTEM_UI = "com.android.systemui";

    /**
     * What lies over the active window without having the focus, from bottom to top: a menu or suggestions of the
     * app, a notification banner, a bubble or a floating video of another app. The keyboard
     * is not in it (the state gives its area), nor the system bars, nor the other half of a split screen. Without these
     * windows rather than without the screen when Android does not give them.
     */
    private static void over(AccessibilityNodeInfo active, View view, HiddenScreen hidden) {
        ByteArrayOutputStream tree = new ByteArrayOutputStream();
        int[] count = {0};
        try {
            DataOutputStream out = new DataOutputStream(tree);
            List<Object> windows = new ArrayList<>(hidden != null ? hidden.windows()
                    : (List<?>) UiAutomation.class.getMethod("getWindows").invoke(connect()));
            windows.sort((a, b) -> Integer.compare(number(a, "getLayer"), number(b, "getLayer")));
            Object below = null;
            for (Object window : windows) {
                if (number(window, "getId") == active.getWindowId()) {
                    below = window;
                    continue;
                }
                int type = number(window, "getType");
                if (below == null || type == TYPE_INPUT_METHOD || type == TYPE_SPLIT_SCREEN_DIVIDER) {
                    continue;
                }
                Rect frame = frame(window);
                AccessibilityNodeInfo root = (AccessibilityNodeInfo) window.getClass().getMethod("getRoot").invoke(window);
                if (root == null) {
                    continue;
                }
                String owner = String.valueOf(root.getPackageName());
                boolean own = type == TYPE_APPLICATION && owner.equals(String.valueOf(active.getPackageName()));
                boolean wide = frame.left <= 0 && frame.right >= view.width;
                boolean bar = type == TYPE_SYSTEM && wide && (frame.top <= 0 || frame.bottom >= view.height)
                        && (frame.bottom - frame.top) * 8 <= view.height;
                // Of the shade, the banners only: the rest does not lie over the app.
                boolean banner = false;
                if (SYSTEM_UI.equals(owner) && !SYSTEM_UI.equals(String.valueOf(active.getPackageName()))) {
                    for (AccessibilityNodeInfo row : root.findAccessibilityNodeInfosByViewId(
                            SYSTEM_UI + ":id/expandableNotificationRow")) {
                        if (row != null && row.isVisibleToUser()) {
                            banner = true;
                            walk(row, out, count, view.width, view.height, 0);
                        }
                    }
                    bar |= wide;
                }
                if (!banner && !bar && (own || frame.intersect(frame(below)))) {
                    walk(root, out, count, view.width, view.height, 0);
                }
            }
            out.flush();
            view.over = tree.toByteArray();
            view.overCount = count[0];
        } catch (Throwable e) {
            view.over = new byte[0];
            view.overCount = 0;
        }
    }

    static int number(Object window, String getter) {
        try {
            return (Integer) window.getClass().getMethod(getter).invoke(window);
        } catch (ReflectiveOperationException e) {
            throw new IllegalStateException(e);
        }
    }

    private static Rect frame(Object window) throws ReflectiveOperationException {
        Rect frame = new Rect();
        window.getClass().getMethod("getBoundsInScreen", Rect.class).invoke(window, frame);
        return frame;
    }

    /** The active window of the user's screen: with a hidden screen open, Android may call active a window of that one. */
    private static AccessibilityNodeInfo mainRoot() throws Exception {
        AccessibilityNodeInfo root = connect().getRootInActiveWindow();
        Object front = null;
        for (Object window : (List<?>) UiAutomation.class.getMethod("getWindows").invoke(connect())) {
            if (root != null && number(window, "getId") == root.getWindowId()) {
                return root;
            }
            if ((boolean) window.getClass().getMethod("isFocused").invoke(window)) {
                front = window;
                break;
            }
            if (number(window, "getType") == TYPE_APPLICATION
                    && (front == null || number(window, "getLayer") > number(front, "getLayer"))) {
                front = window;
            }
        }
        return front == null ? null : (AccessibilityNodeInfo) front.getClass().getMethod("getRoot").invoke(front);
    }

    /** Roots of the displayed windows; empty if Android does not give them. */
    private static List<AccessibilityNodeInfo> windowRoots() throws Exception {
        List<AccessibilityNodeInfo> roots = new ArrayList<>();
        List<?> windows = (List<?>) UiAutomation.class.getMethod("getWindows").invoke(connect());
        for (Object window : windows) {
            AccessibilityNodeInfo root = (AccessibilityNodeInfo) window.getClass().getMethod("getRoot").invoke(window);
            if (root != null) {
                roots.add(root);
            }
        }
        return roots;
    }

    /**
     * The screen and, on request, its capture: the tree and the state are read again right after the capture, before the
     * compression (the long part), and the image is given only if nothing moved in between.
     */
    static byte[] snapshot(boolean image, boolean all, HiddenScreen hidden) throws Exception {
        View view = view(all, hidden);
        Bitmap shot = null;
        String imageError = null;
        boolean moving = false;
        for (int attempt = 0; image && attempt < IMAGE_TRIES; attempt++) {
            try {
                shot = hidden != null ? hidden.picture() : connect().takeScreenshot();
            } catch (Throwable e) {
                imageError = "screenshot failed (" + e + ")";
                break;
            }
            if (shot == null) {
                imageError = "no screenshot";
                break;
            }
            View after = view(all, hidden);
            moving = view.error == null && !view.same(after);
            if (!moving) {
                break;
            }
            shot = null;
            view = after;
        }
        ByteArrayOutputStream buffer = new ByteArrayOutputStream();
        DataOutputStream body = new DataOutputStream(buffer);
        text(body, view.state);
        body.writeInt(view.rotation);
        body.writeInt(view.width);
        body.writeInt(view.height);
        if (view.error == null) {
            body.writeInt(0);
            body.writeInt(view.count);
            body.write(view.nodes);
        } else {
            body.writeInt(1);
            text(body, view.error);
        }
        if (!image) {
            body.writeInt(2);
        } else if (shot != null) {
            Bitmap pixels = shot.getConfig() == Bitmap.Config.HARDWARE
                    ? shot.copy(Bitmap.Config.ARGB_8888, false) : shot;
            // Lossless: the PC blacks out the codes, draws the numbers then encodes again in WebP.
            byte[] encoded = png(pixels);
            body.writeInt(0);
            body.writeInt(shot.getWidth());
            body.writeInt(shot.getHeight());
            body.writeInt(encoded.length);
            body.write(encoded);
        } else if (moving) {
            body.writeInt(3);
        } else {
            body.writeInt(1);
            text(body, imageError);
        }
        // The toasts seen up to this read: the PC does not have to ask for them before and after each gesture.
        List<String[]> seen = toastRows(0);
        body.writeInt(seen.size());
        for (String[] row : seen) {
            for (String value : row) {
                text(body, value);
            }
        }
        body.writeInt(view.overCount);
        body.write(view.over);
        body.flush();
        ByteArrayOutputStream answer = new ByteArrayOutputStream(buffer.size() + 8);
        DataOutputStream out = new DataOutputStream(answer);
        out.writeInt(2);
        out.writeInt(buffer.size());
        buffer.writeTo(out);
        return answer.toByteArray();
    }

    // Threads of the state reads: apart from the request pool, which reads waiting for one another could fill.
    private static final ExecutorService DUMPS = Executors.newCachedThreadPool(task -> {
        Thread thread = new Thread(task);
        thread.setDaemon(true);
        return thread;
    });

    /** The useful lines of the state, asked from the services themselves and at the same time (30 ms instead of 90 with
     *  `dumpsys` and grep, one process each); the original command if a service does not answer this way. */
    private static String status() throws Exception {
        List<Future<String>> parts = new ArrayList<>();
        parts.add(DUMPS.submit(() -> dump("power", POWER_LINES)));
        parts.add(DUMPS.submit(() -> dump("window", WINDOW_LINES, "displays")));
        parts.add(DUMPS.submit(() -> dump("window", WINDOW_LINES, "policy")));
        parts.add(DUMPS.submit(() -> dump("device_state", POSTURE_LINES)));
        try {
            String power = parts.get(0).get(), displays = parts.get(1).get();
            if (power.contains("mWakefulness=") && displays.contains("mCurrentFocus=")) {
                return power + displays + parts.get(2).get() + POSTURE_MARK + "\n" + parts.get(3).get();
            }
        } catch (Exception e) {
            // service without a direct dump: the command, slower, says the same thing
        }
        Process process = new ProcessBuilder("sh", "-c", STATUS_SH).redirectErrorStream(true).start();
        process.getOutputStream().close();
        return statusOutput(process);
    }

    private static final String[] POWER_LINES = {"mWakefulness=", "lastUserActivityTime="};
    static final String[] WINDOW_LINES = {"mCurrentFocus=", "mFocusedApp=", "isKeyguardShowing=",
            "mShowingLockscreen=", "KeyguardShowing=", "mIsShowing=", "InsetsSource "};
    private static final String[] POSTURE_LINES = {"mCommittedState="};

    /** `dumpsys service args`, without a process: the service writes into a pipe, only the wanted lines are kept. */
    static String dump(String service, String[] wanted, String... args) throws Exception {
        Object binder = Class.forName("android.os.ServiceManager").getMethod("getService", String.class)
                .invoke(null, service);
        if (binder == null) {
            return "";  // device_state does not exist on old Android versions; power or window missing keeps the command
        }
        ParcelFileDescriptor[] pipe = ParcelFileDescriptor.createPipe();
        StringBuilder kept = new StringBuilder();
        try (BufferedReader in = new BufferedReader(new InputStreamReader(
                new ParcelFileDescriptor.AutoCloseInputStream(pipe[0]), StandardCharsets.UTF_8), 1 << 16)) {
            try {
                Class.forName("android.os.IBinder").getMethod("dumpAsync", FileDescriptor.class, String[].class)
                        .invoke(binder, pipe[1].getFileDescriptor(), args);
            } finally {
                pipe[1].close();
            }
            boolean ours = true;  // of `dumpsys window displays`, the user's own screen: never the focus of a hidden one
            for (String line; (line = in.readLine()) != null; ) {
                if (wanted == WINDOW_LINES && line.contains("Display: mDisplayId=")) {
                    ours = line.matches(".*mDisplayId=0(\\D.*)?");
                }
                if (!ours) {
                    continue;
                }
                for (String word : wanted) {
                    if (line.contains(word) && (!word.equals("InsetsSource ") || line.contains("type=ime ")
                            || line.contains("type=ITYPE_IME "))) {
                        kept.append(line).append('\n');
                        break;
                    }
                }
            }
        }
        return kept.toString();
    }

    /**
     * The capture as a lossless PNG, compressed in bands on several cores: Bitmap.compress uses only one and aimed at a
     * size that the link does not need. A single zlib stream: each band ends on a whole byte (SYNC_FLUSH).
     */
    private static final long HIGH = 0x8080808080808080L;

    private static byte[] png(Bitmap pixels) throws Exception {
        int width = pixels.getWidth(), height = pixels.getHeight(), stride = width * 4;
        ByteBuffer raw = ByteBuffer.allocate(stride * height);
        pixels.copyPixelsToBuffer(raw);
        byte[] rgba = raw.array();
        int bands = Math.min(6, Math.max(1, height / 64));
        List<Future<byte[]>> parts = new ArrayList<>();
        int[] starts = new int[bands + 1];
        for (int i = 0; i <= bands; i++) {
            starts[i] = (int) ((long) height * i / bands);
        }
        byte[][] filtered = new byte[bands][];
        for (int i = 0; i < bands; i++) {
            int band = i;
            parts.add(DUMPS.submit(() -> {
                int first = starts[band], last = starts[band + 1];
                byte[] rows = new byte[(last - first) * (stride + 1)];
                ByteBuffer in = ByteBuffer.wrap(rgba), to = ByteBuffer.wrap(rows);
                int at = 0;
                for (int y = first; y < last; y++) {
                    int row = y * stride;
                    if (y == 0) {
                        at++;  // first row as it is
                        System.arraycopy(rgba, row, rows, at, stride);
                    } else {
                        rows[at++] = 2;  // difference with the row above: almost everything becomes zero
                        // Eight bytes at a time, without carry from one to the next: this code runs interpreted at the first call.
                        int x = 0;
                        for (; x + 8 <= stride; x += 8) {
                            long a = in.getLong(row + x), b = in.getLong(row - stride + x);
                            to.putLong(at + x, a == b ? 0 : ((a | HIGH) - (b & ~HIGH)) ^ ((a ^ ~b) & HIGH));
                        }
                        for (; x < stride; x++) {
                            rows[at + x] = (byte) (rgba[row + x] - rgba[row - stride + x]);
                        }
                    }
                    at += stride;
                }
                filtered[band] = rows;
                Deflater deflater = new Deflater(Deflater.BEST_SPEED, true);
                deflater.setInput(rows);
                boolean end = band == bands - 1;
                if (end) {
                    deflater.finish();
                }
                ByteArrayOutputStream out = new ByteArrayOutputStream(1 << 18);
                byte[] chunk = new byte[1 << 16];
                int n;
                while ((n = deflater.deflate(chunk, 0, chunk.length, end ? Deflater.NO_FLUSH : Deflater.SYNC_FLUSH)) > 0) {
                    out.write(chunk, 0, n);
                    if (!end && n < chunk.length) {
                        break;
                    }
                }
                deflater.end();
                return out.toByteArray();
            }));
        }
        ByteArrayOutputStream data = new ByteArrayOutputStream(1 << 19);
        data.write(0x78);
        data.write(0x01);
        Adler32 sum = new Adler32();
        for (int i = 0; i < bands; i++) {
            data.write(parts.get(i).get());
            sum.update(filtered[i]);
        }
        new DataOutputStream(data).writeInt((int) sum.getValue());
        ByteArrayOutputStream file = new ByteArrayOutputStream(data.size() + 64);
        file.write(new byte[] {(byte) 0x89, 'P', 'N', 'G', '\r', '\n', 0x1A, '\n'});
        chunk(file, "IHDR", ByteBuffer.allocate(13).putInt(width).putInt(height)
                .put(new byte[] {8, 6, 0, 0, 0}).array());
        chunk(file, "IDAT", data.toByteArray());
        chunk(file, "IEND", new byte[0]);
        return file.toByteArray();
    }

    private static void chunk(ByteArrayOutputStream file, String type, byte[] data) throws IOException {
        DataOutputStream out = new DataOutputStream(file);
        byte[] name = type.getBytes(StandardCharsets.US_ASCII);
        CRC32 crc = new CRC32();
        crc.update(name);
        crc.update(data);
        out.writeInt(data.length);
        out.write(name);
        out.write(data);
        out.writeInt((int) crc.getValue());
    }

    private static String statusOutput(Process status) {
        try {
            if (!status.waitFor(STATUS_WAIT_MS, TimeUnit.MILLISECONDS)) {
                status.destroy();
                return null;
            }
            InputStream in = status.getInputStream();
            ByteArrayOutputStream out = new ByteArrayOutputStream();
            byte[] chunk = new byte[8192];
            int n;
            while ((n = in.read(chunk)) > 0) {
                out.write(chunk, 0, n);
            }
            return new String(out.toByteArray(), StandardCharsets.UTF_8);
        } catch (Exception e) {
            status.destroy();
            return null;
        }
    }

    /** Node then visible children, in the order and with the values of AccessibilityNodeInfoDumper (`uiautomator dump`). */
    private static void walk(AccessibilityNodeInfo node, DataOutputStream out, int[] count, int width, int height,
                             int depth) throws IOException {
        if (count[0] >= MAX_NODES) {
            return;
        }
        count[0]++;
        text(out, xmlSafe(node.getText()));
        text(out, xmlSafe(node.getViewIdResourceName()));
        text(out, xmlSafe(node.getClassName()));
        text(out, xmlSafe(node.getPackageName()));
        text(out, xmlSafe(node.getContentDescription()));
        text(out, xmlSafe(state(node)));
        int flags = (node.isCheckable() ? 1 : 0) | (node.isChecked() ? 1 << 1 : 0) | (node.isClickable() ? 1 << 2 : 0)
                | (node.isEnabled() ? 1 << 3 : 0) | (node.isFocusable() ? 1 << 4 : 0) | (node.isFocused() ? 1 << 5 : 0)
                | (node.isScrollable() ? 1 << 6 : 0) | (node.isLongClickable() ? 1 << 7 : 0)
                | (node.isPassword() ? 1 << 8 : 0) | (node.isSelected() ? 1 << 9 : 0)
                | (node.isEditable() ? 1 << 10 : 0);
        if (hint(node)) {
            flags |= 1 << 11;
        }
        if (allSelected(node)) {
            flags |= 1 << 12;
        }
        out.writeInt(flags);
        Rect bounds = new Rect();
        node.getBoundsInScreen(bounds);
        if (!bounds.intersect(new Rect(0, 0, width, height))) {
            bounds = new Rect();  // outside the display: [0,0][0,0], like getVisibleBoundsInScreen
        }
        out.writeInt(bounds.left);
        out.writeInt(bounds.top);
        out.writeInt(bounds.right);
        out.writeInt(bounds.bottom);
        // Depth and drawing order: the PC knows which element is in front (it receives the touch) and which is
        // behind (a banner under the bottom bar is not what the tap touches).
        out.writeInt(depth);
        out.writeInt(node.getDrawingOrder());
        int children = node.getChildCount();
        for (int i = 0; i < children; i++) {
            AccessibilityNodeInfo child = node.getChild(i);
            // Compose sometimes marks "not visible" the host of an Android view whose content is in fact displayed.
            if (child != null && (child.isVisibleToUser() || String.valueOf(child.getClassName())
                    .startsWith("androidx.compose.ui.viewinterop"))) {
                walk(child, out, count, width, height, depth + 1);
            }
        }
    }

    private static final Method STATE_DESCRIPTION = nodeMethod("getStateDescription");  // Android 11+

    private static Method nodeMethod(String name) {
        try {
            return AccessibilityNodeInfo.class.getMethod(name);
        } catch (NoSuchMethodException e) {
            return null;
        }
    }

    /** State told by the app ("50 %", "Playing"), else the position of a slider or a gauge. */
    private static CharSequence state(AccessibilityNodeInfo node) {
        if (STATE_DESCRIPTION != null) {
            try {
                CharSequence said = (CharSequence) STATE_DESCRIPTION.invoke(node);
                if (said != null && said.length() > 0) {
                    return said;
                }
            } catch (ReflectiveOperationException e) {
                // unreadable state: the position is enough
            }
        }
        AccessibilityNodeInfo.RangeInfo range = node.getRangeInfo();
        if (range == null || !(range.getMax() > range.getMin()) || Float.isInfinite(range.getMax())
                || Float.isInfinite(range.getMin())) {
            return null;
        }
        return number(range.getCurrent()) + " (" + number(range.getMin()) + "-" + number(range.getMax()) + ")";
    }

    private static String number(float value) {
        return value == Math.rint(value) ? String.valueOf((long) value) : String.valueOf(Math.round(value * 100) / 100f);
    }

    /** Text as `uiautomator dump` writes it: empty for null, characters forbidden in XML replaced by a dot. */
    private static String xmlSafe(CharSequence cs) {
        if (cs == null) {
            return "";
        }
        StringBuilder out = new StringBuilder(cs.length());
        for (int i = 0; i < cs.length(); i++) {
            char ch = cs.charAt(i);
            boolean bad = ch <= 0x8 || (ch >= 0xB && ch <= 0xC) || (ch >= 0xE && ch <= 0x1F)
                    || (ch >= 0x7F && ch <= 0x84) || (ch >= 0x86 && ch <= 0x9F) || (ch >= 0xFDD0 && ch <= 0xFDDF)
                    || ch >= 0xFFFE;
            out.append(bad ? '.' : ch);
        }
        return out.toString();
    }
}
