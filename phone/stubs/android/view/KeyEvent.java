// Signatures d'Android pour la compilation seulement (jamais dans le dex : le téléphone fournit les vraies classes).
package android.view;

public class KeyEvent extends InputEvent {
    public KeyEvent(long downTime, long eventTime, int action, int code, int repeat, int metaState, int deviceId, int scancode, int flags, int source) { throw new RuntimeException("stub"); }
    public static int keyCodeFromString(String symbolicName) { throw new RuntimeException("stub"); }
}
