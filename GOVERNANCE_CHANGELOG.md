# Sandbox Governance Changelog

## 1.2.16 — 2026/12/07

- `apps/GDriveDownloader/PROJECT_RULES.md` 第 9 節改寫敏感資料掃描的描述，不再寫出被掃描的網域字串本身（原寫法讓正式 Release 的掃描擋下規則檔自己），並註明規則與文件不得寫出該字串。

## 1.2.15 — 2026/12/07

- `apps/GDriveDownloader/PROJECT_RULES.md` 新增第 9 節「正式發行與自動更新」：正式 Release 只由 `main` 手動執行專屬 workflow，核對 `BUILD = 0`、tag、`CHANGELOG.md` 與敏感資料（含來源頁面網址）；固定 tag／資產命名；依使用者要求比照 CYERPAutoInput 的自動更新流程（只接受本專案正式 tag、核對 SHA-256、閒置時倒數更新、失敗還原、保留使用者資料）。第 3 節新增畫質分析視窗須以 `CoreWebView2.IsMuted` 靜音；第 5 節固定使用 LGPL 版 ffmpeg。

## 1.2.14 — 2026/12/07

- `apps/GDriveDownloader/PROJECT_RULES.md` 第 4 節改寫佇列與介面規則：加入後自動開始、移除整體開始／停止按鈕、改為可設定同時下載數（1–5，預設 2）並排隊；任務改為精簡列，分析中轉圈、下載中視訊／音訊左右並排進度條、下載後單一合併進度條，每列各自停止／重試／開啟資料夾／移除，並提供「清除已完成」。新增來源頁面同步規則（網址只存於本機設定檔、不得進 Git；逐部「不要下載」與關鍵字忽略名單；略過已下載；同步一次依序加入全部；每週自動同步僅在程式開啟時執行）。第 6 節預設下載位置改為桌面，並明定 `settings.json`／`history.json` 的保存位置。

## 1.2.13 — 2026/12/06

- `apps/GDriveDownloader/PROJECT_RULES.md` 新增兩條規則：(1) 呼叫 ffmpeg 合併時必須持續讀取被轉向的輸出並以 `-nostdin -loglevel error` 執行，避免管線緩衝區填滿造成永久阻塞（實機曾卡在「正在合併」），合併失敗時保留視訊與音訊檔；(2) 應用程式圖示以 `assets/GDriveDownloader.svg` 為唯一來源（已經使用者目視確認），由 CI 產生多尺寸 ICO 並嵌入 exe，CI 須驗證 ICO entries 與最終 exe 的圖示。

## 1.2.12 — 2026/12/06

- `apps/GDriveDownloader/PROJECT_RULES.md` 第 2 節補充兩條下載規則：(1) 送出下載請求前必須補上 Drive 播放器自帶的未簽章參數（`alr`、`cpn`、`c`、`cver`、`rn`、`rbuf`、`srfvp`），讓 Google 回傳與使用者手動流程相同的文字轉址網址，而不是由原始伺服器以約 2 倍位元率限速供應；(2) 完整下載 6 秒後平均速度低於 1 MB/s 時，改用同一網址的 Range 分段請求從目前位元組接續，已下載部分保留。

## 1.2.11 — 2026/12/05

- `apps/GDriveDownloader/PROJECT_RULES.md` 第 2、4、5 節改寫下載機制：實際下載固定照使用者的手動流程，對移除 `range`／`ump` 後的 `videoplayback` 網址發出一次普通 HTTP GET 完整下載，並帶上已登入 WebView2 session 的 cookie 與瀏覽器標頭（User-Agent、Referer、Origin）；取消 1.2.10 的 WebView2 原生下載做法（實機測試下載從未開始），並移除先前「不得使用外部 HTTP client」的規則（該規則依據的 403 只發生在缺少瀏覽器標頭時，實測補上標頭即可正常下載）。另固定回應為文字網址時需跳轉（最多 6 次），以及連續 20 秒收不到資料即視為停滯。

## 1.2.10 — 2026/11/30

- `apps/GDriveDownloader/PROJECT_RULES.md` 第 2 節修正下載機制的根本做法：不得再用 CDP `Fetch.takeResponseBodyAsStream` + `IO.read` 讀取回應位元組寫檔（實測發現多個互不相關的檔案都會卡在完全相同的固定位元組數，代表是該 CDP 路徑本身的固定緩衝區限制，不是網路問題，重試無法解決）；改為固定用 CDP `Fetch.continueResponse` 只改寫 response header 加上 `Content-Disposition: attachment`，把回應交還 Chromium 原生下載管線（`CoreWebView2.DownloadStarting` / `CoreWebView2DownloadOperation`）處理實際的位元組寫檔與進度回報。

