// Serveur de lectures gardé en vie sur le téléphone : chaque `content query` lancé par adb shell démarre sa propre
// machine Java (environ 1 s) ; ici une seule machine, démarrée par app_process sous l'identité shell (comme le serveur
// de scrcpy), exécute les requêtes en parallèle par le même chemin que la commande `content` (fournisseur obtenu de
// l'ActivityManager, appel query) et sérialise elle-même les lignes du curseur : aucun texte d'un SMS ne peut imiter
// une ligne (« Row: 1 … » dans un message). Rien à installer, aucune permission en plus de celles d'adb.
//
// Lancement : CLASSPATH=<ce dex> app_process / NexusQuery <socket> <secondes d'inactivité> <jeton>
// Joint par adb forward tcp:0 localabstract:<socket>. Le socket porte le jeton aléatoire tiré par le PC à chaque
// lancement (nom imprévisible) et le serveur le renvoie en tête de chaque réponse : le PC refuse tout autre serveur.
// Garde-fous : seules les connexions de l'utilisateur shell (adbd) ou root sont servies (identité donnée par le noyau,
// SO_PEERCRED : une application du téléphone ne peut pas l'avoir) ; seule la lecture (`query`) est acceptée, plus le
// presse-papiers (`clip`) ; arrêt après le délai d'inactivité.
//
// Presse-papiers (`clip get`, `clip set <texte>`) : posé sous l'identité shell avec l'extra que SystemUI reconnaît pour
// cette source (SUPPRESS_CLIPBOARD_OVERLAY) : ni aperçu flottant (Android 13+) ni toast « Copié » (One UI) quand le PC
// colle un texte puis rend l'ancien. Le geste de collage reste au PC (KEYCODE_PASTE), comme ses autres gestes.
//
// Lecteur d'écran (requête `screen`) : une seule connexion UiAutomation, ouverte à la première lecture et gardée
// (`uiautomator dump` en ouvre une à chaque commande, puis attend une seconde de calme ; screencap s'y ajoute). Android
// n'accepte qu'un client UiAutomation à la fois : ce serveur est unique par téléphone (même jeton, même reprise par les
// autres processus), il la rend sur demande (`release`, avant tout repli vers `uiautomator dump`) et seul après
// UI_IDLE_MS sans lecture d'écran, pour laisser la place aux autres outils. Lecture seule : ni geste, ni action
// globale, ni saisie ; les services d'accessibilité de l'utilisateur ne sont pas suspendus
// (FLAG_DONT_SUPPRESS_ACCESSIBILITY_SERVICES). Tant qu'elle est ouverte, les toasts annoncés par Android sont gardés
// (TOAST_KEEP derniers, TOAST_KEEP_MS au plus) : `toasts [--after n]` rend ceux venus après le numéro n.
//
// Protocole (entiers sur 4 octets, gros-boutiens ; textes en UTF-8 précédés de leur longueur, -1 pour NULL) :
//   PC → téléphone : "NXQ2", nombre de requêtes, puis pour chacune : nombre d'arguments, arguments
//   téléphone → PC : "NXQ2", jeton, puis pour chaque requête dans l'ordre :
//     0, nombre de colonnes, noms des colonnes, nombre de lignes, valeurs (ligne par ligne)   lecture réussie
//     1, message                                                                             erreur
//     2, taille, octets                                                                      lecture d'écran
//   `clip get` rend la colonne text (aucune ligne : vide ou pas du texte) ; `toasts` les colonnes seq, package, text,
//   age_ms (âge en millisecondes à l'horloge du téléphone).
//   `clip keep` rend text, sensitive (1 : l'application qui a copié l'a marqué, Android 13+), plain (1 : texte brut
//   seul), linked (1 : image ou fichier prêté par son application, qu'Android ne laisse pas reposer) et garde le contenu
//   ici ; `clip restore <texte>` le repose avec sa mise en forme, le texte ne servant que si rien n'est gardé, et dit
//   quand Android l'a refusé.
//   `type <paquet> <contenu attendu> <texte>` : écrit dans le champ qui a le focus (voir type) ; seule écriture servie.
//   `apps` : package, label (nom sous l'icône, dans la langue du téléphone) (vide sans icône), launcher (1 : a une icône)
//   et activity (celle que l'icône ouvre) ; une ligne par icône, une par paquet sans icône.
//   Lecture d'écran (screen [--image none|full]), dans les octets :
//     état (sortie de STATUS_SH), rotation, largeur, hauteur de l'affichage 0,
//     arbre : 0, nombre de nœuds, puis par nœud (ordre du document de `uiautomator dump`) texte, resource-id, classe,
//             paquet, content-desc, état (stateDescription, sinon position d'un curseur), drapeaux (bits dans l'ordre de walk), limites visibles x1 y1 x2 y2, profondeur
//             (0 pour la racine), ordre de dessin parmi ses frères (getDrawingOrder) ; ou 1, message
//     image : 0, largeur et hauteur de la capture, taille, octets (PNG) ; 1, message ; 2 (non demandée) ; 3 (l'écran a
//             changé pendant chaque essai : aucune image, les zones à masquer pourraient être périmées)
//     toasts : leur nombre, puis pour chacun seq, package, text, age_ms (comme `toasts`)
//     dessus : nombre de nœuds, puis les nœuds (même écriture) de ce qui est posé sur la fenêtre active sans l'être :
//             fenêtres surgissantes de l'application, bannières de notification, fenêtres d'autres applications

