namespace Lyrascale.Interop;

using System.Runtime.InteropServices;

/// <summary>A native connection handle</summary>
internal sealed class ConnectionHandle : SafeHandle
{
    public ConnectionHandle()
        : base(nint.Zero, ownsHandle: true)
    {
    }

    public override bool IsInvalid
    {
        get
        {
            return handle == nint.Zero;
        }
    }

    protected override bool ReleaseHandle()
    {
        NativeMethods.ConnectionClose(handle);
        return true;
    }
}