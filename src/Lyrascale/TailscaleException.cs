namespace Lyrascale;

/// <summary>The exception thrown when the native layer reports a failure</summary>
public sealed class TailscaleException : Exception
{
    /// <summary>Creates an exception with an error category and a message</summary>
    /// <param name="errorCode">The error category reported by the native layer</param>
    /// <param name="message">The error message</param>
    public TailscaleException(TailscaleErrorCode errorCode, string message)
        : base(message)
    {
        ErrorCode = errorCode;
    }

    /// <summary>The error category reported by the native layer</summary>
    public TailscaleErrorCode ErrorCode { get; }
}