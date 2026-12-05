namespace Lyrascale;

/// <summary>The category of an error reported by the native layer</summary>
/// <remarks>
/// The values match the native library's status codes and cross the native boundary, so new members can only be
/// added at the end
/// </remarks>
public enum TailscaleErrorCode
{
    /// <summary>A general failure; see the exception message for details</summary>
    Failed = 1,

    /// <summary>The native handle does not exist or has been closed</summary>
    InvalidHandle = 2,

    /// <summary>An argument passed to the native layer is invalid</summary>
    InvalidArgument = 3,

    /// <summary>The object was closed during the operation</summary>
    Closed = 4,

    /// <summary>The operation was canceled</summary>
    Canceled = 5,

    /// <summary>An unexpected internal error occurred in the native layer</summary>
    InternalError = 6,
}