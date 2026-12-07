# GDriveDownloader Project Rules

本檔只保存 GDriveDownloader 的固定專案規則；repository 共通版本、開發、CI、Local-first 與 GitHub-final verification 規則依根 `REPOSITORY_RULES.md`。

## 1. 產品、平台與版本線

- 正式技術線：C# / .NET 8 / WinForms + WebView2；目標平台 Windows x64。
- 正式發行以 self-contained single-file（`PublishSingleFile` + `IncludeNativeLibrariesForSelfExtract`）為目標，不要求使用者另外安裝 .NET runtime；發行資料夾只保留 `GDriveDownloader.exe` 與 `ffmpeg.exe` 兩個檔案，不得讓使用者面對成堆散落的 DLL。
- CI 上傳 Actions Artifact 固定直接上傳 `publish` 資料夾本身，不得自行先用 `Compress-Archive` 包一層 zip 再上傳：GitHub 下載 Artifact 時一定會再包一層 zip，若上傳的內容本身已是 zip，使用者下載後要解壓縮兩次才能拿到檔案。
- `GDriveDownloader.exe` 是本專案唯一產品識別，不建立第二個平行專案或另一條版號。
- 本專案為個人用途的下載自動化工具，不代表任何公司或組織。

## 2. 畫質策略

- **畫質解析權威固定為「實際播放 + 真實網路請求分析」，不得回頭改用 `yt-dlp` 或其他靜態猜測畫質清單的做法。** 這是為了修正舊版「無法正確辨識畫質」的根本病灶。
- 正確流程固定為：用 WebView2（偽裝一般桌面版 Chrome User-Agent，見第 3 節）開啟 Drive 播放頁、觸發播放，Drive 會呼叫其 `workspacevideo-pa.clients6.google.com/v1/drive/media/<id>/playback` API；用 CDP `Network.getResponseBody` 讀出該次回應內容，解析 `mediaStreamingData.serializedHouseBrandPlayerResponse`（本身又是一段 JSON 字串）裡的 `streamingData.formats`（合併音視訊）與 `streamingData.adaptiveFormats`（分離音視訊）兩個陣列，每筆依 `itag` 分類畫質，直接取得真正的 `videoplayback` 網址；不得自行呼叫 Drive 內部 API 猜測畫質清單或另外實作一套 URL 猜測邏輯。
- 上述 playback API 回應解析是畫質清單的主要來源；`WebResourceRequested`（搭配 `AddWebResourceRequestedFilter`）被動監聽播放器實際產生的 `videoplayback` 請求維持作為輔助／備援偵測機制，不得移除：Google 這個 API 端點未來可能再變動，被動監聽是萬一 playback API 格式改變時的降級手段。
- WebView2 預設 User-Agent 帶有 `Edg/` 等識別字元，Google Drive 會因此判定為嵌入式瀏覽器而改走 `workspacevideo` API；經實測改用一般桌面版 Chrome User-Agent 字串（見第 3 節）不影響 `workspacevideo` API 的使用，此 API 本身即為目前的正式資料來源，不得因為改了 UA 就重新假設「一定會拿到舊版 `videoplayback` 直接請求」。
- 下載一律「自動選擇偵測到的最高可用畫質」；同一畫質若偵測到多個候選來源，下載速度過慢（預設 < 50 KB/s，暖機期預設 8 秒）時依序改試下一個候選。
- 分析視窗（`ScannerForm`）完成初次分析後不得關閉，必須維持靜音背景播放直到整個下載工作階段結束（成功或失敗）：持續播放會讓 Drive 自然產生更多、有時分配到不同邊緣伺服器的 `videoplayback` 請求，用來在候選來源用盡且仍然慢速時直接撿新的下載點，不必整個重新導覽頁面。下載端固定用輪詢（預設間隔 4 秒、最多累計等待 60 秒沒有新候選才放棄）讀取分析視窗持續增長的候選清單，不得改回「關閉後重開一個新分析視窗」的做法。仍然找不到更快的來源時，才改用最後一個候選以慢速下載到底，不得因為慢速就整體失敗。
- 上一條的「慢速下載到底」不得完全關閉速度監控（曾經把速度門檻設為 0，結果連線真的中斷／停滯時完全偵測不到，畫面卡住不動也不會報錯）：必須保留一個遠低於一般門檻（50 KB/s）的最低門檻（預設 2 KB/s，暖機期拉長為 20 秒）用來分辨「真的很慢但還在傳輸」與「已經停滯」；只有真正停滯時才重新發出請求重試，重試固定次數（預設 3 次）後仍停滯才視為該次下載失敗。下載中只要連續 20 秒收不到任何資料，即視為連線停滯並中止該次請求，不得無限等待。
- 下載進度文字一律依數值大小自動切換單位（未滿 1 MB 顯示 KB，達 1 MB 以上顯示 MB，到小數點後一位），不得固定只用 KB 呈現：Google Drive 影片常見數百 MB，純 KB 數字難以閱讀。
- **實際下載固定照使用者的手動流程：對移除 `range`／`ump` 後的 `videoplayback` 網址發出一次普通的 HTTP GET，完整下載整個檔案並直接串流寫入磁碟（`HttpMediaDownloader`）。** 請求必須帶上已登入 WebView2 session 對該網址的 cookie（`CoreWebView2.CookieManager`），以及與 `BrowserIdentity.DesktopChromeUserAgent` 一致的 User-Agent、`Referer: https://drive.google.com/`、`Origin: https://drive.google.com`，並優先使用 HTTP/2；實測沒有這些標頭時 Google 回應 HTTP 403，帶上後回應 200 並取得完整檔案。
- playback API 給的是播放器請求「之前」的原始網址；使用者從 DevTools 複製的則是播放器實際送出的請求。送出前必須補上播放器本身會加的未簽章參數（`alr=yes`、隨機 16 字元 `cpn`、`c=WEB_EMBEDDED_PLAYER`、`cver`、`rn`、`rbuf=0`、`srfvp=1`，見 `VideoUrl.AsPlayerRequest`）：實測補上後 Google 會改回傳文字轉址網址（使用者手動流程第 5 步，轉址後的網址帶 `cms_redirect=yes`，通常是較近的快取伺服器）；不補則直接由原始伺服器供應，使用者實機量到被限速在約 2 倍影片位元率（2 小時影片的視訊 106 KB/s、音訊 30 KB/s）。
- 完整下載開始 6 秒後若平均速度低於 1 MB/s，必須在同一個網址上改用 `Range` 分段請求（每段 8 MB）從目前位元組接續下載，已寫入磁碟的部分保留，不得重新開始；實測同一網址的分段請求不受上述限速影響。分段模式下仍套用一般的慢速門檻判斷是否換來源。
- 不得再用 CDP `Fetch.takeResponseBodyAsStream` + `IO.read` 讀取回應寫檔，也不得用 WebView2 導覽／`DownloadStarting` 之類的方式讓內嵌瀏覽器「代為下載」：這兩種都不是使用者的手動流程，實機測試分別出現「卡在固定位元組數」與「下載從未開始」。
- 回應若不是影音、而是文字／JSON 或極小的非媒體內容（使用者手動流程的第 5 步：回應是一段可再連過去的網址），必須從內容中取出下一個網址（還原 `&amp;`、`&`），若為 `videoplayback` 網址一樣只移除 `range`／`ump`，再重新請求，最多轉換 6 次。
- 候選來源網址只需移除 `range` 與 `ump` 這兩個查詢參數即可取得完整串流網址；其餘參數（含 `rn`、`rbuf` 等）維持原樣，不得額外增刪。

