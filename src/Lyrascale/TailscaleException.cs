namespace Lyrascale;

/// <summary>原生層回報失敗時拋出的例外</summary>
public sealed class TailscaleException : Exception
{
    /// <summary>以錯誤類別與訊息建立例外</summary>
    /// <param name="errorCode">原生層回報的錯誤類別</param>
    /// <param name="message">錯誤訊息</param>
    public TailscaleException(TailscaleErrorCode errorCode, string message)
        : base(message)
    {
        ErrorCode = errorCode;
    }

    /// <summary>原生層回報的錯誤類別</summary>
    public TailscaleErrorCode ErrorCode { get; }
}