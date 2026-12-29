# 換掉 UI 測試的等待方式（PR 2）Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 畫面一準備好就繼續測試，不再白等 1 秒，讓 `make verify-ui` 加上 #905 後在 660 秒以內。

**Architecture:** 只改測試、SwiftLint 設定與文件，不改 App。`Support/Waiting.swift` 提供每 0.05 秒檢查一次的等待方法，先用在「確認什麼都沒發生」的檢查，再取代其餘全部的 XCTest 等待方法，最後以 SwiftLint 禁止舊寫法。

**Tech Stack:** Swift / XCUITest、SwiftLint 0.65、bash

**Spec:** `docs/superpowers/specs/2026-12-28-verify-ui-speed-design.md`（本計畫只涵蓋「PR 2」一節）

## 現況（Mac mini M4，2026-12-29，`logs/verify-ui.log`，跑一次）

| | 秒數 |
| --- | --- |
| 全部 71 個測試 | 754 |
| 219 次等待，其中 216 次第一次檢查就成功 | 259 |
| 每個測試開頭固定等 0.5 秒 | 約 36 |

預估完成後 520–560 秒，加上 #905 的 62 秒約 580–620 秒。

## Global Constraints

- 分支 `issues/909-waits`，PR 進 `dev`。不改 `OnlyCue/` 底下任何檔案（驗證時的暫時破壞除外，以 `git restore OnlyCue` 還原）。
- Commit：Conventional Commits，前綴後小寫，不加 `Co-Authored-By` 或任何署名。
- 每 0.05 秒檢查一次，逾時才失敗。各處原本的 timeout 數值不變。
- 不新增固定的 `Thread.sleep`。既有的 sleep 不在範圍內；測試變得不穩定時，改為等待它真正需要的狀態。
- `tearDownWithError` 維持 `app.terminate()`，不可改用 `forceTerminate`。
- 確認「某元素不會出現」的檢查，仍等滿原本的時間。
- UI 測試會佔用螢幕：每次開始前先問使用者，並確認輸入法是 ABC、OnlyCue 已關閉、沒有浮動視窗、螢幕不會鎖定。

## Review Focus

- 錯誤晚一點才出現（例如改名後播放位置才跳走）：以前多等的 1 秒會抓到，縮短後可能漏掉。檢查必須持續 1 秒（Task 2）。
- 畫面還沒畫好就確認「沒有某元素」：會永遠通過。先等同一區塊的其他元素，再持續檢查 1 秒（Task 2）。
- 剛好在時限到的那一刻才成立：逾時前要再檢查最後一次（Task 1）。
- 元素已存在，但動畫未完或還不能點：點擊落空。以連跑 3 次抓出來，改等真正需要的狀態（Task 3、5）。
- 截圖測試太早拍，拍到動畫途中：前後截圖逐張比對（Task 5）。

---

### Task 1: 等待方法與啟動前的等待

**Files:**
- Create: `OnlyCueUITests/Support/Waiting.swift`、`OnlyCueUITests/WaitingUITests.swift`
- Modify: `OnlyCueUITests/Support/OnlyCueUITestCase.swift`（`setUpWithError`、`tearDownWithError` 的註解、`openContextMenu`、`waitForSeedWindow`）

**Interfaces:**
- Produces:
  - `func waitUntil(within timeout: TimeInterval, _ condition: () -> Bool) -> Bool`：成立就立刻回傳 `true`；時限到時再檢查最後一次。
  - `func holds(for duration: TimeInterval, _ condition: () -> Bool) -> Bool`：整段時間都成立才是 `true`；一不成立就立刻回傳 `false`。
  - `XCUIElement.appears(within:) -> Bool`、`disappears(within:) -> Bool`、`staysAbsent(for:) -> Bool`