## 3. Google 登入與私人影片授權

- 私人影片授權採「內嵌 WebView2 開啟獨立登入視窗」模式，不使用讀取使用者主要瀏覽器（Chrome/Edge 等）既有 cookie 的方式。
- 所有會實際導覽 Google 頁面的 WebView2 執行個體（登入視窗、畫質分析視窗、下載用視窗）一律統一套用 `BrowserIdentity.DesktopChromeUserAgent`（一般桌面版 Chrome User-Agent 字串），維持同一個 session 的瀏覽器身分一致；不得只在部分視窗套用。
- WebView2 使用固定的持久化 profile 目錄（本機 `%LOCALAPPDATA%\GDriveDownloader\WebView2Profile`），登入狀態預期可跨程式重啟保留，使用者不需每次重新登入。
- 登入狀態一律即時查詢該持久化 profile 目前是否存在 Google 登入 session cookie（domain 為 google.com、cookie 名稱包含 `SID`／`LSID` 等關鍵字，不得限縮成少數幾個固定 cookie 名稱的白名單），不得依賴另外匯出到磁碟的 cookie 檔案作為登入狀態的唯一依據。
- 登入 session 過期或失效時，由使用者手動重新點擊「登入 Google 帳號」更新登入狀態；程式不主動明碼保存帳號密碼，也不需要另外匯出、保存 cookie 檔案。
- 畫質分析視窗在導覽前必須以 `CoreWebView2.IsMuted` 將整個頁面靜音（2026/12/07 使用者要求）；不得只靠播放開始後再用腳本把 `<video>` 設為靜音，那樣仍會先發出聲音。

