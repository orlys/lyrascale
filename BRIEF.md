# lyrascale — 交接摘要（BRIEF）

> 給接手的工作階段：現況、實測過什麼、哪些還沒驗證、刻意沒做什麼。架構、指令、原生 ABI 的規則與
> 發佈流程見 AGENTS.md。最後更新 2026-12-06。

## 現況

- 把 Tailscale 節點（Go 的 `tailscale.com/tsnet` v1.106.4）內嵌進 .NET 10 處理序的 SDK，套件 ID `Lyrascale`。
  非官方套件，與 Tailscale Inc. 無關。存放庫 `github.com/orlys/lyrascale`（公開），分支 `main`。
- nuget.org 上只列出 1.106.4.2（2026-12-06 發佈）；1.104.7、1.104.7.1、1.106.4.1 已 unlist。
- git 歷史在 2026-12-06 壓成單一 commit，已發佈套件的 nuspec 記的 commit 不在存放庫裡。
- 公開 API：`TailscaleServer`（`UpAsync`、`GetIPAddresses`、`GetStateAsync`、`WhoIsAsync`、
  `ConnectAsync`、`Listen`、`BindUdp`、`CreateHttpHandler`、`Dispose`、`DisposeAsync`）、
  `TailscaleListener`、`TailscaleConnection`（`Stream`）、`TailscaleUdpSocket`、`TailscaleIdentity`、
  `TailscaleNodeState`、`TailscaleException`、`TailscaleErrorCode`、`TailscaleServerOptions`。
- 四個平台：win-x64、linux-x64、linux-arm64、osx-arm64。原生檔放在同一個 nupkg 的
  `runtimes/<rid>/native/`，檔名是 `lyrascale_native`。不能叫 `lyrascale`，因為 Windows 檔名
  不分大小寫，會蓋掉受控的 `Lyrascale.dll`。

## 設計決定

- **CET。** Windows 上套件預設關閉 CET（使用者決定），代價是使用者的執行檔少了硬體堆疊保護。
- **Proxy。** `CreateHttpHandler` 不用系統 proxy：系統 proxy 到不了 tailnet，送往 tailnet 的請求還會外流。
- **狀態目錄。** 沒設 `StateDirectory` 的非 ephemeral 節點用 `LocalApplicationData/lyrascale/<小寫主機名稱>`。
  不用 `os.UserConfigDir()`：它在 Windows 是 Roaming，網域的漫遊設定檔會把私鑰同步到別台機器。
  從 1.104.7.1 升級的節點會變成新身分，不自動遷移；要沿用就把 `StateDirectory` 設成舊的 `tsnet-<主機名稱>`。
- **CI。** GitHub Actions 只在 main、送往 main 的 PR、`v*` 標記或手動觸發時執行；其他分支在自架的
  GitLab 測（存放庫還是私有時，2026-11 的免費額度被除錯分支用完過）。
- **授權。** 本專案 BSD-3-Clause（`LICENSE.md`）。`THIRD_PARTY_NOTICES.md` 保留上游 libtailscale 的授權文字。
  套件的 `licenses/` 收的是四個平台連結的全部 Go 模組授權，用 go-licenses 逐平台收集後合併。

## 驗證紀錄

