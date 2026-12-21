// Signatures d'Android pour la compilation seulement (jamais dans le dex : le téléphone fournit les vraies classes).
package android.os;

public final class Looper {
    public static void prepare() { throw new RuntimeException("stub"); }
    public static void prepareMainLooper() { throw new RuntimeException("stub"); }
}