import android.accessibilityservice.AccessibilityServiceInfo;
import android.app.Notification;
import android.app.UiAutomation;
import android.content.ClipData;
import android.graphics.Bitmap;
import android.graphics.Point;
import android.graphics.Rect;
import android.net.LocalServerSocket;
import android.net.LocalSocket;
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
    private static final int MAX_ARGS = 32;
    private static final int MAX_ARG_BYTES = 256 * 1024;  // texte du presse-papiers compris
    private static final long QUERY_WAIT_MS = 8_000;  // sous les 10 s du PC : un fournisseur figé rend une erreur, pas une coupure
    private static final int SHELL_UID = 2000;
    private static final int USER_SYSTEM = 0;

    private static volatile long lastUse = System.currentTimeMillis();

    // Lecteur d'écran.
    private static final long UI_IDLE_MS = 45_000;  // sans lecture d'écran : UiAutomation rendue aux autres outils
    private static final int IMAGE_TRIES = 3;  // écran qui bouge pendant la capture : nouvel essai, puis pas d'image
    private static final long STATUS_WAIT_MS = 3_000;
    private static final long WINDOWS_WAIT_MS = 1_000;
    private static final int MAX_NODES = 20_000;
    private static final int FLAG_DONT_SUPPRESS_ACCESSIBILITY_SERVICES = 1;  // UiAutomation
    private static final int FLAG_RETRIEVE_INTERACTIVE_WINDOWS = 0x40;  // AccessibilityServiceInfo : getWindows()
    private static final int FLAG_INCLUDE_NOT_IMPORTANT_VIEWS = 2;  // AccessibilityServiceInfo, comme dump (non compressé)
    // État lu dans le même échange : la commande STATE_SH de screen.py (mot pour mot, vérifié par les tests), puis le
    // pliage. Texte fixe : la requête n'y met rien. La ligne InsetsSource du clavier (type=ime, ITYPE_IME avant
    // Android 14) dit s'il est affiché et quelle zone il couvre : il n'est pas dans l'arbre (autre fenêtre).
    static final String STATE_SH = "dumpsys power | grep -E 'mWakefulness=|lastUserActivityTime='; { dumpsys window displays; dumpsys window "
            + "policy; } | grep -E 'mCurrentFocus=|mFocusedApp=|isKeyguardShowing=|mShowingLockscreen=|"
            + "KeyguardShowing=|mIsShowing=|InsetsSource .*type=(ITYPE_IME|ime) '; true";
    static final String POSTURE_MARK = "@@NEXUS-POSTURE@@";
    private static final String STATUS_SH = STATE_SH + "; echo " + POSTURE_MARK
            + "; dumpsys device_state | grep mCommittedState=; true";
    private static final Object SCREEN_LOCK = new Object();
    private static HandlerThread uiThread;
    private static volatile UiAutomation automation;
    private static volatile long lastScreen;

    // Toasts vus par la connexion UiAutomation : numéro, heure, paquet, texte.
    private static final int TOAST_KEEP = 32;
    private static final long TOAST_KEEP_MS = 120_000;
    private static final ArrayDeque<Object[]> TOASTS = new ArrayDeque<>();
    private static long toastSeq;

    // Presse-papiers (IClipboard, comme le serveur de scrcpy) ; extra lu par SystemUI pour une source shell.
    private static final String SUPPRESS_OVERLAY = "com.android.systemui.SUPPRESS_CLIPBOARD_OVERLAY";
    private static Object clipboard;

    // API cachées, résolues une fois au démarrage (mêmes appels que com.android.commands.content.Content).
    private static Object activityManager;
    private static Method getProvider;
    private static Method removeProvider;
    private static boolean removeAsUser;
    private static Method providerQuery;
    private static int queryShape; // 31+ : AttributionSource ; 30 : paquet + attribution ; 26-29 : paquet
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
            Looper.prepareMainLooper();  // attendu par le client d'accessibilité d'UiAutomation (comme uiautomator)
        } catch (Throwable e) {
            // déjà prêt
        }
        // Nom déjà pris : quelqu'un d'autre l'occupe. Exception, arrêt : le PC relance avec un nouveau jeton.
        LocalServerSocket server = new LocalServerSocket(name);
        ExecutorService pool = Executors.newFixedThreadPool(8);

        Thread watchdog = new Thread(() -> {
            while (true) {
                try {
                    Thread.sleep(5000);
                } catch (InterruptedException e) {
                    return;
                }
                if (System.currentTimeMillis() - lastUse > idleMs) {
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
            // Fournisseur figé : la lecture rend une erreur au bout de QUERY_WAIT_MS (toutes lectures du lot comprises)
            // et sa tâche est annulée, au lieu de bloquer pour toujours un fil du pool.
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
            // client parti ou requête mal formée : connexion fermée, le serveur continue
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

    private static byte[] failure(String message) {
        ByteArrayOutputStream buffer = new ByteArrayOutputStream();
        try (DataOutputStream out = new DataOutputStream(buffer)) {
            out.writeInt(1);
            text(out, message);
        } catch (IOException e) {
            // tampon en mémoire : n'arrive pas
        }
        return buffer.toByteArray();
    }

    /** Une lecture, arguments de la commande `content` : query --uri U [--projection a:b] [--where W] [--sort S]. */
    private static byte[] run(String[] argv) {
        if ("screen".equals(argv[0])) {
            return screen(argv);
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
        if (!"query".equals(argv[0])) { // lecture seule : ni insert, ni update, ni delete, ni call
            return failure("Error: only `query`, `screen`, `toasts`, `clip`, `apps`, `type` and `release` are served");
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
                    // fournisseur déjà relâché
                }
            }
        }
    }

    /** Lignes du curseur, valeurs écrites comme les imprime `content` (NULL, BLOB, nombres en texte). */
    private static byte[] rows(Object cursor) throws Exception {
        ByteArrayOutputStream buffer = new ByteArrayOutputStream();
        DataOutputStream out = new DataOutputStream(buffer);
        out.writeInt(0);
        if (cursor == null) { // « No result found. »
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

    private static byte[] empty() {
        ByteArrayOutputStream buffer = new ByteArrayOutputStream();
        try (DataOutputStream out = new DataOutputStream(buffer)) {
            out.writeInt(0);
            out.writeInt(0);
            out.writeInt(0);
        } catch (IOException e) {
            // tampon en mémoire : n'arrive pas
        }
        return buffer.toByteArray();
    }

    // ---------------------------------------------------------------- lecteur d'écran

    private static final int FOCUS_INPUT = 1, ACTION_SET_SELECTION = 0x20000, ACTION_SET_TEXT = 0x200000;

    /**
     * Écrit dans le champ vide qui a le focus, sans passer par le presse-papiers : seulement quand l'utilisateur y a
     * copié une image ou un fichier, que personne d'autre que son application ne peut y remettre. Le champ doit être
     * celui que le PC a jugé (même application, même contenu), modifiable, et jamais un mot de passe ; sinon rien n'est
     * écrit et l'erreur le dit.
     */
    private static byte[] type(String pkg, String before, String text) {
        synchronized (SCREEN_LOCK) {
            lastScreen = System.currentTimeMillis();
            try {
                AccessibilityNodeInfo field = connect().findFocus(FOCUS_INPUT);
                if (field == null || !field.isEditable() && !field.isPassword()) {
                    return failure("unsupported: no field here to write in");  // page web : le PC colle
                }
                CharSequence shown = field.getText();
                String now = hint(field) || shown == null ? "" : shown.toString();
                if (field.isPassword() || !pkg.equals(String.valueOf(field.getPackageName()))
                        || !xmlSafe(now).equals(before)) {
                    return failure("changed: another field has the focus, or its content changed");
                }
                // Le contenu est remplacé en entier : jamais quand il porterait une mise en forme, des mentions ou une
                // suite que l'accessibilité ne dit pas, ni quand rien ne distingue l'indication du contenu (Android 7).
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
                    // Refus immédiat d'un champ resté vide : rien n'est écrit. Une application qui n'a pas répondu à
                    // temps peut encore l'écrire : l'effet est inconnu, le PC ne recommence pas.
                    boolean prompt = System.currentTimeMillis() - asked < 1500 && field.refresh()
                            && (hint(field) || field.getText() == null || field.getText().length() == 0);
                    return failure(prompt ? "unsupported: the field takes no text this way" : "unknown: the app did not answer in time");
                }
                Bundle cursor = new Bundle();
                cursor.putInt("ACTION_ARGUMENT_SELECTION_START_INT", text.length());
                cursor.putInt("ACTION_ARGUMENT_SELECTION_END_INT", text.length());
                field.performAction(ACTION_SET_SELECTION, cursor);
                return empty();
            } catch (Throwable e) {
                return failure("unknown: type (" + e + ")");
            }
        }
    }

    private static boolean hint(AccessibilityNodeInfo node) {
        try {
            return (boolean) AccessibilityNodeInfo.class.getMethod("isShowingHintText").invoke(node);
        } catch (ReflectiveOperationException e) {
            return false;  // Android 7.x has no hint-state API.
        }
    }

    /** Tout le texte du champ qui a le focus est sélectionné : le seul effet de ctrl+a, qu'aucune autre valeur ne montre. */
    private static boolean allSelected(AccessibilityNodeInfo node) {
        CharSequence text = node.isFocused() && node.isEditable() ? node.getText() : null;
        return text != null && text.length() > 0
                && Math.min(node.getTextSelectionStart(), node.getTextSelectionEnd()) == 0
                && Math.max(node.getTextSelectionStart(), node.getTextSelectionEnd()) == text.length();
    }

    /** Connexion UiAutomation gardée ; ouverte ici au besoin (comme UiAutomationShellWrapper de `uiautomator`). */
    private static UiAutomation connect() throws Exception {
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
            // Un autre exemplaire de ce serveur la tient encore : l'engine vient d'être mis à jour, ou la liaison est
            // tombée et le PC a perdu le sien. Il ne sert plus à personne ; un autre outil, lui, n'est jamais arrêté.
            if (!stopOthers()) {
                throw e;
            }
            automation = open();
        }
        return automation;
    }

    /** Arrête les autres exemplaires de ce serveur ; faux s'il n'y en avait pas. */
    private static boolean stopOthers() {
        try {
            int self = (int) Class.forName("android.os.Process").getMethod("myPid").invoke(null);
            Process stop = new ProcessBuilder("sh", "-c", "n=1; for p in $(pgrep -f '[N]exusQuery nexus-query-'); do "
                    + "[ $p = " + self + " ] || { kill $p && n=0; }; done; [ $n = 0 ] && sleep 0.2; exit $n").start();
            return stop.waitFor() == 0;
        } catch (Exception e) {
            return false;
        }
    }

    private static UiAutomation open() throws Exception {
        Object connection = Class.forName("android.app.UiAutomationConnection").getConstructor().newInstance();
        UiAutomation ua = UiAutomation.class.getConstructor(Looper.class,
                Class.forName("android.app.IUiAutomationConnection")).newInstance(uiThread.getLooper(), connection);
        try {
            UiAutomation.class.getMethod("connect", int.class).invoke(ua, FLAG_DONT_SUPPRESS_ACCESSIBILITY_SERVICES);
        } catch (InvocationTargetException e) {
            // Déjà prise (autre outil : Appium, uiautomator2, `uiautomator dump` en cours) : message d'Android.
            throw new IllegalStateException(String.valueOf(e.getCause()));
        }
        ua.setOnAccessibilityEventListener(NexusQuery::observe);
        AccessibilityServiceInfo info = ua.getServiceInfo();
        if (info != null) {
            info.flags |= FLAG_INCLUDE_NOT_IMPORTANT_VIEWS | FLAG_RETRIEVE_INTERACTIVE_WINDOWS;
            ua.setServiceInfo(info);
        }
        // Android ne donne les fenêtres qu'un instant après la connexion : lu tout de suite, l'écran paraît vide.
        for (long end = System.currentTimeMillis() + WINDOWS_WAIT_MS; System.currentTimeMillis() < end; Thread.sleep(20)) {
            if (ua.getRootInActiveWindow() != null
                    && !((List<?>) UiAutomation.class.getMethod("getWindows").invoke(ua)).isEmpty()) {
                break;
            }
        }
        return ua;
    }

    /** Rend la connexion UiAutomation (avant un `uiautomator dump`, ou après UI_IDLE_MS sans lecture d'écran). */
    private static void release() {
        synchronized (SCREEN_LOCK) {
            if (automation == null) {
                return;
            }
            try {
                UiAutomation.class.getMethod("disconnect").invoke(automation);
            } catch (Throwable e) {
                // déjà rompue
            }
            automation = null;
        }
    }

    /** Écouteur du fil d'accessibilité : une erreur ici arrêterait le serveur, elle ne fait que perdre ce toast. */
    private static void observe(AccessibilityEvent event) {
        try {
            keepToast(event);
        } catch (Throwable e) {
            // événement illisible : ignoré
        }
    }

    /** Un toast annoncé (TYPE_NOTIFICATION_STATE_CHANGED sans Notification attachée), gardé pour `toasts`. */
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

    /** Toasts venus après --after (tous sans) ; ouvre la connexion au besoin pour écouter les suivants. */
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

    private static byte[] table(String[] names, List<String[]> rows) {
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
            // tampon en mémoire : n'arrive pas
        }
        return buffer.toByteArray();
    }

    // ---------------------------------------------------------------- applications du lanceur

    private static Object packageManager;

    /** Le gestionnaire de paquets avec les ressources des applications (leurs noms affichés) : il faut un contexte, que
     *  scrcpy obtient de la même façon (ActivityThread du système). Créé une fois, sur un fil qui a son Looper. */
    private static synchronized Object packages() throws Exception {
        if (packageManager != null) {
            return packageManager;
        }
        Object[] found = {null};
        Throwable[] error = {null};
        Thread starter = new Thread(() -> {
            try {
                Looper.prepare();
                Class<?> type = Class.forName("android.app.ActivityThread");
                Object system = type.getMethod("systemMain").invoke(null);
                Object context = type.getMethod("getSystemContext").invoke(system);
                found[0] = Class.forName("android.content.Context").getMethod("getPackageManager").invoke(context);
            } catch (Throwable e) {
                error[0] = e;
            }
        });
        starter.start();
        starter.join(QUERY_WAIT_MS);
        if (found[0] == null) {
            throw new IllegalStateException("package manager unavailable (" + error[0] + ")");
        }
        packageManager = found[0];
        return packageManager;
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
            // Les autres paquets (services, bibliothèques) n'ont pas de nom sous une icône : label vide, sans le coût de
            // charger les ressources de chacun.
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

    // ---------------------------------------------------------------- presse-papiers

    /** Contenu entier du presse-papiers le temps d'un collage : une image ou un fichier copié n'est pas du texte. */
    private static volatile ClipData keptClip;

    /** ClipDescription.EXTRA_IS_SENSITIVE : posé par les gestionnaires de mots de passe (Android 13+). */
    private static boolean sensitive(ClipData clip) {
        PersistableBundle extras = clip.getDescription().getExtras();
        return extras != null && extras.getBoolean("android.content.extra.IS_SENSITIVE");
    }

    /** Un élément au moins est un fichier prêté par son application (image, document) : le shell ne peut pas le reposer. */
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
                // `set` colle un texte pendant que le contenu gardé attend : seul `restore` le rend, puis l'oublie.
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
                    // Android accepte puis vide le presse-papiers quand le contenu tient à un fichier que seule son
                    // application peut prêter : aucune erreur, il faut relire.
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
     * Appel d'IClipboard quelle que soit sa forme (selon la version : paquet, attribution, utilisateur, écran) : le
     * presse-papiers, puis le paquet appelant, null pour l'attribution, 0 pour l'utilisateur et l'écran par défaut.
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
                return snapshot(image, all);
            } catch (Throwable e) {
                return failure("Error: screen read failed (" + e + ")");
            } finally {
                lastScreen = System.currentTimeMillis();
            }
        }
    }

    /** Une lecture de l'écran : état, taille de l'affichage 0 et arbre. */
    private static final class View {
        String state;
        int rotation, width, height, count, overCount;
        byte[] nodes, over = new byte[0];
        String error;

        /** Même écran, à l'heure du dernier toucher près (elle avance toute seule). */
        boolean same(View other) {
            return error == null && other.error == null && rotation == other.rotation && width == other.width
                    && height == other.height && Arrays.equals(nodes, other.nodes) && Arrays.equals(over, other.over)
                    && steady(state).equals(steady(other.state));
        }

        private static String steady(String state) {
            return state == null ? "" : state.replaceAll("(?m)^.*lastUserActivityTime=.*$", "");
        }
    }

    /** all : l'arbre de toutes les fenêtres de l'affichage 0, pas seulement celle qui a le focus (écran partagé). */
    private static View view(boolean all) {
        View view = new View();
        Future<String> status = DUMPS.submit(NexusQuery::status);
        try {
            Object global = Class.forName("android.hardware.display.DisplayManagerGlobal").getMethod("getInstance")
                    .invoke(null);
            Display display = (Display) global.getClass().getMethod("getRealDisplay", int.class).invoke(global, 0);
            view.rotation = display.getRotation();
            Point size = new Point();
            display.getRealSize(size);
            view.width = size.x;
            view.height = size.y;
        } catch (Throwable e) {
            // taille inconnue : le PC repasse par uiautomator (limites non rognables)
        }
        ByteArrayOutputStream tree = new ByteArrayOutputStream();
        int[] count = {0};
        try {
            if (view.width <= 0 || view.height <= 0) {
                throw new IllegalStateException("display 0 size unknown");
            }
            AccessibilityNodeInfo root = connect().getRootInActiveWindow();
            if (root == null) {
                view.error = "ERROR: null root node returned by UiTestAutomationBridge.";
            } else {
                DataOutputStream out = new DataOutputStream(tree);
                List<AccessibilityNodeInfo> roots = all ? windowRoots() : new ArrayList<>();
                // La fenêtre active, déjà lue, même si Android ne l'a pas rendue avec les autres.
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
                    over(root, view);
                }
            }
        } catch (Throwable e) {
            view.error = "UI tree unavailable (" + e + ")";
            release();  // connexion douteuse : rouverte à la prochaine lecture, ou laissée à `uiautomator dump`
        }
        view.nodes = tree.toByteArray();
        view.count = count[0];
        try {
            view.state = status.get(STATUS_WAIT_MS, TimeUnit.MILLISECONDS);
        } catch (Exception e) {
            status.cancel(true);  // état absent : le PC refuse tout geste sur un écran dont il ignore le verrou
        }
        return view;
    }

    private static final int TYPE_APPLICATION = 1, TYPE_INPUT_METHOD = 2, TYPE_SYSTEM = 3, TYPE_SPLIT_SCREEN_DIVIDER = 5;
    private static final String SYSTEM_UI = "com.android.systemui";

    /**
     * Ce qui est posé sur la fenêtre active sans avoir le focus, de bas en haut : un menu ou des suggestions de
     * l'application, une bannière de notification, une bulle ou une vidéo flottante d'une autre application. Le clavier
     * n'y est pas (l'état dit sa zone), ni les barres du système, ni l'autre moitié d'un écran partagé. Sans ces fenêtres
     * plutôt que sans l'écran quand Android ne les donne pas.
     */
    private static void over(AccessibilityNodeInfo active, View view) {
        ByteArrayOutputStream tree = new ByteArrayOutputStream();
        int[] count = {0};
        try {
            DataOutputStream out = new DataOutputStream(tree);
            List<Object> windows = new ArrayList<>((List<?>) UiAutomation.class.getMethod("getWindows").invoke(connect()));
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
                // Du volet, les bannières seules : le reste n'est pas posé sur l'application.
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

    private static int number(Object window, String getter) {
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

    /** Racines des fenêtres affichées ; vide si Android ne les donne pas. */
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
     * L'écran et, à la demande, sa capture : l'arbre et l'état sont relus juste après la capture, avant la compression
     * (la partie longue), et l'image n'est rendue que si rien n'a bougé entre les deux.
     */
    private static byte[] snapshot(boolean image, boolean all) throws Exception {
        View view = view(all);
        Bitmap shot = null;
        String imageError = null;
        boolean moving = false;
        for (int attempt = 0; image && attempt < IMAGE_TRIES; attempt++) {
            try {
                shot = connect().takeScreenshot();
            } catch (Throwable e) {
                imageError = "screenshot failed (" + e + ")";
                break;
            }
            if (shot == null) {
                imageError = "no screenshot";
                break;
            }
            View after = view(all);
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
            // Sans perte : le PC noircit les codes, dessine les numéros puis réencode en WebP.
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
        // Les toasts vus jusqu'à cette lecture : le PC n'a pas à les redemander avant et après chaque geste.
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

    // Fils des lectures d'état : à part du pool des requêtes, qu'une lecture en attente d'une autre pourrait remplir.
    private static final ExecutorService DUMPS = Executors.newCachedThreadPool(task -> {
        Thread thread = new Thread(task);
        thread.setDaemon(true);
        return thread;
    });

    /** Les lignes utiles de l'état, demandées aux services eux-mêmes et en même temps (30 ms au lieu de 90 par `dumpsys`
     *  et grep, un processus chacun) ; la commande d'origine si un service ne répond pas ainsi. */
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
            // service sans dump direct : la commande, plus lente, dit la même chose
        }
        Process process = new ProcessBuilder("sh", "-c", STATUS_SH).redirectErrorStream(true).start();
        process.getOutputStream().close();
        return statusOutput(process);
    }

    private static final String[] POWER_LINES = {"mWakefulness=", "lastUserActivityTime="};
    private static final String[] WINDOW_LINES = {"mCurrentFocus=", "mFocusedApp=", "isKeyguardShowing=",
            "mShowingLockscreen=", "KeyguardShowing=", "mIsShowing=", "InsetsSource "};
    private static final String[] POSTURE_LINES = {"mCommittedState="};

    /** `dumpsys service args`, sans processus : le service écrit dans un tube, seules les lignes voulues sont gardées. */
    private static String dump(String service, String[] wanted, String... args) throws Exception {
        Object binder = Class.forName("android.os.ServiceManager").getMethod("getService", String.class)
                .invoke(null, service);
        if (binder == null) {
            return "";  // device_state n'existe pas sur les anciens Android ; power ou window absent garde la commande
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
            for (String line; (line = in.readLine()) != null; ) {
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
     * La capture en PNG sans perte, comprimée par bandes sur plusieurs cœurs : Bitmap.compress n'en prend qu'un et visait
     * une taille que la liaison ne demande pas. Un seul flux zlib : chaque bande finit sur un octet entier (SYNC_FLUSH).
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
                        at++;  // première ligne telle quelle
                        System.arraycopy(rgba, row, rows, at, stride);
                    } else {
                        rows[at++] = 2;  // différence avec la ligne du dessus : presque tout devient zéro
                        // Huit octets à la fois, sans retenue de l'un à l'autre : ce code tourne interprété au premier appel.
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

    /** Nœud puis enfants visibles, dans l'ordre et avec les valeurs d'AccessibilityNodeInfoDumper (`uiautomator dump`). */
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
            bounds = new Rect();  // hors de l'affichage : [0,0][0,0], comme getVisibleBoundsInScreen
        }
        out.writeInt(bounds.left);
        out.writeInt(bounds.top);
        out.writeInt(bounds.right);
        out.writeInt(bounds.bottom);
        // Profondeur et ordre de dessin : le PC sait quel élément est devant (il reçoit le toucher) et lequel est
        // derrière (une bannière sous la barre du bas n'est pas ce que l'appui touche).
        out.writeInt(depth);
        out.writeInt(node.getDrawingOrder());
        int children = node.getChildCount();
        for (int i = 0; i < children; i++) {
            AccessibilityNodeInfo child = node.getChild(i);
            // Compose marque parfois « non visible » le support d'une vue Android dont le contenu, lui, est affiché.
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

    /** État dit par l'application (« 50 % », « Lecture en cours »), sinon la position d'un curseur ou d'une jauge. */
    private static CharSequence state(AccessibilityNodeInfo node) {
        if (STATE_DESCRIPTION != null) {
            try {
                CharSequence said = (CharSequence) STATE_DESCRIPTION.invoke(node);
                if (said != null && said.length() > 0) {
                    return said;
                }
            } catch (ReflectiveOperationException e) {
                // état illisible : la position suffit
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

    /** Texte comme l'écrit `uiautomator dump` : vide pour null, caractères interdits en XML remplacés par un point. */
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
