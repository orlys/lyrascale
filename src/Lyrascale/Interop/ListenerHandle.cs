namespace Lyrascale.Interop;

using System.Runtime.InteropServices;

/// <summary>原生接聽程式控制代碼</summary>
internal sealed class ListenerHandle : SafeHandle
{
    public ListenerHandle()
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
        NativeMethods.ListenerClose(handle);
        return true;
    }
}