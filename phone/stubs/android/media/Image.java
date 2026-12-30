// Signatures d'Android pour la compilation seulement (jamais dans le dex : le téléphone fournit les vraies classes).
package android.media;

public abstract class Image implements AutoCloseable {
    public abstract Plane[] getPlanes();
    @Override public abstract void close();
    public abstract static class Plane {
        public abstract int getRowStride();
        public abstract int getPixelStride();
        public abstract java.nio.ByteBuffer getBuffer();
    }
}
