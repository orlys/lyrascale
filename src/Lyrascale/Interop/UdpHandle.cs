namespace Lyrascale.Interop;

using System.Runtime.InteropServices;

/// <summary>A native UDP socket handle</summary>
internal sealed class UdpHandle : SafeHandle
{
    public UdpHandle()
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
        NativeMethods.UdpClose(handle);
        return true;
    }
}