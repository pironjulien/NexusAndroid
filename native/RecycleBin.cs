using System.Runtime.InteropServices;

namespace NexusAndroid;

/// <summary>The Recycle Bin of Windows, without a window.</summary>
internal static unsafe partial class RecycleBin
{
    private const uint Delete = 3;
    private const ushort Silent = 0x4, NoConfirmation = 0x10, AllowUndo = 0x40, NoErrorWindow = 0x400;
    [StructLayout(LayoutKind.Sequential)]
    private struct Operation
    {
        public nint Window;
        public uint Kind;
        public char* From;
        public char* To;
        public ushort Flags;
        public int Aborted;
        public nint Names;
        public char* Title;
    }
    [LibraryImport("shell32.dll")]
    private static partial int SHFileOperationW(ref Operation operation);
    /// <summary>False when the file is still there.</summary>
    public static bool Send(string path)
    {
        // A list of paths, ended by an empty one.
        fixed (char* from = Path.GetFullPath(path) + "\0")
        {
            var operation = new Operation { Kind = Delete, From = from, Flags = Silent | NoConfirmation | AllowUndo | NoErrorWindow };
            return SHFileOperationW(ref operation) == 0 && !File.Exists(path);
        }
    }
}