- [ ] **Step 1: 寫失敗的測試。** `WaitingUITests: XCTestCase`，不啟動 App，所以幾乎不花時間：
  - `test_waitUntil_returnsAtOnce_whenAlreadyTrue`：timeout 5，花費小於 0.5 秒。
  - `test_waitUntil_seesAChangeSoonAfterIt`：0.2 秒後才成立，花費小於 0.6 秒。
  - `test_waitUntil_givesUp`：timeout 0.2，永遠不成立，回傳 `false`，花費至少 0.2 秒。
  - `test_waitUntil_checksOnceMoreAtTheDeadline`：timeout 0，條件成立，回傳 `true`。
  - `test_holds_failsAsSoonAsItChanges`：持續 5 秒，0.2 秒後不成立，回傳 `false`，花費小於 1 秒。
  - `test_holds_lastsTheWholeTime`：持續 0.3 秒，回傳 `true`，花費至少 0.3 秒。
- [ ] **Step 2:** 執行 `xcodegen generate -q`，再執行 `scripts/dev/verify-ui.sh --only WaitingUITests`。預期：編譯失敗，找不到 `waitUntil`。
- [ ] **Step 3:** 實作 `Waiting.swift`，不使用 XCTest 的等待方法。再跑 Step 2，預期 6 個通過。
- [ ] **Step 4:** `setUpWithError` 只在有舊的 OnlyCue 時才強制關閉，並以 `waitUntil(within: 5)` 等到 `runningApplications` 為空；
  仍有殘留就失敗並說明原因。刪除 0.5 秒 sleep。在 `tearDownWithError` 註明 `forceTerminate` 會被當成當機，每個測試多花約 20 秒。
- [ ] **Step 5:** `openContextMenu` 與 `waitForSeedWindow` 改用新方法，timeout 不變。
- [ ] **Step 6:** 先手動開著一份建置好的 OnlyCue（`open` 測試產物，繞過腳本的檢查，直接用 `xcodebuild` 跑一個測試），確認舊的那份被關掉、測試通過。
- [ ] **Step 7:** `scripts/dev/verify-ui.sh --only WaitingUITests CueRowContextMenuUITests AudioSettingsUITests` 通過後 commit：`test(ui): poll for ui state instead of waiting a second (#909)`

### Task 2: 確認「什麼都沒發生」的檢查

**Files:** 下表的測試檔。

**Interfaces:** Consumes Task 1 的 `holds`、`staysAbsent`、`disappears`。

原本靠白等的 1 秒才有機會抓到錯誤，所以改成明確持續 1 秒。最右欄是驗證時暫時弄壞 App 的方式。

| 測試 | 改成 | 暫時破壞 |
| --- | --- | --- |
| `CueDeleteUITests.test_deleteInTheRenumberSheet_…`、`test_deleteWhileEditingAName_…`、`test_deleteInShowAndLyricModes_…` 的 cue 不變 | `holds(for: 1)` 比對 `rowIDs` | 收到操作後延遲 0.5 秒刪掉第一個 cue |
| `CueListSingleClickEditUITests` 改名後播放位置不變 | `holds(for: 1)` 比對時間 | 改名後延遲 0.5 秒跳到該 cue |
| 同檔：⇧ 點選後播放位置不變 | `holds(for: 1)` 比對時間 | ⇧ 點選後延遲 0.5 秒跳到該 cue |
| 同檔：點色條不會開啟文字欄位 | `staysAbsent(for: 1)` | 點色條後延遲 0.5 秒開始編輯 |
| `CueCommandWindowScopeUITests` 兩處「文件不變」 | `holds(for: 1)`，列數為 3 | Duplicate 作用在背景文件 |
| `ShowGoTypePickerUITests`：Cue 模式沒有選單 | `staysAbsent(for: 1)` | 每個模式都顯示 |
| `LTCStatusPillUITests` 兩個「隱藏」檢查 | 一次 `holds(for: 1)` 檢查兩者 | 永遠顯示 |
| `EmptyStateRedesignUITests`：沒有 transport | `staysAbsent(for: 1)` | 永遠顯示 |
| `AudioSettingsUITests`：LTC 關閉時沒有聲道表與裝置選單 | 一次 `holds(for: 1)` 檢查兩者 | 永遠顯示 |
| `TransportBarSMPTEGatingUITests` | `staysAbsent(for: 5)` | 永遠顯示 |
| `ShowModeMediaListUITests`：沒有鉛筆、播放中不切歌 | `staysAbsent(for: 1)`、`staysAbsent(for: 2)` | #912 已驗證過規則；這裡以「永遠顯示鉛筆」和「播放中也切歌」各驗一次 |

