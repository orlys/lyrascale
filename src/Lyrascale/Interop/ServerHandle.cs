namespace Lyrascale.Interop;

using System.Runtime.InteropServices;

/// <summary>A native node handle</summary>
internal sealed class ServerHandle : SafeHandle
{
    public ServerHandle()
        : base(nint.Zero, ownsHandle: true)
    {
    }

    /// <summary>When <see langword="true"/>, releasing returns only after tsnet has actually shut down</summary>
    /// <remarks>
    /// Stays <see langword="false"/> when the handle is released only by the finalizer, so the finalizer thread
    /// is not blocked
    /// </remarks>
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