| 項目 | 結果 |
|---|---|
| 打包 | nupkg 壓縮後 35 MB；原生檔未壓縮約 20–25 MB／平台。用 CI 產出的 nupkg 建取用端專案（另開 `NUGET_PACKAGES` 快取），在 win-x64 上載入原生檔、呼叫、Dispose 都正常；預設執行檔呼叫 `UpAsync` 不崩潰。1.106.4.1 發佈後從 nuget.org 還原，在 win-x64 建節點、查狀態、Dispose 正常 |
| live 測試 | win-x64，用 Ephemeral 且 Reusable 的 auth key：tsnet 1.104.1（2026-11-24）與 1.104.7（2026-11-26）都通過。WhoIs 查自己的位址，回傳 MagicDNS 完整名稱（結尾有句點）與登入名稱；關閉後本機的 `tailscale status` 已看不到這個節點。1.106.4 還沒跑 |
| 真實 tailnet 的 UDP | 2026-11-24 在 win-x64（tsnet 1.104.1）：同一台機器的兩個 ephemeral 節點互傳，走直連。IPv4 0–65507 位元組內容一致；IPv6 1200 以下一致，1280 以上收不到。各 200 次來回沒有遺失。第一個 IPv4 資料包等了 5 秒、送 6 次才通 |
| UDP 不外流 | 2026-11-24 在 win-x64 實測：用 tailnet 的 UDP 通訊端送到 127.0.0.1、區網 IP、本機真實 Tailscale IP 都收不到；對照組收得到 |
| HttpClient 與 proxy | 四個平台都有測試：HTTP、HTTPS、獨立的預設執行檔、系統 proxy 不影響連線、經由 tailnet 上的 proxy、control 走 `HTTP_PROXY` |
| HttpClient 連 tailnet 以外 | 2026-12-06：`CreateHttpHandler` 的處理常式不限制目的地。連本機 `127.0.0.1` 與 `localhost` 的 HTTP 伺服器都成功，伺服器看到的來源是 loopback，代表連線直接從本機網路出去，不經 tailnet（`HttpOutsideTailnetTests` 在四個平台通過）。名稱解析在 Go 端，不經 .NET 的 `Dns`：testcontrol 沒有 DNS 設定，`localhost` 退回本機的 resolver 解析；對等節點的名稱（`first`）由 MagicDNS 解析。解析不到的名稱約 20 ms 就丟 `HttpRequestException`，內層 `TailscaleException`（`Failed`，訊息如 `lookup <名稱>.: no such host`；有點的名稱當成絕對名稱，所以結尾多一個點），不會卡住。`https://www.google.com/` 在 win-x64 回 200（約 0.3 秒，手動設 `LYRASCALE_INTERNET_TESTS` 才跑）。對照 tsnet 1.106.4 原始碼：名稱經 `Server.LookupIP`，依 tailnet 的 DNS 設定（MagicDNS、搜尋網域、split DNS、全域 DNS 伺服器）解析，設定沒涵蓋時退回本機 resolver；位址屬於對等節點或節點接受的子網路路由（`PeerForIP`）時走 netstack，否則走 `SystemDial`。tsnet 只在 Windows 上預設接受子網路路由（`DefaultRouteAll`），本套件沒有開關 |
| glibc | CI 成品：linux-x64 需要 2.3.2、linux-arm64 需要 2.17，在 glibc 2.28 的容器裡載入成功 |
| Orikago 建置 | Orikago 的 publish 產物與直接 `go build` 逐位元組相同（osx-arm64、linux-x64、linux-arm64）。Orikago 的 `GoBuildCommand` 包一個在 almalinux 8 容器裡執行 go build 的指令碼，產物與 `build-linux.sh` 逐位元組相同 |
| Visual Studio | VS 18.11.3：MSBuild 與 `devenv /Rebuild` 都建得出 goproj |
| Linux 訊號 | 修正前：GC 壓力 3/3 崩潰、除以零崩潰（核心 7.0）。修正後：整套測試在 linux-x64（核心 6.8、7.0）、linux-arm64、osx-arm64 各 15 回合全過；產品版在 linux-x64、linux-arm64 跑 60 秒 GC 壓力各 3 次，以及除以零與 null 參考交錯各 3 次都正常，核心沒有溢位紀錄 |
| Linux 的 GC 與 NullReference | 只載入 Go 執行階段、GC 加 NullReferenceException：修正前 arm64 10/10、x64 4/10 崩潰，不載入 Go 時 0/9。修正後 x64、arm64、macOS 各負載組合各 8 回合全過；`RuntimeTests` 新的測試修正前兩個 Linux 都崩潰，修正後四個平台全過 |
| Linux 的其他訊號 | 對單一執行緒狂送 SIGWINCH 15 秒，各 5 回合：載入前註冊的處理常式加 NullReferenceException，修正前 x64、arm64 都 5/5 崩潰，不載入 Go 時 0/5；載入後註冊的處理常式加呼叫原生檔，修正前 arm64 5/5、x64 0/5。修正後全部 0/5，Go 的執行緒都擋著這些訊號；`HostProcessTests` 新的測試修正前兩個 Linux 都崩潰，修正後四個平台全過。GitHub 的 EPYC 9V74（AVX-512）上，沒有 Go 的 .NET 對丟 NullReferenceException 的執行緒狂送 SIGWINCH 也 5/5 崩潰（EPYC 7763 0/5），呼叫原生檔的情境 0/5。Intel 的 AVX-512 機器（Xeon 8573C、6975P-C）同樣崩潰，換成 64 KB 的備用堆疊後都 0/5，回報為 dotnet/runtime#138394；測試因此改成檢查 SA_ONSTACK 已拿掉，不再對丟例外的執行緒送訊號。Go 的 init 函式跑完前的那次呼叫沒有遮蔽，修正前 arm64 測得到，修正後四個平台全過 |
| Windows CET | GitHub 的 windows-latest（EPYC 7763、9V45），每回合啟動兩次執行檔：CET 開啟 240 回合失敗 15 次，關閉 240 回合 0 次；改名前的版本 180 回合失敗 9 次。`dotnet.exe` 沒有啟用 CET，用 `dotnet app.dll` 執行不受影響 |
| macOS 例外處理 | Mac mini M6（macOS 27），2026-11-26：未修正時 `RuntimeTests` 與整套測試各 10 回合，20 回合全部崩潰；修正後 20 回合全過 |
| macOS 傳輸速率 | Mac mini M6，同處理序兩個節點、TCP 傳 1 GiB：修正後 137.7 MB/s（3 次），拿掉修正 139.5–141.6 MB/s（另一次 87），量不到差別 |
| NativeAOT | win-x64（GitHub）、linux-x64、linux-arm64、osx-arm64：壓力程式（GC、受控例外、Go 的 nil 解參考、原生呼叫、TCP）20–30 秒正常；AOT 編的 Host 跑 `HostProcessTests` 全過，Windows 上也關閉 CET。linux-x64 與 macOS 的 runner 要加 `-p:NuGetAudit=false`：它們的 ILCompiler 10.0.12 有 NU1903 |
| 偵錯工具 | netcoredbg 3.2.0，節點上線後的中斷點：Windows、macOS 停住、繼續後壓力程式正常結束。Linux 也停得住，但結束碼是 1；不載入原生檔的程式在同一環境也是 1，原因不明 |
| AVX-512 | GitHub 的 EPYC 9V74（Windows 與 Linux）有 AVX-512，整套測試通過；AMX 沒測 |
| DERP 中繼 | `TS_DEBUG_ALWAYS_USE_DERP=true`，處理序內的 DERP：整合測試 74/76。UDP 一次送超過 32 個封包會掉（100 個收到約一半），超過約 40 KB 的資料包大多收不到；derpserver 每個用戶端的佇列預設 32 |
| UDP 傳送緩衝區 | 接收端不讀時連送 5 萬個 1200 位元組的資料包，最久 35 ms，沒有卡住；接收端只留約 181 個，其餘丟棄 |
| PAC | GitHub windows-latest（Windows Server 2025）：系統的 PAC 網址設好、直接指定那個網址時 WinHTTP 也會用；但 tailscale 的兩種旗標（有無 ALLOW_AUTOCONFIG）都回 12180，有無資訊清單的處理序都沒用到 PAC |