## 4. 佇列與下載流程

- 加入方式有兩種：(1) 使用者貼上單一連結（Enter 或「加入」）；(2) 從來源頁面同步（見下方）。不提供批次貼上多連結的文字介面。
- 項目加入清單後即自動開始，不需要也不提供「開始下載佇列」或整體「停止」按鈕。同時進行的下載數由設定「同時最多下載」決定（1–5，預設 2），超過的項目在清單中排隊，依加入順序在有空位時開始。
- 同一個項目內的視訊與音訊兩條串流下載為並行（各自發出獨立的 HTTP 請求同時下載），不得改回「先下載完視訊才開始下載音訊」的循序做法。
- 任務清單採「一個項目一列」的精簡列（單列高度約 58px），狀態依階段切換：分析中只顯示轉圈圖示，不顯示進度條；下載中視訊與音訊兩條進度條左右並排（無音訊來源時只顯示視訊一條）；下載完成後改為單一一條合併進度條（依 ffmpeg `-progress` 回報的時間比例）。每列提供各自的按鈕：進行中可停止，失敗／已取消可重試，完成可開啟所在資料夾，並皆可移除；對進行中的項目按移除會先取消再移除，不需使用者再確認。清單上方提供「清除已完成」。
- 來源頁面同步：使用者在設定中填入一個列出 Drive 影片連結的網頁網址，程式以一般 HTTP GET 讀取頁面、擷取 `drive.google.com/file/d/<id>` 連結（依頁面順序、以 file id 去重）。**此網址只能存在本機設定檔，不得寫進程式碼、預設值、測試 fixture、文件範例或 Git**（本 repo 為 public）。設定中可逐部勾選「不要下載」（以 file id 記錄）以及設定標題關鍵字忽略名單；已下載過（下載紀錄中有該 file id，或下載資料夾已有同名 mp4）的影片預設略過。同步時一次把所有應下載的影片依頁面順序加入清單，再依同時下載數排隊處理。
- 每週自動同步：距上次同步滿 7 天時，程式啟動時與執行期間（每 30 分鐘檢查一次）自動同步並下載新影片；程式未開啟時不會執行，這是已知限制，不另外安裝系統排程。
- 下載中的詳細位元組數／速度等細節一律只呈現在對應任務列的進度條與文字上，不得持續灌進下方「執行紀錄」文字區塊；執行紀錄只保留離散事件（例如切換來源、下載失敗、完成合併等），避免被高頻率的進度訊息洗版。

## 5. 第三方工具依賴

- `ffmpeg.exe`（僅用於將分開下載的視訊／音訊合併為單一 mp4，只做 stream copy，因此固定使用 BtbN 的 LGPL 版 build）由 CI 在 Windows runner 上下載並與 `GDriveDownloader.exe` 一起放進正式發行 ZIP，使用者不需另外等待程式首次執行時才下載；不隨 Git 提交，也不內嵌於 `GDriveDownloader.exe` 本身（維持獨立 exe，方便單獨更新）。
- 呼叫 ffmpeg 合併時，若轉向其輸出（stderr），必須在程序執行期間持續讀取，並以 `-nostdin -loglevel error` 執行：未讀取的管線緩衝區（Windows 預設僅數 KB）一旦被進度訊息填滿，ffmpeg 會永久阻塞，實機曾因此卡在「正在合併」。合併失敗時須保留已下載的視訊與音訊檔並記錄 ffmpeg 的錯誤訊息，不得刪除音訊。
- 程式啟動時優先使用與 `GDriveDownloader.exe` 同層的 `ffmpeg.exe`；找不到時才退回本機 `%LOCALAPPDATA%\GDriveDownloader\tools` 執行期下載作為保底（例如開發時直接執行未封裝的 build），不得反過來把执行期下載當成正式發行的主要取得方式。
- 畫質偵測與實際媒體下載不依賴任何第三方下載工具（不使用 `yt-dlp` 或其他外部下載器）：畫質偵測透過 WebView2 與 Chrome DevTools Protocol，實際下載透過 .NET 內建 `HttpClient`，見第 2 節。
- 上述 CI 下載或執行期保底下載的第三方工具二進位檔，不屬於根 `REPOSITORY_RULES.md` 第 5.1 節「Binary asset source integrity SOP」規範對象；該節僅規範提交進 Git、影響產品輸出的專案自有 binary source。
- 若上游下載來源失效，屬已知風險並應於下次維護時檢視，不視為需要把第三方工具二進位檔改為提交進 Git 的理由。

## 6. Runtime 資料與隱私