## 1.2.9 — 2026/10/16

- `apps/GDriveDownloader/PROJECT_RULES.md` 第 2 節修正「慢速來源完整下載到底」的規則：不得把速度門檻完全設為 0（實測會導致連線真的停滯時完全偵測不到，畫面卡住不報錯），改為保留遠低於一般門檻的最低速度（預設 2 KB/s、暖機 20 秒）分辨「真慢」與「停滯」，停滯時改用全新連線重試固定次數後才視為失敗；另外固定下載進度文字需依大小自動切換 KB／MB 顯示單位，不得固定只用 KB。

## 1.2.8 — 2026/10/15

- `apps/GDriveDownloader/PROJECT_RULES.md` 第 4 節補充兩項固定規則：(1) 同一項目內視訊／音訊兩條串流改為並行下載（各自獨立 `StreamFetcher`），不得回退成先視訊後音訊的循序做法，此規則與「跨項目循序、同一時間僅下載一個項目」並不衝突；(2) 主介面任務清單改採「一個項目一張卡片」呈現，每張卡片需同時顯示執行狀態與視訊／音訊各自的進度條，並提供各自的停止／移除按鈕；下載過程中的位元組數／速度等細節只能呈現在卡片進度條上，不得持續灌進執行紀錄文字區塊。

## 1.2.7 — 2026/09/22

- `apps/GDriveDownloader/PROJECT_RULES.md` 改寫畫質策略與登入狀態判斷權威：不得再使用 `yt-dlp` 或其他靜態猜測畫質清單、複製 cookie 給外部 HTTP client 的做法（實測會被 Google 判定非瀏覽器連線並回應 403）；改為固定用 WebView2 的 Chrome DevTools Protocol 實際播放並監聽 `videoplayback` 請求分類畫質，下載也透過同一個已登入瀏覽器 session 的 CDP `Fetch`/`IO` 串流完成。
- 登入狀態判斷不得再限縮成少數固定 cookie 名稱白名單，改為即時查詢持久化 profile 是否存在 google.com 網域、名稱含 `SID`/`LSID` 的 session cookie。
- 新增 `apps/GDriveDownloader/legacy/`：舊版（Bun + 受控 Chrome/Edge CDP）發行包可還原原始碼快照，僅供追溯，不屬於正式技術線。

## 1.2.6 — 2026/10/31

- 依使用者停用決定，移除 `apps/TravelPlan/` 的 21 個檔案，包括 source、版本歷史與專案文件。
- 刪除範圍限 TravelPlan；其他 APP 保持不變。歷史 commit 保留，未改寫 Git 歷史。
- 同步 AITeam main 共通規則 2.11.0 及母本的三個共通檔案。

## 1.2.5 — 2026/10/14

- 納入個人旅行規劃程式 `apps/TravelPlan`，匯入既有 V0.8.5 測試版 source、Version 歷史及接續文件。
- 新增唯一 `PROJECT_RULES.md` 與 `VERSION`（0.8.5）、`BUILD`（0）；產品版本沿用匯入基準，不因單純入庫升版。
- 原始碼與既有文字文件原樣保存；未提交 EXE、ZIP、執行資料或私密設定。缺少原 assets、Windows 實機尚待驗證的狀態寫入 README。

## 1.2.4 — 2026/09/29

- 新增個人專案 `apps/MediaMerge`：建立唯一 `PROJECT_RULES.md`、`VERSION`（0.1.0）、`BUILD`（0）。
- 固定 `MediaMerge.exe` 為 Windows x64 單檔發行名稱；FFmpeg 於 CI 下載 LGPL build 後內嵌，不將執行檔提交至 Git。
- 固定 `assets/MediaMerge.svg` 為應用程式 icon 唯一來源，由 Windows CI 產生多尺寸 ICO 並嵌入最終 EXE。
- 新增 MediaMerge Windows Build workflow，採 pull request／manual 驗證與 sandbox 預設 3 天 Artifact retention。

## 1.2.3 — 2026/09/22

- `REPO_POLICY.md` 新增 repo-level 預設：本 repo 開發測試包 Actions Artifact 的 `retention-days` 統一預設為 3 天（覆蓋共通母本 14 天的一般預設），適用所有 `apps/<Project>` Build workflow；個別專案需要更長保留時間須在自己的 `PROJECT_RULES.md` 明確例外。
- `ScratchGame`（既有）與 `GDriveDownloader`（另案 PR 同步調整）的 Build workflow 皆已設為 `retention-days: 3`，與此預設一致。

