namespace Lyrascale.Interop;

using System.Runtime.InteropServices;

/// <summary>讀取原生端配置的 UTF-8 字串並交還給原生端釋放</summary>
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