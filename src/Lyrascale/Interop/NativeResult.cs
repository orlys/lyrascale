namespace Lyrascale.Interop;

using Lyrascale.Definitions;

using System.Globalization;

/// <summary>把原生狀態碼轉成 .NET 例外</summary>
/// <remarks>整個程式庫只在這裡轉換</remarks>
internal static class NativeResult
{
    /// <summary>狀態碼不是 <see cref="NativeAbi.Ok"/> 時拋出對應的例外</summary>
    /// <param name="status">原生函式回傳的狀態碼</param>
    /// <param name="message">原生端的錯誤訊息；<see langword="null"/> 或空字串時改用狀態碼組成訊息</param>
    /// <param name="objectName">寫進 <see cref="ObjectDisposedException"/> 的物件名稱</param>
    /// <param name="disposed">
    /// 擁有者是否已 Dispose，決定 <see cref="TailscaleErrorCode.Closed"/> 拋出的型別
    /// </param>
    /// <exception cref="OperationCanceledException">
    /// 原生端回報 <see cref="TailscaleErrorCode.Canceled"/>
    /// </exception>
    /// <exception cref="ObjectDisposedException">控制代碼已關閉，或擁有者已 Dispose 時物件被關閉</exception>
    /// <exception cref="TailscaleException">其他失敗</exception>
    public static void ThrowIfFailed(int status, string? message, string objectName, bool disposed)
    {
        if (status == NativeAbi.Ok)
        {
            return;
        }
        throw CreateException(status, message, objectName, disposed, CancellationToken.None);
    }

    /// <summary>把失敗的狀態碼轉成對應的例外</summary>
    /// <remarks>
    /// <see cref="TailscaleErrorCode.Canceled"/> 轉成 <see cref="OperationCanceledException"/>。
    /// <see cref="TailscaleErrorCode.InvalidHandle"/>，以及 <paramref name="disposed"/> 為
    /// <see langword="true"/> 時的 <see cref="TailscaleErrorCode.Closed"/>，轉成
    /// <see cref="ObjectDisposedException"/>。其他狀態碼轉成 <see cref="TailscaleException"/>，
    /// 未定義的數值視為 <see cref="TailscaleErrorCode.InternalError"/>
    /// </remarks>
    /// <param name="status">原生函式回傳的狀態碼，不能是 <see cref="NativeAbi.Ok"/></param>
    /// <param name="message">原生端的錯誤訊息；<see langword="null"/> 或空字串時改用狀態碼組成訊息</param>
    /// <param name="objectName">寫進 <see cref="ObjectDisposedException"/> 的物件名稱</param>
    /// <param name="disposed">擁有者是否已 Dispose</param>
    /// <param name="cancellationToken">寫進取消例外的取消權杖</param>
    /// <returns>對應狀態碼的例外</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="status"/> 是 <see cref="NativeAbi.Ok"/>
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
            : string.Create(CultureInfo.InvariantCulture, $"原生程式庫回報狀態碼 {status}");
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