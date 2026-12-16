# AGENTS.md

給在這個存放庫工作的人與代理程式看的操作說明。

## 這是什麼

`Lyrascale` 是把 Tailscale 節點（Go 的 `tailscale.com/tsnet`）內嵌進 .NET 處理序的 SDK。
公開 API 就是契約：破壞性變更要寫在認可訊息的本文。非官方套件，與 Tailscale Inc. 無關。
不用上游 libtailscale 的 C API：它以 socketpair 與 SCM_RIGHTS 傳遞連線，
Windows 上編不起來（tailscale/tailscale#7649）。

## 存放庫結構

| 路徑 | 內容 |
|---|---|
| `src/Lyrascale.Native/` | Go 寫的 C ABI `lyrascale_native`，以 `-buildmode=c-shared` 編譯；`Lyrascale.Native.goproj` 用 Orikago.Sdk 讓 dotnet 建置它 |
| `src/Lyrascale.Native/testcontrol.go` | 只在 `-tags testcontrol` 編入：處理序內的 control server，以及 DERP、STUN 伺服器 |
| `src/Lyrascale.Native/internal/stackoverlay/` | 產生 `go build -overlay`，把 Go 在 Windows 上 goroutine 堆疊的保留量改成 16 KB（見原生 ABI 的 APC 一節） |
| `src/Lyrascale/` | C# 程式庫的公開 API |
| `src/Lyrascale/Interop/` | LibraryImport、SafeHandle、非同步操作、狀態碼轉例外 |
| `src/Lyrascale/Definitions/` | 跨檔共用的常數：原生檔名與成功的狀態碼（rules 067） |
| `src/Lyrascale.AspNetCore/` | 套件 `Lyrascale.AspNetCore`：`UseTailnet` 與讓 Kestrel 在 tailnet 上接聽的 transport。獨立成套件，沒用 ASP.NET Core 的程式才不必相依它的共用架構 |
| `src/Packaging.props` | 兩個套件共用的版本、套件中繼資料，以及打包進去的 README、`THIRD_PARTY_NOTICES.md` 與圖示 |
| `tests/Lyrascale.UnitTests/` | 不碰 IO、網路與原生檔的單元測試 |
| `tests/Lyrascale.IntegrationTests/` | 測試版原生檔加處理序內 control server 的整合測試（含 `Lyrascale.AspNetCore`），以及 live 測試 |
| `tests/Lyrascale.IntegrationTests.Host/` | 整合測試啟動的執行檔；刻意不加資訊清單，代表使用者的預設設定 |
| `assets/icon.png` | 套件與 README 的圖示（Noun Project 的「lyra」，CC BY 3.0，出處見 `docs/THIRD_PARTY_NOTICES.md`） |
| `docs/` | README 的譯本（`README.<語言>.md`）、`SECURITY.md`、`THIRD_PARTY_NOTICES.md`（打包時放在套件根目錄）。`README.md`、`LICENSE.md`、`AGENTS.md` 留在根目錄：GitHub 首頁與授權偵測、代理程式都從根目錄讀 |
| `.github/workflows/ci.yml` | main、送往 main 的 PR 或手動觸發時，四個平台的建置、測試與打包；推送 `v*` 標記（或在標記上手動觸發並勾選 `publish`）時另外發佈到 nuget.org。Windows 上的測試處理序崩潰時，上傳 dump（WER 與 createdump）與 blame 的測試順序 |
| `.github/workflows/tailscale-update.yml` | 每天查 Tailscale 的 changelog，有較新的用戶端版本就自動升級並發佈（見「發佈」） |
| `.gitlab-ci.yml` | 推送到自架的 GitLab 時（分支、main 與標記都會跑），在自己的 runner 上測試四個平台 |

## 指令

前置：.NET 10 SDK、Go（不低於 `src/Lyrascale.Native/go.mod` 的 `go` 版本）、C 編譯器（Windows：`scoop install mingw-winlibs`；macOS：Xcode
Command Line Tools；Linux：gcc）。Windows 上的 Go 要裝在本機：`GOTOOLCHAIN` 自動下載的 toolchain 放在 module cache 裡，
`-overlay` 不能替換那裡的檔案，`stackoverlay` 會失敗。

