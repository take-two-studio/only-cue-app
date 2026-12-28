# 精簡 `make verify-ui`（PR 1）Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 搬走截圖測試、刪除無效測試、合併唯讀測試，讓 `make verify-ui` 由 1070 秒降到約 800 秒，並印出測試時間。

**Architecture:** 只改測試與腳本，不改 App。先做時間輸出與局部執行，後面的 task 才能安全地單獨跑 UI 測試。等待方式留到 PR 2。

**Tech Stack:** Swift / XCUITest、bash、xcodegen、SwiftLint

**Spec:** `docs/superpowers/specs/2026-12-28-verify-ui-speed-design.md`（本計畫只涵蓋「PR 1」一節）

## Global Constraints

- 分支 `issues/909`，PR 進 `dev`。不改 `OnlyCue/` 底下任何檔案（驗證時的暫時破壞除外，必須還原）。
- Commit：Conventional Commits，前綴後小寫，不加 `Co-Authored-By` 或任何署名。
- 測試類別繼承 `OnlyCueUITestCase`，以 `launchApp(seed:extraArguments:)` 啟動。
- 這個 PR 仍使用 `waitForExistence`；不新增固定的 `Thread.sleep`。
- 合併的測試以 `XCTContext.runActivity(named:)` 分段，會改變狀態的檢查放最後。
- UI 測試會佔用螢幕：執行前先問使用者，並確認輸入法是 ABC、OnlyCue 已關閉、沒有浮動視窗。
- 新增或修改的行為檢查，都要先故意弄壞 App 並看到它失敗，再用 `git restore OnlyCue` 還原。

## Review Focus

- `--only` 的名稱打錯：xcodebuild 會跑 0 個測試卻回報成功；必須失敗並指出名稱（Task 1）。
- 測試重試過：同一測試會出現兩次；總時間要包含兩次，清單要看得出失敗（Task 1）。
- log 裡沒有任何測試（編譯或啟動失敗）：不印出空表格，也不改變結束碼（Task 1）。
- `⌘=` 沒有生效：現有的 0.12 誤差在完全沒放大時也會通過（約 0.22）；收緊到 0.05（Task 5）。
- 選單沒關好就開下一個：合併後的選單測試，每段都要限定在該選單內查詢，並以 Escape 收尾（Task 4）。

---

### Task 1: 時間輸出與局部執行

**Files:**
- Create: `scripts/dev/ui-test-times.sh`
- Modify: `scripts/dev/verify-ui.sh`
- Test: `scripts/dev/verify-ui.test.sh`

**Interfaces:**
- Produces: `scripts/dev/ui-test-times.sh <log>`；`scripts/dev/verify-ui.sh --only <Suite[/test]>...`

- [ ] **Step 1: 寫失敗的測試。** 在 `verify-ui.test.sh` 把 `ui-test-times.sh` 一併複製到假 repo，並在假 repo 建立
  `OnlyCueUITests/AlphaUITests.swift`（內容 `final class AlphaUITests: OnlyCueUITestCase {`、`func test_a() {}`、`}`）。
  `test_output` 使用真實格式的行，例如
  `Test Case '-[OnlyCueUITests.AlphaUITests test_a]' failed (2.500 seconds).`

```bash
echo "the slowest tests are listed"        # 12 個測試，test_1 … test_12 各 1 … 12 秒，其中 test_12 先 failed 再 passed
check "totals every attempt" says "UI tests: 90 s, 13 runs"
check "lists the slowest first" says "12.0 s  failed  AlphaUITests.test_12"
check "stops at ten" lacks "AlphaUITests.test_3"

echo "no tests ran"                        # test_output=""，xcodebuild 回傳 65
check "keeps the exit status" exits 65
check "prints no summary" lacks "UI tests:"

echo "one suite can be run on its own"
run no no 0 --only AlphaUITests AlphaUITests/test_a
check "selects the suite" called "-only-testing:OnlyCueUITests/AlphaUITests "
check "selects the test" called "-only-testing:OnlyCueUITests/AlphaUITests/test_a"
check "leaves no record" not_recorded
check "keeps the build" not_called "^clean --build"

echo "a misspelled suite is refused"
run no no 0 --only GoneUITests
check "exits 2" exits 2
check "names it" says "GoneUITests"
check "never builds" not_called xcodebuild
```

  `not_recorded` 的案例要放在 "a passing suite" 之前，否則紀錄已經存在。

