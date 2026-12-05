namespace Lyrascale;

/// <summary>建立 <see cref="TailscaleServer"/> 時使用的設定</summary>
/// <remarks>設定只在建立節點時寫入原生層，之後修改這個物件不會影響已建立的節點</remarks>
public sealed class TailscaleServerOptions
{
    private const int MAX_HOSTNAME_LENGTH = 63;

    /// <summary>節點狀態目錄，內含節點的私密金鑰</summary>
    /// <remarks>
    /// <see langword="null"/> 時，<see cref="Ephemeral"/> 的節點在啟動時建立權限只限目前使用者的臨時目錄，
    /// tsnet 關閉後刪除；處理序當掉時會留下來。其他節點使用本機應用程式資料目錄下的
    /// <c>lyrascale/</c> 加上小寫的 <see cref="Hostname"/>：Windows 是 <c>%LocalAppData%</c>，
    /// Linux 是 <c>$XDG_DATA_HOME</c> 或 <c>~/.local/share</c>，macOS 是 <c>~/Library/Application Support</c>
    /// </remarks>
    public string? StateDirectory { get; set; }

    /// <summary>向 control server 回報的主機名稱，也就是節點在 tailnet 上的裝置名稱</summary>
    /// <remarks>
    /// 只能用英文字母、數字與連字號，最多 63 個字元，開頭與結尾不能是連字號。
    /// 沒設 <see cref="StateDirectory"/> 時也用來命名狀態目錄，所以同一個使用者的不同應用程式要用不同的名稱
    /// </remarks>
    public required string Hostname { get; set; } = default!;

    /// <summary>建立節點用的 auth key</summary>
    /// <remarks>
    /// 節點已有保存的狀態時不會使用。<see langword="null"/> 時，tsnet 會改讀環境變數
    /// <c>TS_AUTHKEY</c> 或 <c>TS_AUTH_KEY</c>，也會讀 <c>TS_CLIENT_SECRET</c>。
    /// OAuth client secret 需要 <c>AdvertiseTags</c>，本套件不能設定，所以環境裡有
    /// <c>TS_CLIENT_SECRET</c> 時，即使有保存的狀態，啟動也會失敗
    /// </remarks>
    public string? AuthKey { get; set; }

    /// <summary>control server 網址</summary>
    /// <remarks>
    /// <see langword="null"/> 時，tsnet 會改讀環境變數 <c>TS_CONTROL_URL</c>，沒有才用 Tailscale 的預設值
    /// </remarks>
    public Uri? ControlUrl { get; set; }

    /// <summary>是否以 ephemeral 節點註冊</summary>
    /// <remarks>
    /// 節點關閉時會登出。<see cref="AuthKey"/> 也要是 ephemeral 的 auth key，裝置才會從 tailnet 移除；
    /// 用一般的 auth key 時，裝置會留在清單上，金鑰卻已過期
    /// </remarks>
    public bool Ephemeral { get; set; }

    /// <summary>接收 tsnet 日誌的委派</summary>
    /// <remarks>
    /// <see langword="null"/> 時丟棄日誌。委派在背景執行緒上依序被呼叫，可以呼叫同一個節點；
    /// 積壓超過 1024 則時丟棄新的日誌；委派丟出的例外會被忽略
    /// </remarks>
    public Action<string>? Log { get; set; }

    /// <summary>是否把 tsnet 的日誌上傳到 Tailscale（log.tailscale.com）</summary>
    /// <remarks>
    /// 預設為 <see langword="false"/>。tsnet 只能整個處理序一起關閉上傳：處理序裡只要有一個節點沒有開啟，啟動之後
    /// 所有節點都不再上傳，也無法重新開啟。環境變數 <c>TS_NO_LOGS_NO_SUPPORT=true</c> 同樣會關閉上傳。tailnet 要求
    /// network flow log 時，關閉上傳的節點會被停止
    /// </remarks>
    public bool UploadLogs { get; set; }

    internal void Validate()
    {
        if (StateDirectory is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(StateDirectory, nameof(StateDirectory));
        }
        ArgumentException.ThrowIfNullOrWhiteSpace(Hostname, nameof(Hostname));
        if (!IsDnsLabel(Hostname))
        {
            throw new ArgumentException(
                "Hostname 只能用英文字母、數字與連字號，最多 63 個字元，開頭與結尾不能是連字號",
                nameof(Hostname));
        }
        if (AuthKey is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(AuthKey, nameof(AuthKey));
        }
        if (ControlUrl is { IsAbsoluteUri: false })
        {
            throw new ArgumentException("ControlUrl 必須是絕對網址", nameof(ControlUrl));
        }
    }

    // ephemeral 節點沒設時回傳 null，由原生層建立臨時目錄
    internal string? ResolveStateDirectory()
    {
        if (StateDirectory is not null || Ephemeral)
        {
            return StateDirectory;
        }
        // DoNotVerify：目錄還不存在時也回傳路徑，tsnet 啟動時會建立
        var root = Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.DoNotVerify);
        if (root.Length == 0)
        {
            // 空字串會讓 Path.Combine 得到相對路徑，私鑰就落到工作目錄
            throw new InvalidOperationException("找不到目前使用者的本機應用程式資料目錄，請設定 StateDirectory");
        }
        return Path.Combine(root, "lyrascale", Hostname.ToLowerInvariant());
    }

    // 用來命名狀態目錄，所以不能含路徑字元
    private static bool IsDnsLabel(string value)
    {
        if (value.Length > MAX_HOSTNAME_LENGTH || value[0] == '-' || value[^1] == '-')
        {
            return false;
        }
        foreach (var character in value)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character != '-')
            {
                return false;
            }
        }
        return true;
    }
}