- WebView2 profile 目錄、下載佇列狀態與任何登入相關資料屬使用者 runtime 個資，一律保存於本機 `%LOCALAPPDATA%\GDriveDownloader`，不得提交至 Git、記錄於 log 範例或作為測試 fixture。
- Log 檔案是唯一例外：為了方便測試時尋找，固定存在與 `GDriveDownloader.exe` 同層的 `logs` 子目錄（每次啟動一個新檔），不放進 `%LOCALAPPDATA%`；仍不得提交至 Git、記錄於文件範例或作為測試 fixture。
- 下載完成的影片檔案預設輸出至使用者桌面（可在設定中變更），不隨程式或 Git 一併保存。
- 使用者設定（下載資料夾、來源頁面網址、忽略名單、「不要下載」清單、同時下載數、上次同步時間）存於 `%LOCALAPPDATA%\GDriveDownloader\settings.json`，下載紀錄存於同目錄 `history.json`；兩者屬使用者 runtime 資料，規則同上。

## 7. 視覺風格

- UI 採「Modern Business Desktop」風格：乾淨、低裝飾、原生控制項優先、文字優先於圖示。
- 主要字體 `Microsoft JhengHei UI`，找不到時由 Windows GDI+ 自動 fallback 到系統預設字型，不額外處理例外。
- 主題色為 Teal（`#0D9488` 系列），Danger 另用獨立紅色（`#B43737` 系列），不與主題色混用。
- 本專案的視覺樣式（`Theme.cs`）為獨立設計、獨立實作，僅在風格方向上參考「Modern Business Desktop、Teal 主題」等一般性設計語彙；不引用、不複製任何其他 repository 的原始碼、色票常數或品牌識別。
- 應用程式圖示唯一來源為 `apps/GDriveDownloader/assets/GDriveDownloader.svg`（2026/12/06 經使用者目視確認採用）；`GDriveDownloader.ico` 由 Windows CI 以 ImageMagick 產生 256／128／64／48／32／24／16 px 多尺寸 ICO，經 `ApplicationIcon` 嵌入最終 exe 並同時作為內嵌資源供視窗與標題列使用，不提交至 Git。CI 須檢查 ICO 的實際尺寸 entries，並驗證最終發行 exe 取出的圖示與產生的 ICO 一致。

## 8. 平台範圍

- 本專案僅支援 Windows 10/11 x64；不建立 macOS、Linux 或跨平台版本。

## 9. 正式發行與自動更新

- 正式 Release 只能由 `main` 以 `.github/workflows/gdrivedownloader-release.yml`（`workflow_dispatch`）建立；workflow 需核對 `VERSION`、`BUILD = 0`、tag 不存在、`CHANGELOG.md` 有該版段落，執行敏感資料掃描（含 Google 協作平台網域，確保來源頁面網址未進 repo；規則與文件描述此檢查時不得寫出該網域字串本身，否則會被掃描擋下），並驗證封裝內容只有 `GDriveDownloader.exe` 與 `ffmpeg.exe`、exe 圖示正確。
- 版本身分：tag `GDriveDownloader-vX.Y.Z`，Release 標題 `GDriveDownloader VX.Y.Z`，資產 `GDriveDownloader_VX.Y.Z.zip`（內含單一 `GDriveDownloader` 資料夾）與 `GDriveDownloader_VX.Y.Z.zip.sha256`（`hash  檔名` 格式）。每版變更記錄於 `CHANGELOG.md`。
- 自動更新流程依使用者要求（2026/12/07）比照同一使用者的 CYERPAutoInput：啟動約 20 秒後及每 4 小時查詢本 repo 的 GitHub Releases，只接受符合上述 tag 的正式版（排除 draft／prerelease，且 zip 與 `.sha256` 都必須是本 repo 該 tag 的下載網址），版本只比較 `X.Y.Z`；下載後必須核對 SHA-256，不符即放棄。
- 只有在沒有下載中／排隊中的影片、沒有進行中的同步、且只開著主視窗時，才顯示 10 秒倒數後更新並重新開啟（「稍後再更新」延後 30 分鐘，倒數中開始工作即取消）；否則在程式關閉時套用、不自動重開。套用由程式結束後的 PowerShell 腳本執行：先備份將被覆蓋的檔案、再複製新版，失敗即還原備份並把結果留給下次啟動顯示，失敗後 8 小時再試。更新檢查或下載失敗只記入執行紀錄，不得中斷程式。
- 自動更新只替換封裝內的檔案；`logs`、`Temp` 與 `%LOCALAPPDATA%\GDriveDownloader` 下的設定、下載紀錄、WebView2 profile 一律保留。CI 須以 Windows PowerShell 5.1 與 PowerShell 7 檢查更新腳本語法。