- [ ] **Step 2:** 執行 `scripts/dev/verify-ui.test.sh`。預期：新案例 FAIL，舊案例 ok。
- [ ] **Step 3: 實作 `ui-test-times.sh`。** 每一次執行算一筆（重試也算），依秒數由大到小列出前 10 筆，
  格式如測試所示；沒有任何測試時不輸出，結束碼 0。以 `LC_ALL=C` 排序。
- [ ] **Step 4: 實作 `verify-ui.sh`。** 測試結束後一律呼叫 `ui-test-times.sh "$log"`，不影響 `status`。
  `--only` 至少要一個名稱；suite 或 test 在 `OnlyCueUITests/` 找不到 `class <Suite>` 或 `func <test>` 時，
  在編譯前結束，結束碼 2。局部執行與 `--baseline` 一樣不留紀錄、保留編譯產物。更新檔案開頭的用法說明。
- [ ] **Step 5:** 再跑 Step 2 的指令，預期全部 ok。另以 `scripts/dev/ui-test-times.sh logs/verify-ui.log` 確認輸出
  `UI tests: 1070 s, 106 runs`，第一名是 `WaveformFollowUITests`。
- [ ] **Step 6:** `git commit -m "chore(test): show ui test times and allow running one suite (#909)"`

### Task 2: 搬走截圖 suite

**Files:**
- Modify: `scripts/ci/check-ui-test-coverage.sh`、`scripts/dev/ui-baseline-suites.txt`
- Modify: `OnlyCueUITests/Phase3ScreenshotTests.swift`、`ExportSheetScreenshotTests.swift`、
  `KeyboardSettingsScreenshotTests.swift`、`OSCSettingsScreenshotTests.swift`
- Test: `scripts/ci/check-ui-test-coverage.test.sh`

- [ ] **Step 1: 寫失敗的測試。** 在既有案例之後，於 `$tmp/suites/nested/` 加入
  `final class CharlieScreenshotTests: XCTestCase {}`，再檢查：

```bash
expect "a screenshot suite missing from the list" 1 'AlphaTests\n'
expect "a listed screenshot suite" 0 'AlphaTests\nCharlieScreenshotTests\n'
```

- [ ] **Step 2:** 執行 `scripts/ci/check-ui-test-coverage.test.sh`。預期：第一個新案例 FAIL。
- [ ] **Step 3: 實作規則。** `--suite-dir` 底下（含子目錄）每個名稱以 `ScreenshotTests` 結尾的 class 都必須在清單內，
  否則印出 `not in the list: '<名稱>'`，結束碼 1。更新檔案開頭的說明。
- [ ] **Step 4:** 執行 `scripts/ci/check-ui-test-coverage.sh`。預期：失敗，並列出 spec 的 9 個 suite。
- [ ] **Step 5:** 把這 9 個加入 `ui-baseline-suites.txt`，維持字母順序與結尾換行。再跑 Step 2 的指令，預期全部 ok。
- [ ] **Step 6:** 刪除 `Phase3` 的 `test_cueNotesPopover_darkMode_visualBaseline` 與
  `test_cueTempoPopover_darkMode_visualBaseline`，並修正檔案開頭「7 surfaces」與 `ci.yml` 的過時說明。
- [ ] **Step 7:** `ExportSheet`、`KeyboardSettings`、`OSCSettings` 的啟動參數，兩種外觀都加上
  `--ui-test-reset` 與 `--ui-test-first-launch=suppress`。
- [ ] **Step 8:** `git commit -m "test(ui): move screenshot suites out of verify-ui (#909)"`

### Task 3: 補回只有截圖測試檢查過的行為

**Files:**
- Create: `OnlyCueUITests/MA2BatchSheetUITests.swift`、`SplitChannelWaveformUITests.swift`、`SettingsPanesUITests.swift`

- [ ] **Step 1: 寫三個測試**，各附 Given/When/Then 註解：

