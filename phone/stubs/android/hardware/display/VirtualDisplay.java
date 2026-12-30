// Signatures d'Android pour la compilation seulement (jamais dans le dex : le téléphone fournit les vraies classes).
package android.hardware.display;

public final class VirtualDisplay {
    public android.view.Display getDisplay() { throw new RuntimeException("stub"); }
    public void release() { throw new RuntimeException("stub"); }
}
