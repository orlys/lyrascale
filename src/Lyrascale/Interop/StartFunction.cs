namespace Lyrascale.Interop;

/// <summary>啟動一個原生非同步操作</summary>
/// <param name="state">完成回呼帶回的狀態，是指向 <see cref="NativeOperation"/> 的 GCHandle</param>
/// <param name="operation">成功時寫入的操作控制代碼，用來取消</param>
/// <param name="error">失敗時寫入的錯誤訊息</param>
/// <returns>原生狀態碼</returns>
internal delegate int StartFunction(nint state, out long operation, out nint error);