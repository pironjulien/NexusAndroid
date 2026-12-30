// Signatures d'Android pour la compilation seulement (jamais dans le dex : le téléphone fournit les vraies classes).
package android.content;

public abstract class Context {
    public abstract String getPackageName();
    public abstract Context getApplicationContext();
    public String getOpPackageName() { throw new RuntimeException("stub"); }
    public AttributionSource getAttributionSource() { throw new RuntimeException("stub"); }
}