```
dotnet build Lyrascale.slnx
dotnet test Lyrascale.slnx
dotnet format Lyrascale.slnx --verify-no-changes
cd src/Lyrascale.Native && test -z "$(gofmt -l .)" && go vet ./... && go vet -tags testcontrol ./... && go run ./internal/stackoverlay obj/_stackoverlay && go test -overlay obj/_stackoverlay/overlay.json ./...
```

警告視為錯誤。`dotnet test` 經由 `src/Lyrascale.Native/Lyrascale.Native.goproj` 替本機平台
編出測試版原生檔，並執行 Go 測試；環境變數 `CI=true` 時也跑 gofmt 與 `go vet`。
套件只從 nuget.org 還原（`nuget.config`）。

產品版原生檔（與 CI 相同）：

```
cd src/Lyrascale.Native
go run ./internal/stackoverlay obj/_stackoverlay
go build -overlay obj/_stackoverlay/overlay.json -buildmode=c-shared -trimpath -ldflags "-s -w" -o ../../artifacts/native/<rid>/<檔名> .
```

Linux 的產品版改用 `sh src/Lyrascale.Native/build-linux.sh <rid>`（需要 Docker），
在 glibc 2.28 的容器裡編譯。

檔名：`lyrascale_native.dll`（Windows）、`liblyrascale_native.so`（Linux）、
`liblyrascale_native.dylib`（macOS）。

## 發佈

推送 `v<版本>` 標記時，`ci.yml` 跑完四個平台的測試與打包，再發佈到 nuget.org。
`Lyrascale` 與 `Lyrascale.AspNetCore` 版本相同、一起發佈（先推 `Lyrascale`，`--skip-duplicate` 讓重跑能補完推到一半的發佈）。
標記要與套件版本相同（例如 `v1.104.7`），不同就失敗。用 Trusted Publishing，存放庫裡不存金鑰；
nuget.org 的政策是 owner `orlys`、repository `lyrascale`、workflow file `ci.yml`。政策的 scope 與套件 glob
決定能不能發佈還不存在的套件：`Lyrascale.AspNetCore` 第一次發佈前，確認政策允許發佈新套件、glob 涵蓋它。
存放庫是公開的。政策綁定 GitHub 存放庫的 ID，存放庫刪除重建後要在 nuget.org 重建政策。
發佈無法撤回，推送標記前先問使用者（例外是下面的自動升級）。main 與手動觸發只產出 `.nupkg` 成品（保留 7 天）；
在 `v*` 標記上手動觸發並勾選 `publish` 時，與推送標記一樣會發佈；勾選 `unlist` 時不建置，只下架舊版本（見下）。

套件版本是 tailscale 的版本加第四碼：`src/Packaging.props` 從 `src/Lyrascale.Native/go.mod` 讀 `tailscale.com`
的版本，第四碼寫在 `<Version>`（`$(TailscaleVersion).1`）。每個 tailscale 版本的第一版是 `.1`，
同一個 tailscale 版本再發佈時遞增成 `.2`、`.3`，升級 tailscale 時改回 `.1`。只有已 unlist 的 1.104.7
沒有第四碼；`PackageVersionTests` 擋下沒有第四碼的版本號。版本號因此不反映 C# API 的破壞性變更。

tailscale 出新版時自動發佈（使用者 2026-12-16 決定）：`tailscale-update.yml` 每天 03:17 UTC 讀
`https://tailscale.com/changelog/index.xml`，標題為 `Tailscale v<版本>` 的用戶端版本比 `go.mod` 的 `tailscale.com` 新、
Go module proxy 也已經有它時，升級 `tailscale.com`、第四碼改回 `.1`、提交並推送標記 `v<版本>.1`。`GITHUB_TOKEN`
推送的標記不會觸發 workflow，所以它在標記上以 `workflow_dispatch` 啟動 `ci.yml` 並勾選 `publish`，等這次執行成功
才把提交推上 main。測試失敗時 main 不動、標記留著，之後每天的執行都因標記已存在而失敗，直到有人處理：修好後把提交
推上 main、刪掉遠端的舊標記，再照一般流程推送同名標記。把關的只有測試，測試涵蓋不到的檢查（例如原生 ABI 一節
`gro.RXChecksumOffload` 的 IPv6 分段問題）不會自動重查。機器人的提交只在 GitHub，本機要先 pull，自架 GitLab
也要另外推。手動觸發勾選 `dry_run` 只做到提交，不推送任何東西。公開存放庫 60 天沒有活動時 GitHub 會停用排程，
要到 Actions 頁面重新啟用。

