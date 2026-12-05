namespace Lyrascale.Interop;

using System.Runtime.InteropServices;

/// <summary>原生 UDP 通訊端控制代碼</summary>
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