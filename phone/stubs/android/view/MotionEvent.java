// Signatures d'Android pour la compilation seulement (jamais dans le dex : le téléphone fournit les vraies classes).
package android.view;

public final class MotionEvent extends InputEvent {
    public static final class PointerProperties {
        public int id;
        public int toolType;
    }
    public static final class PointerCoords {
        public float x;
        public float y;
        public float pressure;
        public float size;
    }
    public static MotionEvent obtain(long downTime, long eventTime, int action, int pointerCount, PointerProperties[] pointerProperties, PointerCoords[] pointerCoords, int metaState, int buttonState, float xPrecision, float yPrecision, int deviceId, int edgeFlags, int source, int flags) { throw new RuntimeException("stub"); }
}
