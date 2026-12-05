namespace Lyrascale;

/// <summary>原生層回報的錯誤類別</summary>
/// <remarks>數值與原生程式庫的狀態碼一致並跨越原生邊界，只能在尾端新增成員</remarks>
public enum TailscaleErrorCode
{
    /// <summary>一般失敗，細節見例外訊息</summary>
    Failed = 1,

    /// <summary>原生控制代碼不存在或已關閉</summary>
    InvalidHandle = 2,

    /// <summary>傳給原生層的參數不正確</summary>
    InvalidArgument = 3,

    /// <summary>物件在操作期間被關閉</summary>
    Closed = 4,

    /// <summary>操作被取消</summary>
    Canceled = 5,

    /// <summary>原生層發生未預期的內部錯誤</summary>
    InternalError = 6,
}