舊內容應該消失的檢查，改用 `disappears(within: 5)`，否則畫面晚一點更新就會誤報失敗：`CueListSingleClickEdit` 的 “Lights Up”、
`CueListFadeColumn` 的 “1.5”、`BreakdownReshowLane` 的兩條 lane、`WorkspaceLayout` 的 Media 模組。

- [ ] **Step 1:** 依表修改，跑這 12 個 suite，預期全部通過。
- [ ] **Step 2:** 套用表中的破壞（能同時存在的一起套用，減少佔用螢幕的次數），再跑一次。預期：每一列都因為該檢查失敗。沒有失敗的，先修好測試再繼續。
- [ ] **Step 3:** `git restore OnlyCue`，確認 `git status` 只剩測試檔，再跑一次，預期通過。
- [ ] **Step 4:** Commit：`test(ui): keep watching when nothing should happen (#909)`

### Task 3: 取代其餘的等待

**Files:** `OnlyCueUITests/` 其餘所有使用下列方法的檔案，包含截圖測試；`.swiftlint.yml`

- [ ] **Step 1: 先加規則。** SwiftLint 自訂規則 `xctest_wait`，只檢查 `OnlyCueUITests/`，severity 為 error，不檢查註解與字串，禁止
  `waitForExistence`、`waitForNonExistence`、`waitForExpectations`、`expectation(for:`、`XCTWaiter`。訊息：
  `XCTest checks only once a second. Use appears(within:), disappears(within:) or waitUntil(within:) from Support/Waiting.swift.`
- [ ] **Step 2:** 執行 `swiftlint --strict`。預期：失敗，列出所有尚未取代的位置。
- [ ] **Step 3:** 全部取代，timeout 與失敗訊息不變。檔案內自己寫的輪詢（`waitForRows`、`waitForReadoutPrefix`、`waitForReadoutToLeaveZero`、
  `waitForNewWindow`、`waitForDisappearance`）改為呼叫 `waitUntil`，或在只剩一行時移除。
- [ ] **Step 4:** `swiftlint --strict` 通過，`make verify` 通過。
- [ ] **Step 5:** 跑一次完整的 `make verify-ui`。失敗的測試逐一找出它真正需要等待的狀態，不加 sleep，也不調高 timeout。
- [ ] **Step 6:** Commit：`test(ui): drop xctest's one second waits (#909)`

### Task 4: 文件

**Files:** `docs/verification.md`（「UI smoke」一節）、`docs/progress.md`

- [ ] **Step 1:** 改寫「UI smoke」，並刪除說明它已過時的註記。內容：這裡驗證什麼；何時該新增 UI 測試（單元測試碰不到的行為，例如焦點、選單、視窗、
  拖曳）；等待的寫法（四種情況各用哪個方法）；為什麼「什麼都沒發生」要持續檢查。
- [ ] **Step 2:** Commit：`docs: describe the ui tests and how they wait (#909)`

### Task 5: 驗收

- [ ] **Step 1:** 在 `dev` 與本分支各跑一次 `make ui-baseline`，逐張比對截圖。差異只能來自時間、資料或游標；拍到動畫途中的要修正。
- [ ] **Step 2:** 連續 3 次完整的 `make verify-ui`，各記錄總時間與最慢的 10 個測試。預期：全部通過、沒有重試或略過，每次不超過 598 秒
  （660 減去 #905 的 62 秒）。任何一次失敗或重試，修正後重新計算 3 次。
- [ ] **Step 3:** 依專案流程做 code review，再開 PR（`Closes #909`）。PR 列出前後時間、Task 2 的破壞結果，並提醒 #905 與 #937 併入前要改用新方法，否則
  SwiftLint 會擋下。

## 佔用螢幕的時間

約 80 分鐘，分成四段，每段開始前都會先問：

| 段落 | 約略時間 |
| --- | --- |
| Task 1、2 的局部執行 | 20 分鐘 |
| Task 3 的完整測試 | 10 分鐘 |
| Task 5 的截圖比對 | 15 分鐘 |
| Task 5 的連續 3 次 | 30 分鐘 |