## 仍待確認的假設

- **Windows 的偶發崩潰。** 2026-12-05 發佈 1.106.4.2 的第一次 CI，win-x64 的 testhost 沒有任何輸出就崩潰
  （Go 與 .NET 都沒印錯誤），依測試順序推定在 `HostProcessTests.CreateHttpHandler_InDefaultExecutable_ReturnsBodyFromTailnetPeer`：
  第 11 個節點註冊後不到 1 秒。之後同樣的測試都沒再崩潰：本機 125 回合、GitLab 的 Windows runner 60 回合、
  GitHub windows-latest 約 1780 回合（20 台平行跑 CI 的 `dotnet test Lyrascale.slnx`，CPU 多是 AMD EPYC
  7763、9V74、9V45，少數 Intel Xeon 8573C）。testhost 在每台 runner 上都沒開陰影堆疊，排除 CET。原因未明。
  CI 現在會在崩潰時上傳 dump（成品 `crash-win-x64`）：GitHub 的 runner 以 `SEM_NOGPFAULTERRORBOX` 執行
  處理序，WER 原本不寫 dump，所以測試步驟先把 error mode 設回 0，另外開 .NET 的 createdump。
  windows-latest 有 cdb（`C:\Program Files (x86)\Windows Kits\10\Debuggers\x64\cdb.exe`），本機沒有。

- **日誌上傳。** tsnet 預設把日誌上傳到 log.tailscale.com；本套件預設關閉（rules 085），
  `TailscaleServerOptions.UploadLogs` 為 `true` 才上傳。tsnet 只有整個處理序的開關（`envknob.SetNoLogsNoSupport`），
  所以只要有一個節點在關閉的情況下啟動，處理序裡的節點都不再上傳。`HostProcessTests` 在沒有設環境變數的
  執行檔裡確認連嘗試都沒有（會上傳時，測試 proxy 會看到 `CONNECT log.tailscale.com:443`）。要求 network flow log
  的 tailnet 會停止不上傳的節點，沒有在真實 tailnet 上驗證。