nuget.org 上只留最新的版本：發佈成功後，`ci.yml` 的 `unlist` 工作把兩個套件比它舊的版本全部 unlist，
不分 tailscale 版本（例如發佈 1.106.4.1 時 unlist 1.104.7.1）。比它新的版本不動，所以補發舊版不會下架新版。
unlist 的套件仍可還原，只是搜尋不到。金鑰同樣由 Trusted Publishing 換得，政策要開著 unlist 權限
（2026-12-06 開啟）。這一步失敗時套件已推上去，修好後用 `gh workflow run ci.yml -f unlist=true` 補做：
只跑 `unlist` 工作、不建置，以 nuget.org 上最新的版本為準。環境變數 `NUGET_ORG_API_KEY` 的金鑰沒有
這個套件的權限（403），不要用。

## 測試

- UnitTests：不碰 IO、網路，也不載入原生檔。
- Go 測試（`src/Lyrascale.Native/*_test.go`）：只測 C# 端觸發不到的原生邏輯，例如 panic 的處理。
- IntegrationTests：全部放在同一個集合（`TailnetCollection`）依序執行。測試固件結束時檢查原生
  控制代碼計數為 0，有洩漏就讓測試回合失敗。每個測試都要 Dispose 自己建立的節點、接聽程式與連線。
- Live 測試：

| 環境變數 | 用途 |
|---|---|
| `TAILSCALE_AUTH_KEY` | 真實 tailnet 的 auth key；沒設就略過 |

Live 測試只建立一個 ephemeral 節點，只做 Up、取 IP、取狀態、WhoIs 自己的位址，不連任何其他節點，
也不在 CI 跑。執行前先確認 auth key 開了 Ephemeral；一般的 auth key 會在 tailnet 留下裝置。

## 規則

遵守 orlys/rules。本專案另外：

- **rules 041、046 的例外。** 程式碼與設定檔裡的文字（XML 文件、註解、例外訊息、CI 的步驟名稱與訊息）
  一律用美式英文，因為 XML 文件會隨套件出現在使用者的 IntelliSense 裡。Markdown 文件不在此限：
  `AGENTS.md` 用正體中文，`README.md`、`docs/SECURITY.md` 與 `docs/THIRD_PARTY_NOTICES.md` 用英文。
- **README 與譯本。** `README.md` 是正本，`docs/README.<語言>.md` 是使用人口前 10 大語言的譯本
  （Ethnologue 2025 的總使用人口；中文只有正體字的 `README.zh-TW.md`，語言列標為「中文」），
  各自開頭的語言列互相連結。改 `README.md` 時同一個認可更新全部譯本：結構逐段對應；程式碼區塊只翻
  `//` 註解，程式碼本身、行內程式碼、網址與數字照抄。根目錄的 README 同時是兩個套件在
  nuget.org 的套件頁，nuget.org 不解析相對連結：打包時 `WritePackageReadme` 刪掉圖示、徽章與語言列
  那幾行，其他行不能有相對連結。Development 一節是給貢獻者看的，也一併刪掉（刪到下一個 `## ` 標題為止）。

- **rules 090 的例外。** rules 090 預設把第二種語言隔離成獨立處理序並以 gRPC 溝通。
  本專案的目的就是把節點內嵌進同一個處理序，而 tsnet 只有 Go 版本、且需要持續跟上游同步，
  所以用 P/Invoke 載入 Go c-shared 程式庫。
