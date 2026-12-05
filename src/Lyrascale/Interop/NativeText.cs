namespace Lyrascale.Interop;

using System.Runtime.InteropServices;

/// <summary>Reads a UTF-8 string allocated by the native side and hands it back to the native side to free</summary>
internal static class NativeText
{
    public static string? Take(nint pointer)
    {
        if (pointer == nint.Zero)
        {
            return null;
        }
        try
        {
            return Marshal.PtrToStringUTF8(pointer);
        }
        finally
        {
            NativeMethods.Free(pointer);
        }
    }
}