## 1.2.2 — 2026/09/22

- 新增專案 `apps/GDriveDownloader`：建立唯一 `PROJECT_RULES.md`、`VERSION`（0.1.0）、`BUILD`（0），與 `apps/ScratchGame` 各自獨立計版、彼此不共用資源。
- 依共通規則，新增 `apps/*/PROJECT_RULES.md` 屬 repository governance 變更，經 `governance/*` branch 提交本次治理紀錄。

## 1.2.1 — 2026/09/17

- 修正 Governance Check 對共通母本同步的判定：`REPOSITORY_RULES.md`、`COMMON_RULES_VERSION`、`COMMON_RULES_CHANGELOG.md` 的 AITeam common-rules sync 與 sandbox 自己的 repo/project governance 變更分開驗證。
- 共通母本同步仍必須使用 `governance/*` 並一次同步三個 common files，但不再錯誤要求為單純同步升 sandbox `GOVERNANCE_VERSION`；真正修改 `REPO_POLICY.md`、`PROJECT_RULES.md`、Governance workflow 等本地治理時，仍必須同步更新 `GOVERNANCE_VERSION` 與 `GOVERNANCE_CHANGELOG.md`。
- 同步 AITeam Common Rules 2.5.0；新增 binary asset source integrity / derived resource SOP。

## 1.2.0 — 2026/09/14

- 重整 `apps/ScratchGame/PROJECT_RULES.md`，把目前已定案的 ScratchGame 永久規則正式寫入，移除已過時的 Reservation／放棄本張／舊版型假設。
- 固定 `canvas=1` 為 1080×882 基本橫式刮刮樂座標系；所有刮區、符號、票號與程式面額統一使用 Canvas 設計座標。
- 固定主舞台與 Dialog 的視覺責任邊界：主舞台只保留背景→彩券→動態層；正常提示／確認／警告／錯誤改用 ScratchGame 自畫 modal，Windows MessageBox 只保留致命 fallback。
- 固定有限票池改為發行即扣 Remaining、不再使用業務層 Reserved；換票、異常恢復與正常關閉／切換使用者的 Pending Ticket 行為重新定義。
- 固定 gameType / ScratchPack 相容性原則、`gameType="1"` 星星連線規則、`issueSize % ticketsPerBook == 0`、票號格式、`priceDisplay`、設定頁列內操作、硬幣單一 mouse pipeline、結算按鈕與售罄文案等 ScratchGame 專案規則。

## 1.1.0 — 2026/09/13

- 共通規則同步至 2.4.0：一般 Build／Test workflow 統一採 `pull_request` + `workflow_dispatch`；Draft PR 也可正常驗收，不再把 Draft／Ready 當 CI 開關。
- ScratchGame Windows Build workflow 移除 Draft 阻擋與多餘的 `ready_for_review` 觸發；PR 建立、reopen 或新 commit 才會執行必要驗收。
- Local-first、集中修改、少 push、path filter 與 concurrency 繼續作為節省 Token／Actions 的主要方法；不再依賴 manual-only CI。
- sandbox 個人用途定位、公司內容隔離、Wade–Giles、個人 copyright 與 ScratchGame 功能規則均未變更。

## 1.0.0 — 2026/09/13

- sandbox 正式納入 AITeam 共通規則同步體系，採用 Common Rules 2.3.0。
- 建立三層治理架構：共通 `REPOSITORY_RULES.md`、sandbox `REPO_POLICY.md`、`apps/<Project>/PROJECT_RULES.md`。
- sandbox 明確定位為個人用途 Public repository，不承載與個人專案無關的公司、客戶、營運資料或其他組織秘密。
- Wade–Giles（威妥瑪）依共通母本適用於所有需要中文羅馬拼音的個人專案；不引入其他 repository 的公司固定名稱或 company copyright。
- 個人 copyright 預設為 `Copyright © <YEAR> C.C. Liu. All Rights Reserved.`，並新增根 `LICENSE`。
- 建立 `COMMON_RULES_VERSION`、`COMMON_RULES_CHANGELOG.md`、`RULES_INDEX.md`、Governance Check 與手動 Common Rules sync workflow。
- ScratchGame 重複的 Local-first／Token-efficient 規則改由共通母本統一維護，PROJECT_RULES 只保留 ScratchGame 專案特例。
- ScratchGame Windows Build workflow 改為 PR／manual 驗證，避免 merge 後又因 main push 重複建置同一批內容。

