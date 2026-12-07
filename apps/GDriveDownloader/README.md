# GDriveDownloader

個人用 Google Drive 影片下載自動化工具，取代原本手動開瀏覽器、確認畫質、按下載的流程。

目前版本見 `VERSION`／`BUILD`；正式版從 GitHub Release 下載（tag `GDriveDownloader-vX.Y.Z`，檔名 `GDriveDownloader_VX.Y.Z.zip`），解壓縮後執行 `GDriveDownloader\GDriveDownloader.exe`。開發中的測試包為 PR 的 CI Artifact。逐版變更見 `CHANGELOG.md`。

## 功能

- 貼上 Google Drive 影片分享連結即自動開始下載；可設定同時下載數，其餘排隊。
- 可從一個列出影片連結的網頁一次同步所有未下載的影片，並每週自動同步。
- 用 WebView2 實際播放影片、透過 Chrome DevTools Protocol 監聽播放器真正產生的 `videoplayback` 請求分類音訊／視訊與畫質，自動選最高可用畫質；找到多個同畫質來源時，速度過慢會自動改試下一個。
- 支援公開分享的影片，也支援使用者本人有權限檢視的私人影片：透過內嵌瀏覽器視窗登入 Google 一次，之後不需重複登入；實際下載沿用同一個已登入的瀏覽器 session，不透過複製 cookie 給外部工具的方式（會被 Google 判定非瀏覽器連線而 403）。

## 使用方式

1. 開啟 `GDriveDownloader.exe`。
2. 若要下載私人影片，先按「登入 Google 帳號」，在跳出的視窗完成 Google 登入，再按「完成登入」。
3. 影片預設存到桌面，可在「設定」變更下載資料夾。
4. 貼上單一 Google Drive 影片連結，按 Enter 或「加入」，項目會自動開始下載（先開分析視窗偵測畫質，再背景下載視訊／音訊並合併）。同時下載數可在「設定」調整（預設 2），其餘排隊。
5. 若常從同一個列出影片的網頁下載，可在「設定」填入該網頁網址（只存在這台電腦，不會寫進程式），逐部勾選「不要下載」或設定關鍵字忽略名單，再按「從來源頁面同步」一次加入所有未下載的影片；程式開啟時每週也會自動同步一次。

分析畫質時會跳出一個已靜音的小視窗實際播放影片，下載開始後自動關閉，不需要操作。

正式發行的壓縮檔解壓後只有 `GDriveDownloader` 資料夾，內含 `GDriveDownloader.exe` 與 `ffmpeg.exe`（LGPL 版，用於合併視訊與音訊）兩個檔案，不需要額外下載或安裝。程式資料夾裡的 `logs`、`Temp` 是執行時產生的；設定與下載紀錄在 `%LOCALAPPDATA%\GDriveDownloader`。

## 自動更新

程式開啟約 20 秒後及每 4 小時檢查 GitHub 上本專案（tag `GDriveDownloader-vX.Y.Z`）較新的正式 Release；草稿、預先發行與 Actions 測試包都不算，測試包（`VX.Y.Z Build N`）只會更新到更高的 `X.Y.Z` 正式版。

- 有新版時，主視窗上方出現提示條「發現新版 V…，下載中…」；下載 zip 並核對 `.sha256` 後解壓到程式資料夾的 `Temp`，提示條改為「已下載，沒有下載工作時會自動更新」。
- 沒有下載中或排隊中的影片、也沒有開其他視窗時，跳出置頂倒數視窗，10 秒後自動更新；可按「立即更新」或「稍後再更新」（延後 30 分鐘）。倒數中開始下載就取消，等下次閒置。
- 更新時背景 PowerShell 顯示「正在更新…」視窗：先備份會被覆蓋的檔案再複製新版，複製失敗就還原備份。完成後自動重新開啟程式，提示條顯示「已更新到 V…」；失敗時顯示「更新失敗」並在 8 小時後再試，也可以到 Releases 頁面手動下載 zip 解壓覆蓋。
- 有工作進行時關閉程式，會在關閉後直接套用已下載的新版（不自動重新開啟）。
- 檢查或下載失敗只記在執行紀錄，不影響使用。

## 系統需求

- Windows 10/11 x64。
- Microsoft Edge WebView2 Runtime（新版 Windows 通常已內建）。

## 開發

- 技術線：C# / .NET 8 / WinForms + WebView2（透過 Chrome DevTools Protocol 分析畫質與下載）。
- Source：`src/GDriveDownloader/`。
- `legacy/`：舊版（Bun + 受控 Chrome/Edge CDP）實作快照，僅供追溯，不是目前技術線。
- `tools/UiPreview/`：僅供 CI 使用，在 Windows runner 上開啟真正的視窗並截圖（主視窗各種任務狀態、設定、更新倒數），並輸出自動更新腳本供語法檢查。
- 測試包：PR 觸發 `.github/workflows/gdrivedownloader-build.yml`，Artifact 名稱含 `VX.Y.Z` 與 `Build N`。
- 正式版：由 `main` 手動執行 `.github/workflows/gdrivedownloader-release.yml`（需 `BUILD` 為 0、`CHANGELOG.md` 有該版段落），產生 `GDriveDownloader_VX.Y.Z.zip` 與 `.sha256`。
- 詳細專案規則見 `PROJECT_RULES.md`；共通版本與 CI 規則見根目錄 `REPOSITORY_RULES.md`。