- **原生 ABI：**
  - 狀態碼的數值與 `TailscaleErrorCode` 一致，只能在尾端新增。
  - 控制代碼由 Go 對照表配發，從 1 開始、不重複使用；重複關閉或使用已關閉的控制代碼
    只會得到 InvalidHandle。
  - 非同步函式回傳 Ok 才會回呼，而且恰好一次；回呼可能早於函式回傳，也可能在任何執行緒上。
  - 每個匯出函式與它啟動的 goroutine 都要 recover，panic 不得穿過原生邊界。
  - tsnet 的 `Start` 一律在呼叫端同步執行（`ensureStarted`），不在 goroutine 裡，避免與 `Close` 競爭。
  - 沒設狀態目錄時：ephemeral 節點由 `ensureStarted` 在 `Start` 前呼叫 `defaultDir`，用 `os.MkdirTemp`
    建臨時目錄，tsnet 關閉後刪除（等不等 `Close` 都刪）；其他節點由 C# 的 `ResolveStateDirectory` 決定為
    `LocalApplicationData/lyrascale/<小寫主機名稱>`（Windows 用 Local 不用 Roaming，私鑰不隨漫遊設定檔
    同步到別台機器），`defaultDir` 對它們回傳錯誤。不用 tsnet 依執行檔名稱取的預設
    （`dotnet app.dll` 時一律是 `tsnet-dotnet`）。
  - 日誌上傳預設關閉（rules 085）：`UploadLogs` 為 `false` 時，`ensureStarted` 在 `Start` 前呼叫
    `envknob.SetNoLogsNoSupport()`。tsnet 沒有逐節點的開關，這個設定對整個處理序生效，關了就開不回來。
  - 節點狀態：`state.go` 把 tsnet 的 `ipn.State` 逐一對應到 `TailscaleNodeState`（rules 068），數值只能在尾端新增；
    不認得的狀態直接失敗；tailscale.com 新增狀態時 `TestNodeStateCoversEveryIpnState` 會失敗。
  - Windows 上的執行檔沒有 Windows 10 的資訊清單時，`wingoes` 會 panic；由 `winversion_windows.go`
    先攔下。升級 tailscale.com 時要重查 `wingoes` 的呼叫點，`HostProcessTests` 要通過。
  - Windows 上 .NET 預設替執行檔開啟 CET（陰影堆疊），Go 不支援，每次啟動約有 3% 機率以
    0xC0000005 崩潰。套件的 `buildTransitive/Lyrascale.props` 把 `CetCompat` 預設成 false；
    只有支援 CET 的 CPU 會發生，GitHub 的 runner 支援。
  - Windows 上 .NET 9 起以 special user-mode APC（`QueueUserAPC2` 帶 CONTEXT，沒有開關）暫停執行緒做 GC。
    APC 可能在執行緒進了 Go 之後才送達，核心把 CONTEXT 與整個 XSAVE 區推到 goroutine 的堆疊上：
    AVX-512 約 3.5 KB，開放 AMX 的 VM 11.7 KB（看 VM 設定，不只看 CPU：GitHub 的 Xeon 6973P-C 都開放，
    8573C 只有部分開放），而 Go 在 Windows 只保留 4 KB（`runtime/stack.go` 的 `stackSystem`），
    超出的部分隨機弄壞別的 goroutine（2026-12-06 查到，6973P-C 上約每 10 回合崩潰一次；不用 .NET、
    只由 C 程式每毫秒送 APC 的最小重現，在開放 AMX 的 VM 上 24 輪崩 22 輪，16 KB 時 24 輪全過）。
    沒有向 Go 或 .NET 回報（2026-12-06 決定），兩邊都沒有相關的 issue。
    所以原生檔一律用 `internal/stackoverlay` 產生的 `-overlay` 建置，
    把保留量改成 16 KB，Windows 上 goroutine 的初始堆疊因此從 8 KB 變成 32 KB。goproj（Windows 主機）與
    CI 都會帶；沒帶的話 `stack_windows.go` 連結失敗。`TestStackReserveHoldsApcFrame` 在每台機器上量
    APC 框架，加上 .NET 回呼的 1 KB 放不下就失敗。升級 Go 時 `stackoverlay` 找不到原本的常數會失敗，
    要重查 `stackSystem`；Go 自己保留夠了就拿掉。
  - Linux 上 Go 執行階段會改動 .NET 的訊號處理（加上 `SA_ONSTACK`，並接手 SIGSEGV、SIGFPE），
    沒處理的話 linux-x64 一有 GC 壓力就崩潰（dotnet/runtime#110368、golang/go#78883，
    .NET 官方不支援與 Go 同處理序）。由 `signal_linux.c` 補救；升級 Go 或 .NET 後
    `RuntimeTests` 與 `HostProcessTests` 要通過。.NET 非同步訊號的訊號處理常式（GC 暫停執行緒的
    SIGRTMIN、SIGINT、SIGCHLD 等）不能有 `SA_ONSTACK`：它會蓋掉 .NET 處理 NullReferenceException
    時還在用的訊號框架。也不能落在 goroutine 的小堆疊上，所以執行緒跑 Go 程式碼時遮蔽這些訊號：
    從 C 進入 Go 由 cgo 的 context 函式處理，Go 呼叫 C# 的前後是 `lyrascale_leave_go`、
    `lyrascale_enter_go`；Go 自己的執行緒沿用載入原生檔那條執行緒的遮罩，一直擋著。
    SIGCHLD 例外：Go 在自己的執行緒（以及 .NET 執行緒第一次跑 Go 程式碼時）一定解除它的遮蔽，
    見 `signal_linux.c` 的 `ponytail:`。context 函式在建構函式裡用 `runtime/cgo` 的
    `x_cgo_set_traceback_functions` 註冊（`SetCgoTraceback` 要等 Go 的 init 函式跑完），
    升級 Go 時確認它還在。
  - macOS 上 .NET 以 Mach exception port 處理硬體例外，並在出錯執行緒目前的堆疊上執行；
    Go 程式碼 nil 解參考時那是 goroutine 的小堆疊，會弄壞別的 goroutine。`exception_darwin.c`
    讓執行緒在 Go 程式碼裡時沒有這些 port；C 呼叫 C# 的前後要 `lyrascale_leave_go`、
    `lyrascale_enter_go`。
  - gVisor 的連線在本端關閉後 `Read` 也回 EOF；判斷讀取結果時先看 conn 的 closed 旗標。
  - UDP：`ListenPacket` 接受不屬於節點的位址，由 C# 的 `BindUdp` 擋下。傳送不設寫入期限，
    它由同一個通訊端上同時進行的傳送共用。長度 0 的資料包合法，`buffer` 可以是 `NULL`。
  - tailscale 1.104.7 到 1.106.4 的 `gro.RXChecksumOffload` 會丟棄 IPv6 的第一個分段，所以 IPv6 UDP
    超過 1232 位元組收不到。上游的修正是 tailscale/tailscale#21608（2026-12-05 仍未合併）；
    升級 tailscale.com 時重查，修好了就放寬 `UdpTests` 與文件。
  - C# 只在狀態碼為 Ok 時讀 out 參數；失敗時 out 的 SafeHandle 一律 `SetHandleAsInvalid()`。