| 測試 | 操作 | 斷言 |
| --- | --- | --- |
| `MA2BatchSheetUITests.test_sendToGrandMA2_opensTheBatchSheet` | seed `.setListActI`；File → `Send to grandMA2…` | `ma2BatchSheet`、`ma2BatchPushButton` 出現 |
| `SplitChannelWaveformUITests.test_splitChannels_drawsOneLanePerChannel` | seed `.splitChannels`，`extraArguments: ["-splitWaveformChannels", "1"]` | 15 秒內出現 `waveformLanes` |
| `SettingsPanesUITests.test_everyTab_showsItsPane` | seed `.threeCuesAt1And3And6`；`SettingsWindowFinder.open`；逐一點選分頁 | 見下 |

  分頁與控制項：General `languagePicker`、Keyboard `keymapChord.importMedia`、OSC `oscEnableToggle`、
  MIDI `midiDevicePicker`、grandMA2 `ma2HostField`。分頁以 `radioButtons` 查詢，沒有則用 `buttons`
  （同 `MSCReceiveUITests.openSettings`）；控制項以 `descendants(matching: .any)[id].firstMatch` 查詢。
  Audio 已由 `AudioSettingsUITests` 涵蓋。

- [ ] **Step 2:** `xcodegen generate`，再執行
  `scripts/dev/verify-ui.sh --only MA2BatchSheetUITests SplitChannelWaveformUITests SettingsPanesUITests`。預期：3 個通過。
- [ ] **Step 3: 確認會失敗。** 暫時移除 `ma2BatchPushButton` 的 identifier、讓 `WaveformContainer` 不畫 lanes、
  移除 `OSCSettingsView()` 分頁，重跑 Step 2。預期：3 個都失敗，訊息指出正確的元素。執行 `git restore OnlyCue`。
- [ ] **Step 4:** `git commit -m "test(ui): keep the checks only screenshot suites made (#909)"`

### Task 4: 刪除與合併

**Files:**
- Delete: `CueListPaneLayoutUITests.swift`、`EditorModeGatingUITests.swift`、`ListSelectionHighlightUITests.swift`、
  `CueListCurrentCueHighlightUITests.swift`、`InspectorClockFramerateUITests.swift`（皆在 `OnlyCueUITests/`）
- Modify: `TimecodeRateChange`、`PlayheadClockHeader`、`ModeAwareInspector`、`MenuBarReorganization`、`PlaybackSpeed`、
  `TransportControls`、`MediaEditSheet`、`LTCStatusPill`、`MTCStatusPill`（皆為 `OnlyCueUITests/*UITests.swift`）

- [ ] **Step 1: frame rate。** `TimecodeRateChangeUITests` 既有流程中，切換後加 `expect(caption, "25 fps")`，
  復原後加 `expect(caption, "30 fps")`；`caption` 是 `window.staticTexts["playheadFramerateCaption"]`。
  若 sheet 開啟時讀不到它，改為按 Done 關閉後再檢查，復原也在關閉後進行。
- [ ] **Step 2: 合併。** 保留原有的每一個斷言與 issue 編號註解，只減少啟動次數：

| 新測試 | 取代 |
| --- | --- |
| `PlayheadClockHeaderUITests.test_clock_sitsAboveTheList_readsAsSMPTE_andStaysWhenACueIsSelected` | `test_clockSitsAboveCueList`、`testClockRendersAsSMPTE`、`testClockVisibleWhenCueSelected`，以及兩個「時鐘存在」測試 |
| `MenuBarReorganizationUITests.test_menus_offerTheirItems` | 6 個唯讀測試，加上 `PlaybackSpeedUITests.test_playbackMenu_hasSpeedItems` |
| `TransportControlsUITests.test_transport_showsItsControls_atTheBottom_andPlays` | 原有 3 個 |
| `MediaEditSheetUITests.test_editSheet_showsItsFields_andHoldsAFullTimecode` | 識別資訊、LTC 選單、timecode 欄位 |
| `LTCStatusPillUITests.testPillsAreHidden_whenLTCAndMTCOutputAreDisabled` | LTC 與 MTC 的「隱藏」測試 |

  選單測試分 File、Cue、Playback、View 四段，各段只開一次選單。File 段保留 Welcome 不存在、順序與 9 個項目的檢查。
  `test_viewMenuToggles_…` 與 `test_autoScrollWaveform_…` 不動。
