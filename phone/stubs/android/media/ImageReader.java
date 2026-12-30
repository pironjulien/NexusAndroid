// Signatures d'Android pour la compilation seulement (jamais dans le dex : le téléphone fournit les vraies classes).
package android.media;

public class ImageReader implements AutoCloseable {
    public interface OnImageAvailableListener {
        void onImageAvailable(ImageReader reader);
    }
    public static ImageReader newInstance(int width, int height, int format, int maxImages) { throw new RuntimeException("stub"); }
    public android.view.Surface getSurface() { throw new RuntimeException("stub"); }
    public Image acquireLatestImage() { throw new RuntimeException("stub"); }
    public void setOnImageAvailableListener(OnImageAvailableListener listener, android.os.Handler handler) { throw new RuntimeException("stub"); }
    @Override public void close() { throw new RuntimeException("stub"); }
}
