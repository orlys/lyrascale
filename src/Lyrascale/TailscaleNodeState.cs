namespace Lyrascale;

/// <summary>節點目前的狀態</summary>
/// <remarks>
/// 原生層把 tsnet 的狀態逐一對應到這些成員；數值跨越原生邊界，只能在尾端新增成員
/// </remarks>
public enum TailscaleNodeState
{
    /// <summary>節點還沒啟動</summary>
    NoState = 1,

    /// <summary>需要登入；沒有 auth key 也沒有保存的狀態時，登入網址會寫到日誌</summary>
    NeedsLogin = 2,

    /// <summary>tailnet 開了裝置核准，等管理員核准這個節點</summary>
    NeedsMachineAuth = 3,

    /// <summary>已登入但沒有連線，例如 tailnet 要求 network flow log 而節點沒有上傳日誌</summary>
    Stopped = 4,

    /// <summary>已登入，正在連線</summary>
    Starting = 5,

    /// <summary>已連上 tailnet</summary>
    Running = 6,
}