- **訊號處理。** .NET 官方不支援在同一個處理序裡執行 Go 執行階段（dotnet/runtime#110368）。
  Linux 已用 `signal_linux.c` 補救；NativeAOT、netcoredbg 與 AVX-512 測過（見驗證紀錄），
  AMX 的機器、Visual Studio 等其他偵錯工具與 Alpine（不支援 musl）沒有測。
  SIGCHLD 沒有補（2026-11-26 評估）：Go 在自己的執行緒（以及 .NET 執行緒第一次跑 Go 程式碼時）
  一定解除它的遮蔽，這寫在 Go 的訊號表裡；SIGCHLD 的處理常式若在載入原生檔之後才註冊，
  原生檔也攔不到。所以 SIGCHLD 仍可能落在 goroutine 的堆疊上。核心先交給主執行緒，
  主執行緒正在跑 Go 程式碼時才輪到別的執行緒；落在 goroutine 的堆疊上也要剛好不夠用才崩潰
  （重現資料估計 arm64 約十萬次一次，x64 五百多萬次沒有）。保留 SIGCHLD 的 SA_ONSTACK
  則換成主執行緒處理 NullReferenceException 時的風險，較常見。
  AVX-512 的機器上，訊號在 NullReferenceException 處理中途到達，沒有 Go 的 .NET 本身也會崩潰
  （見驗證紀錄），與本專案無關：.NET 的備用堆疊固定 16 KB，SIGSEGV 的處理常式用掉大半後，
  放不下 AVX-512 的第二個訊號框架（dotnet/runtime#138394）。

  Linux 每次呼叫原生函式多兩次 rt_sigprocmask，沒有量。
- **macOS。** 每次呼叫原生函式多約 2.3 微秒（Mac mini M6：0.15 → 2.46），
  同處理序的 TCP 傳輸速率量不到差別。
- **ephemeral 節點的移除時機。** auth key 也是 ephemeral 時，`Close()` 之後約 2 秒就從清單移除
  （2026-11-24 實測）。用一般的 auth key 時，節點只會離線、節點金鑰過期，裝置超過 10 小時仍在清單上。
  程式被強制終止（沒有登出）時，ephemeral 節點約 65 分鐘後移除（只測一次）；文件說通常 30–60 分鐘。
- **`AuthKey` 留空時。** tsnet 會改讀 `TS_AUTHKEY` 環境變數（上游行為），環境裡剛好有 auth key 時，
  會在使用者沒意識到的情況下用它登入。環境裡有 `TS_CLIENT_SECRET` 時，tsnet 會當成 OAuth client
  處理，而本套件不能設 AdvertiseTags，啟動一定失敗。`ControlUrl` 留空時也會改讀 `TS_CONTROL_URL`。
  兩者都寫在 XML 文件，沒有實測。
- **Dispose 會阻塞。** Dispose 會同步等 tsnet 關閉，最多約 5 秒；在 UI 執行緒上請改用 `DisposeAsync`，
  它在關閉期間會占用一條執行緒集區的執行緒。
- **UDP。** IPv6 超過 1232 位元組收不到，是 tailscale 的錯誤，到 1.106.4 仍有。上游的修正
  tailscale/tailscale#21608 還沒合併；套到 1.104.7 後，IPv6 到 65487 位元組都正常。
  沒有測跨機器的情況；DERP 中繼與傳送緩衝區見驗證紀錄。
- **日誌丟棄。** Log 佇列上限 1024 則，滿了就丟棄新的日誌。

## 刻意沒做

- 網路功能：loopback SOCKS5 與 LocalAPI、Funnel、ListenTLS。WhoIs 沒有帶 ACL grants 給的 capability。
- 身分：OAuth client 與 AdvertiseTags。
- API 形式：完整狀態與對等節點清單（目前只有 `GetStateAsync`）、Kestrel 傳輸。
- 平台：win-arm64、osx-x64、linux-musl。
- 並行呼叫 Dispose 時，「阻塞到 tsnet 真正關閉為止」不一定成立；已寫進 `Dispose` 的說明，沒有改行為。

## 建議下一步

1. **重跑 1.106.4 的 live 測試。** 使用者在自己的 PowerShell 視窗執行，auth key 用一次性、ephemeral 的。
   不要貼在對話裡，也不要用 `!` 指令或直接寫在指令上，auth key 會留在對話紀錄或 PowerShell 歷史檔：
   `$env:TAILSCALE_AUTH_KEY = Read-Host -MaskInput 'auth key'; try { dotnet test tests/Lyrascale.IntegrationTests --filter "FullyQualifiedName~LiveTests" } finally { Remove-Item Env:TAILSCALE_AUTH_KEY }`
2. Taildrop 等有具體用途再做；它在 Windows 上會刪除登錄檔 `HKCR\*\shell\tailscale`。
3. 視需求加上 linux-musl、win-arm64 等平台。
