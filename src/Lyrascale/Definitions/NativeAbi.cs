namespace Lyrascale.Definitions;

/// <summary>原生程式庫 <c>lyrascale_native</c> 的 C ABI 常數</summary>
internal static class NativeAbi
{
    /// <summary>原生程式庫的名稱，不含平台的前置詞與副檔名</summary>
    /// <remarks>
    /// 執行階段依平台載入 <c>lyrascale_native.dll</c>、<c>liblyrascale_native.so</c> 或
    /// <c>liblyrascale_native.dylib</c>。名稱是 ABI 的一部分：<c>Lyrascale.Native.goproj</c> 的
    /// <c>AssemblyName</c> 與套件的 <c>runtimes/</c> 都用它，改名要一起改
    /// </remarks>
    public const string LibraryName = "lyrascale_native";

    /// <summary>原生函式成功時回傳的狀態碼</summary>
    /// <remarks>
    /// 其他狀態碼的數值與 <see cref="TailscaleErrorCode"/> 一致。只有回傳這個值時才能讀 out 參數；
    /// 非同步函式也只有回傳這個值時才會回呼，而且恰好一次
    /// </remarks>
    public const int Ok = 0;
}