- [ ] **Step 3:** 刪除上列 5 個檔案與 `ModeAwareInspectorUITests.test_cueMode_showsCueListInspector`。
- [ ] **Step 4:** `xcodegen generate`，再以 `--only` 執行 9 個修改過的 suite。預期：全部通過，沒有略過。
- [ ] **Step 5: 確認會失敗。** 一次套用下列破壞後重跑受影響的 5 個 suite，預期各自失敗，再執行 `git restore OnlyCue`：
  時鐘 caption 固定為 30 fps；移除 `Snap to Nearest Bar` 選單項目；移除 `transportNextSong` 的 identifier；
  移除 `mediaEditIdentity` 的 identifier；`LTCStatusPill` 一律顯示。
- [ ] **Step 6:** `git commit -m "test(ui): drop and merge overlapping ui tests (#909)"`

### Task 5: 縮短操作

**Files:**
- Modify: `OnlyCueUITests/WaveformFollowUITests.swift`、`OnlyCueUITests/PlaybackSpeedUITests.swift`

- [ ] **Step 1:** `WaveformFollowUITests` 先只把 `accuracy` 由 `0.12` 改為 `0.05`，並暫時拿掉放大迴圈。以 `--only` 執行，
  預期 FAIL（約 0.22）。這證明收緊後能抓到「沒有放大」。
- [ ] **Step 2:** 迴圈改為 8 次 `app.typeKey("=", modifierFlags: .command)`。
- [ ] **Step 3:** `PlaybackSpeedUITests.test_speedUpMenuItem_showsBadgeWithIncreasedRate` 只按一次 Speed Up，badge 預期 `"1.1×"`。
- [ ] **Step 4:** 以 `--only` 執行兩個 suite。預期：通過，log 的 `PLAYHEAD fraction` 約 0.333。
- [ ] **Step 5:** `git commit -m "test(ui): zoom by shortcut and speed up once (#909)"`

### Task 6: 文件、完整驗證與 PR

**Files:**
- Modify: `docs/verification.md`（「Which suites run where」一節）

- [ ] **Step 1:** 補上三點：`*ScreenshotTests` 沒列入清單會讓檢查失敗；`verify-ui.sh --only` 的用法與不留紀錄；
  結束時會列出最慢的 10 個測試。「UI smoke」的改寫留到 PR 2。
- [ ] **Step 2:** `git commit -m "docs: describe the pruned ui gate (#909)"`，再執行 `make verify`。預期：通過並留下紀錄。
- [ ] **Step 3:** 問過使用者後執行 `make ui-baseline`。預期：通過，log 的 `[screenshot] wrote` 包含這 16 個檔案：
  `export-sheet`、`export-sheet-dark`、`general-settings-dark`、`keyboard-settings`、`keyboard-settings-dark`、
  `ma2-batch-sheet-dark`、`ma2-settings-dark`、`midi-settings-dark`、`osc-settings`、`osc-settings-dark`、
  `overlay-notes-projected-dark`、`sheet-edit-media-dark`、`sheet-first-launch-dark`、`sheet-manage-types-dark`、
  `sheet-note-overlay-dark`、`split-channels-waveform-dark`。打開 3 個淺色或重設過的截圖，確認沒有被首次啟動視窗遮住。
- [ ] **Step 4:** 執行 `make verify-ui`。預期：通過、沒有略過、約 70 個測試、總時間約 800 秒。記下實際數字。
- [ ] **Step 5:** 以 `code-review` 檢查分支差異，處理問題。改到測試或腳本就重跑對應的驗證。
- [ ] **Step 6:** push 並以 `gh-pr` skill 開 PR，使用 `.github/PULL_REQUEST_TEMPLATE/perf.md`。內文列出前後時間，以及 spec
  兩張表中每個搬走、刪除、合併的測試和目前的涵蓋來源。寫 `Part of #909`，不寫 `Closes`，因為還有 PR 2。
