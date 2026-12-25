# 本機優先的 CI 與 pre-push 把關

狀態：已核准（2026-12-23），issue #865

## 目的

最近 45 次 `dev` push 的 UI 測試共約 17 小時，其中 71% 花在失敗的執行，5 次各空轉約
80 分鐘。最後兩次的症狀符合 mac mini 鎖屏（推論，原始 log 已過期）。

目標：

- 不再使用 mac mini runner，GitHub Actions 只在 PR 時執行。
- 本機能完成的測試都在本機跑，雲端用量降到最低。
- push 前由 hook 確認 `make verify` 與 `make verify-ui` 已經通過。

不做：macOS 虛擬機內的 UI 測試（另外試做）、改動測試內容、處理 UI 測試本身的不穩定。

## 考慮過的做法

| 做法 | 取捨 | 結果 |
| --- | --- | --- |
| A. 雲端只跑 Windows golden vectors | 雲端用量最少；Swift 靠本機把關 | **採用（使用者選擇）** |
| B. A 加上雲端 macOS build 與 unit tests | 多一層保險，但雲端 Xcode 26.6 與本機 27.2 不同 | 不採用 |

hook 的做法：

| 做法 | 取捨 | 結果 |
| --- | --- | --- |
| push 時直接執行測試 | 簡單，但每次 push 都要等，UI 測試還會占用畫面 | 不採用 |
| push 時檢查通過紀錄 | push 幾乎不用等；需要維護紀錄 | **採用（提案）** |

## 設計

### 指令

- `make setup`：設定 `core.hooksPath=.githooks`。每份 clone 執行一次。
- `make verify`：SwiftLint strict、CI 腳本測試、UI 套件覆蓋檢查、xcodegen、build、
  unit tests、C# 測試。
- `make verify-ui`：行為類 UI 測試，沿用目前的 skip 清單、watchdog 與單一測試重試。
  不做整套重跑。開始前若螢幕已鎖定，或 OnlyCue 正在執行，就立即失敗。UI 測試會清除 App
  偏好設定，因此先備份，結束後還原。
- `make ui-baseline`：截圖類測試，取代現有的 `workflow_dispatch` 步驟。

這台 Mac 只有 .NET 11 runtime，而專案是 `net10.0`，所以本機 C# 測試要設定
`DOTNET_ROLL_FORWARD=Major`。

### 通過紀錄

- 測試通過後，紀錄存於 git common dir，不進版控，所有 worktree 共用。
- 紀錄的 key 是相關檔案內容的 hash，不是 commit SHA。改 commit message，或 rebase 後相關檔案
  內容不變，都不必重跑。
- 工作目錄有未 commit 的變更（含未追蹤檔案）時，測試照跑但不留紀錄。
- 測試前後的 hash 不同時，不留紀錄。
- `-only-testing` 之類的局部執行不留紀錄。

| 紀錄 | 相關檔案 |
| --- | --- |
| `verify` | `docs/` 與 `*.md` 以外的所有檔案 |
| `verify-ui` | `OnlyCue/`、`OnlyCueUITests/`、`project.yml`、UI 測試腳本 |

### pre-push hook

對每個要 push 的 ref：

1. 刪除 ref 或 push tag：放行。
2. push 到 `main`：兩份紀錄都必須存在。這是發版關卡。
3. 其他分支：與 `origin/dev` 的 merge-base 比較。只有相關檔案變動時才要求對應紀錄，
   所以純文件變更可直接 push。
4. 缺少紀錄時擋下 push，並印出要執行的指令。

hook 檢查的是**要 push 的 commit**，不是目前的工作目錄。找不到 `origin/dev` 時，
兩份紀錄都要求。

`git push --no-verify` 可略過 hook，這是 git 內建行為，無法禁止。在 GitHub 網頁上按 merge
也不會觸發 hook。

### GitHub Actions

`ci.yml` 只保留 `windows-core`：

- 觸發：`pull_request`，類型為 opened、reopened、synchronize、ready_for_review。
- 路徑：`windows/**`、`golden/**`、`.github/workflows/ci.yml`。
- draft PR 跳過；同一 PR 有新 commit 時取消舊的執行。
- 移除 `push`、`workflow_dispatch` 與 macOS job。

### 連帶修改

- UI skip 清單從 `ci.yml` 移到 `scripts/dev/ui-baseline-suites.txt`，由 `verify-ui` 與 `ui-baseline`
  共用。兩份清單不再可能不一致，`check-ui-test-coverage.sh` 因此簡化為只檢查失效的名稱。