- **Kestrel transport（`Lyrascale.AspNetCore`）：** 跟 Kestrel 的 sockets transport 一樣在背景持續把連線讀進
  Pipe，應用程式沒在讀時對方斷線也會觸發 `ConnectionClosed`，`RequestAborted` 才會跟著觸發。
  `AspNetCoreTests` 的斷線測試守這一點，改成 `PipeReader.Create(stream)` 會讓它失敗。Kestrel 停止時
  `UnbindAsync` 釋放 `TailscaleListener`，等候中的 `AcceptAsync` 回傳 null，告訴 Kestrel 不會再有連線。
- **例外只在 `Interop/NativeResult.cs` 轉換**；Stream 的讀寫錯誤再包成 `IOException`。
- **機密：** auth key 不寫進檔案、日誌、認可或記憶，只在單一指令的環境變數上帶。加入真實 tailnet
  前先問使用者；測試節點一律 ephemeral；不修改 tailnet 的 ACL，不碰其他節點。
- **`ponytail:` 註解：** 刻意的簡化寫 `ponytail:`，說明限制與何時升級。
- **檔頭：** 改寫自上游 libtailscale 的 Go 檔案保留 `Copyright (c) Tailscale Inc & AUTHORS`。

## 新增一個原生函式

1. Go：在對應的 `exports_*.go` 加 `//export` 函式，第一行 `defer guard(&status, errorOut)()`，
   所有指標參數先檢查。
2. 非同步：用 `startOp` 與 `o.run`；阻塞呼叫回傳後先 `o.settle()`，再用 `failure` 分類錯誤。
3. C#：在 `Interop/NativeMethods.cs` 加 `LibraryImport`（PascalCase 名稱加 `EntryPoint`）。
4. 公開 API 呼叫它；失敗一律交給 `NativeResult`。
5. 整合測試涵蓋成功、取消與 Dispose 三條路徑。
6. `dotnet test`、`dotnet format --verify-no-changes`、`go vet` 都通過。