// Signatures d'Android pour la compilation seulement (jamais dans le dex : le téléphone fournit les vraies classes).
package android.os;

public final class SystemClock {
    public static long uptimeMillis() { throw new RuntimeException("stub"); }
    public static void sleep(long ms) { throw new RuntimeException("stub"); }
}