- `machine-busy.sh` 只為共用 runner 而存在，與其測試一併移除，`scripts/dev/test.sh` 同步簡化。
- README 的 CI badge 目前指向 `dev`。`dev` 不再有 CI，badge 會永遠停在紅燈，因此移除。
- 更新 `docs/release.md`（「dev is green」改為兩份紀錄）、`docs/verification.md`、`CLAUDE.md`
  與 PR 模板。

## 接受的取捨

- 合併到 `dev` 後沒有自動測試；兩個 PR 合併後才出現的問題，最晚在 push `main` 時被擋下。
- Swift 測試結果來自開發者的機器，GitHub 上看不到證明。

## 驗收條件

- Given 有 app 程式碼變更且沒有紀錄，When push，Then 被擋下並列出兩個指令。
- Given 兩份紀錄都存在，When push，Then 立即放行。
- Given 只改文件，When push 分支，Then 不需要任何紀錄。
- Given 只改 `OnlyCueTests/`，When push，Then 只要求 `verify`。
- Given 工作目錄不乾淨，When 測試通過，Then 不留紀錄。
- Given 螢幕鎖定，When 執行 `make verify-ui`，Then 數秒內失敗並說明原因。
- Given PR 未碰 `windows/`、`golden/` 或 `ci.yml`，Then 不執行任何 Actions job。

hook 與紀錄邏輯以 bash 測試覆蓋，沿用 `scripts/ci/*.test.sh` 的寫法。

## 合併後的手動步驟

在 mac mini 上停止 runner 並從 GitHub 移除註冊。這也會消除公開 repo 的 fork PR 在該機器上
執行程式碼的風險。

## 增補（2026-12-25，#870）：依平台分流的紀錄

Windows 版（`windows/`）出現後，只改 Windows 的變更仍要在 Mac 跑 `make verify`，因為
`verify` 涵蓋 `docs/` 與 `*.md` 以外的所有檔案。WinUI app 無法在 Mac 建置，Mac 的
`make verify` 也根本沒測到它，所以這個要求既擋住 Windows 開發者，又沒有提供保護。

紀錄改為四種：

| 紀錄 | 相關檔案 | 產生者 |
| --- | --- | --- |
| `verify` | `docs/`、`*.md`、`windows/` 以外的所有檔案（含 `golden/`） | Mac `make verify` |
| `verify-ui` | 不變 | Mac `make verify-ui` |
| `core` | `golden/`，以及 `windows/OnlyCue.sln` 內的共用專案（Core、Services、App.ViewModels 與其測試） | Mac `make verify` **或** Windows `make verify-windows` |
| `windows` | `windows/` 中 `core` 以外的檔案（WinUI app、平台層、UI 測試、腳本、`.slnx`） | Windows `make verify-windows` |

- `make verify` 原本就執行 `dotnet test windows/OnlyCue.sln`，所以同一次通過同時記錄
  `verify` 與 `core`。Mac 開發者依規定把 Swift 契約同步到 C# 時，不需要 Windows 機器。
- `make verify-windows`（`scripts/dev/verify-windows.sh`，Git Bash）執行
  `dotnet test windows/OnlyCue.Windows.slnx`，再以 `ONLYCUE_UI_TESTS=1` 執行 FlaUI UI 測試，
  通過後記錄 `core` 與 `windows`。它會占用螢幕約三分鐘，開始前 OnlyCue 必須關閉。
- `golden/` 同時屬於 `verify` 與 `core`：Swift 與 C# 都讀它，Windows 上改 golden 仍需要 Mac。
- push 到 `main`：`verify`、`verify-ui`、`core` 一律要求；`windows` 只有在要發佈的內容與
  `origin/main` 的 `windows` 相關檔案不同時才要求，因此不含 Windows 變更的 Mac 發版不需要
  Windows 機器。

接受的取捨：Mac 上改共用 C# 專案只由 `core` 把關，不會在本機發現 WinUI app 因 API 改名而
無法建置；這由碰到 `windows/` 的 PR 上的 GitHub Actions（建置整個 `.slnx`）攔下。

驗收條件：

- Given 只改 `windows/OnlyCue.App/`，When push 分支，Then 只要求 `make verify-windows`，
  不要求 `make verify`。
- Given 只改 `windows/OnlyCue.Core/`，When 已有 Mac `make verify` 的通過紀錄，Then 放行。
- Given 只改 `windows/OnlyCue.Core/`，When 已有 `make verify-windows` 的通過紀錄，Then 放行。
- Given 改了 `golden/`，When 只有 `make verify-windows` 的紀錄，Then 仍要求 `make verify`。
- Given push 到 `main` 且 `windows` 相關檔案與 `origin/main` 相同，Then 不要求 `make verify-windows`。
