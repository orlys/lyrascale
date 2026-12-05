namespace Lyrascale.Interop;

using System.Runtime.InteropServices;

/// <summary>原生節點控制代碼</summary>
internal sealed class ServerHandle : SafeHandle
{
    public ServerHandle()
        : base(nint.Zero, ownsHandle: true)
    {
    }

    /// <summary>為 <see langword="true"/> 時，釋放會等 tsnet 真正關閉才傳回</summary>
    /// <remarks>只經由完成項釋放時維持 <see langword="false"/>，不阻塞完成項執行緒</remarks>
    public bool WaitOnRelease { get; set; }

    public override bool IsInvalid
    {
        get
        {
            return handle == nint.Zero;
        }
    }

    protected override bool ReleaseHandle()
    {
        NativeMethods.ServerClose(handle, WaitOnRelease ? 1 : 0);
        NativeRuntime.UnregisterLog(handle);
        return true;
    }
}