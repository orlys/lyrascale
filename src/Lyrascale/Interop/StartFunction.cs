namespace Lyrascale.Interop;

/// <summary>Starts a native asynchronous operation</summary>
/// <param name="state">
/// The state that the completion callback passes back: a GCHandle that points to the <see cref="NativeOperation"/>
/// </param>
/// <param name="operation">The operation handle written on success, used for cancellation</param>
/// <param name="error">The error message written on failure</param>
/// <returns>The native status code</returns>
internal delegate int StartFunction(nint state, out long operation, out nint error);