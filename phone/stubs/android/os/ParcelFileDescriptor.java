// Signatures d'Android pour la compilation seulement (jamais dans le dex : le téléphone fournit les vraies classes).
package android.os;

public class ParcelFileDescriptor implements java.io.Closeable {
    public static ParcelFileDescriptor[] createPipe() throws java.io.IOException { throw new RuntimeException("stub"); }
    public java.io.FileDescriptor getFileDescriptor() { throw new RuntimeException("stub"); }
    public void close() throws java.io.IOException { throw new RuntimeException("stub"); }
    public static class AutoCloseInputStream extends java.io.FileInputStream {
        public AutoCloseInputStream(ParcelFileDescriptor pfd) { super(new java.io.FileDescriptor()); }
    }
}
