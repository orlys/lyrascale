namespace Lyrascale.Interop;

using Lyrascale.Definitions;

using System.Globalization;

/// <summary>Converts native status codes to .NET exceptions</summary>
/// <remarks>This is the only place in the library that does the conversion</remarks>
internal static class NativeResult
{
    /// <summary>Throws the corresponding exception when the status code is not <see cref="NativeAbi.Ok"/></summary>
    /// <param name="status">The status code returned by the native function</param>
    /// <param name="message">
    /// The native error message; when <see langword="null"/> or empty, a message is built from the status code
    /// </param>
    /// <param name="objectName">The object name written into <see cref="ObjectDisposedException"/></param>
    /// <param name="disposed">
    /// Whether the owner has been disposed, which decides the exception type thrown for
    /// <see cref="TailscaleErrorCode.Closed"/>
    /// </param>
    /// <exception cref="OperationCanceledException">
    /// The native side reported <see cref="TailscaleErrorCode.Canceled"/>
    /// </exception>
    /// <exception cref="ObjectDisposedException">
    /// The handle is closed, or the object was closed after the owner was disposed
    /// </exception>
    /// <exception cref="TailscaleException">Any other failure</exception>
    public static void ThrowIfFailed(int status, string? message, string objectName, bool disposed)
    {
        if (status == NativeAbi.Ok)
        {
            return;
        }
        throw CreateException(status, message, objectName, disposed, CancellationToken.None);
    }

    /// <summary>Converts a failure status code to the corresponding exception</summary>
    /// <remarks>
    /// <see cref="TailscaleErrorCode.Canceled"/> becomes <see cref="OperationCanceledException"/>.
    /// <see cref="TailscaleErrorCode.InvalidHandle"/>, and <see cref="TailscaleErrorCode.Closed"/> when
    /// <paramref name="disposed"/> is <see langword="true"/>, become
    /// <see cref="ObjectDisposedException"/>. Other status codes become <see cref="TailscaleException"/>,
    /// and undefined values are treated as <see cref="TailscaleErrorCode.InternalError"/>
    /// </remarks>
    /// <param name="status">The status code returned by the native function; cannot be <see cref="NativeAbi.Ok"/></param>
    /// <param name="message">
    /// The native error message; when <see langword="null"/> or empty, a message is built from the status code
    /// </param>
    /// <param name="objectName">The object name written into <see cref="ObjectDisposedException"/></param>
    /// <param name="disposed">Whether the owner has been disposed</param>
    /// <param name="cancellationToken">The cancellation token written into the cancellation exception</param>
    /// <returns>The exception that corresponds to the status code</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="status"/> is <see cref="NativeAbi.Ok"/>
    /// </exception>
    public static Exception CreateException(
        int status,
        string? message,
        string objectName,
        bool disposed,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(status, NativeAbi.Ok);
        var errorCode = Enum.IsDefined((TailscaleErrorCode)status)
            ? (TailscaleErrorCode)status
            : TailscaleErrorCode.InternalError;
        var detail = message is { Length: > 0 }
            ? message
            : string.Create(CultureInfo.InvariantCulture, $"The native library reported status code {status}");
        return errorCode switch
        {
            TailscaleErrorCode.Canceled =>
                new OperationCanceledException(detail, cancellationToken),
            TailscaleErrorCode.InvalidHandle => new ObjectDisposedException(objectName, detail),
            TailscaleErrorCode.Closed when disposed =>
                new ObjectDisposedException(objectName, detail),
            _ => new TailscaleException(errorCode, detail),
        };
    }
}