# 縮短 `make verify-ui` 並精簡測試

狀態：已核准（2026-12-28），issue #909

## 目的

`make verify-ui` 現在要 1070 秒（2026-12-28，`dev`，106 個測試，不含編譯），整段時間都佔用螢幕。
#905 併入後還會多約 62 秒。每次 push App 的變更都要跑一次，所以要縮短，但不能少抓到 bug。

目標：

- 包含 #905 在內，測試時間 **660 秒以內**，不含編譯。取代 issue 原訂的 600 秒。
- 每個移除、合併或搬走的測試，都說得出現在由什麼涵蓋。

不做：

- 改變 App 行為。
- 平行執行 UI 測試，或讓整個 suite 共用一個 App（#603 的狀態外洩問題）。
- 輸入法檢查（#902）、Windows UI 測試、單元測試的速度。

不可接受的結果：為了達標而刪掉仍有作用的行為測試，或讓測試變得不穩定。

## 依據

時間來自 `logs/verify-ui.log`，再加上一次實驗（`MediaEditSheet`、`MenuBarReorganization`、
`WorkspaceLayout`，共 22 個測試）：

- `waitForExistence` 固定 1 秒後才做第一次檢查。276 次等待中，272 次在第一次檢查就成功。
- 改成短間隔檢查後，22 個測試一次全過，時間由 250 秒降為約 180 秒。這是扣除下一點的影響後推算的，
  而且只跑過一次。
- 用 `forceTerminate` 關閉 App 不可行。XCTest 會當成當機，每個測試多花約 20 秒找當機報告。

## 考慮過的做法

| 做法 | 取捨 | 結果 |
| --- | --- | --- |
| A. 照 issue：先查 `exists`，沒有再呼叫 `waitForExistence` | 改動小，但元素只要晚一點出現，仍要等滿 1 秒 | 不採用 |
| B. 短間隔檢查，加上搬移、刪除與合併 | 省最多；要改約 250 處呼叫 | **採用（使用者選擇）** |
| C. B 再加上強制關閉 App | 實驗證明反而更慢 | 不採用 |

## 設計

分成兩個 PR，都進 `dev`。PR 1 先做，風險較低，也讓 PR 2 有時間數據可以比較。

### PR 1：精簡測試

**時間輸出。** `verify-ui.sh` 結束時，不論成敗，都從 log 印出總時間和最慢的 10 個測試。

**局部執行。** 新增 `verify-ui.sh --only <Suite[/test]>...`，不留紀錄。名稱不存在時報錯，因為 xcodebuild
會跑 0 個測試卻回報成功。

**搬到 `ui-baseline-suites.txt`：** `ExportSheet`、`GeneralSettings`、`KeyboardSettings`、
`MA2PushSheet`、`MA2Settings`、`MIDISettings`、`OSCSettings`、`Phase3`、`SplitChannelWaveform`
（皆為 `*ScreenshotTests`）。

- 刪除 `Phase3` 裡兩個沒有內容的測試：`test_cueNotesPopover_…` 與 `test_cueTempoPopover_…`。
- `ExportSheet`、`KeyboardSettings`、`OSCSettings` 的淺色版沒有帶任何 `--ui-test` 參數，不會重設
  偏好設定，結果取決於前一個測試。補上 `--ui-test-reset` 與 `--ui-test-first-launch=suppress`。
- 修正拍錯視窗的截圖（實作時發現）：匯出視窗、Manage Types、Note Overlay、OSC Monitor 與空白文件都被首次啟動
  視窗遮住，OSC 設定拍到 General 分頁。
- `check-ui-test-coverage.sh` 新增規則：任何 `*ScreenshotTests` 不在清單內就失敗。

**補回只有截圖測試檢查過的行為**，共 3 個新測試：

| 新測試 | 檢查 |
| --- | --- |
| grandMA2 批次視窗 | 從 File 選單開啟後，`ma2BatchSheet` 與 `ma2BatchPushButton` 存在 |
| 分聲道波形 | `split-channels` seed 會畫出 `waveformLanes` |
| 設定分頁 | 開啟一次設定視窗，逐一切換 General、Keyboard、OSC、MIDI、grandMA2，各檢查一個控制項 |

匯出視窗不補：XCUITest 讀不到它的內容，原測試只確認選單項目存在，`MenuBarReorganizationUITests`
已經涵蓋。

**刪除：**

| 測試 | 現在由什麼涵蓋 |
| --- | --- |
| `CueListPaneLayoutUITests.test_noInspectorContainer` | 不需要；`cueInspector*` 已不存在於 App |
| `CueListPaneLayoutUITests.test_playheadClockIsPresent` | 下方合併後的時鐘測試 |
| `PlayheadClockHeaderUITests.testClockVisibleAtTopOfCueListPane` | 同上 |
| `EditorModeGatingUITests` | `WorkspaceLayoutUITests.test_cueCommands_workWithTheCueListHidden` |
| `ModeAwareInspectorUITests.test_cueMode_showsCueListInspector` | 同一檔案的 `test_lyricMode_showsLyricsInspector` |
| `ListSelectionHighlightUITests` | `TableSelectionHighlightStylerTests`、`CueRowFillTests` |
| `CueListCurrentCueHighlightUITests` | `CueRowFillTests` |
| `InspectorClockFramerateUITests` | `TimecodeRateChangeUITests`，見下 |

`TimecodeRateChangeUITests` 增加檢查 `playheadFramerateCaption`：切換後為 25 fps，復原後回到
30 fps。它和時鐘讀同一個 `projectFramerate`。不檢查 timecode 數字，因為 seed 的 cue 都在整數秒，
換 frame rate 後數字不變。

**合併**，各用一次啟動，以 `XCTContext.runActivity` 分段：

- `MenuBarReorganizationUITests` 的 6 個唯讀測試，加上 `PlaybackSpeedUITests.test_playbackMenu_hasSpeedItems`。
  會切換設定的 2 個測試維持獨立。
- `TransportControlsUITests` 的 3 個測試。
- `MediaEditSheetUITests` 的識別資訊、LTC 選單與 timecode 欄位。
- `MTCStatusPillUITests` 與 `LTCStatusPillUITests` 的「隱藏」情況。
- 時鐘：`test_clockSitsAboveCueList`、`testClockRendersAsSMPTE`、`testClockVisibleWhenCueSelected`。

合併後的測試在第一個失敗處停止，後面的檢查不會執行。會改變狀態的檢查放在最後。

**改用較短的操作：** `WaveformFollowUITests` 的 8 次放大改按 `⌘=`；`PlaybackSpeedUITests` 只按一次
Speed Up，預期 1.1×。

### PR 2：換掉等待方式

- `Support/` 新增 `appears(within:)`、`disappears(within:)` 與等待任意條件的 helper，每 0.05 秒檢查一次，
  逾時才失敗。
- 取代整個 target 的 `waitForExistence`、`waitForNonExistence` 與 `expectation(for:evaluatedWith:)`。
- `setUpWithError` 只在真的有舊 App 需要關閉時才等，並等到它結束為止。
- `tearDownWithError` 維持 `app.terminate()`，並註明不可改用 `forceTerminate` 的原因。
- SwiftLint 自訂規則禁止在 `OnlyCueUITests/` 直接使用上述 XCTest 等待方法。
- 改寫 `docs/verification.md` 的「UI smoke」一節：目前的 suite、何時該新增 UI 測試、等待的寫法。

確認「某元素不會出現」的檢查，仍要等滿原本的時間，例如 `TransportBarSMPTEGatingUITests` 的 5 秒。

若某個測試因此變得不穩定，就等待它真正需要的狀態，不加回固定的 sleep。

### 與 #905 的關係

不必等 #905。較晚合併的一方要把 `MA2FollowUITests` 改用新的 helper。#905 若尚未併入，驗收時以實測時間
加上 62 秒計算（該 suite 尚未換掉等待方式時的時間）。

## 預估

| | 秒數 |
| --- | --- |
| 目前 | 1070 |
| PR 1 之後 | 約 800 |
| PR 2 之後 | 約 580 |
| 加上 #905 | 約 625 |

測試數量由 106 個減為約 70 個，不含 #905。

## 驗收

- [ ] 同一台 Mac 連續 3 次通過，沒有重試或略過，含 #905 每次都在 660 秒以內。
- [ ] 每個 PR 列出前後時間，以及所有移除、合併、搬走的測試和目前的涵蓋來源。
- [ ] `make ui-baseline` 仍產生原有的截圖，加上搬過去的 9 個 suite 的截圖。
- [ ] `check-ui-test-coverage.sh` 會擋下不在清單內的 `*ScreenshotTests`，並有測試。
- [ ] `verify-ui` 會印出總時間與最慢的 10 個測試，並有測試。
- [ ] 新增與修改的行為檢查，都曾在刻意弄壞對應功能時失敗過。
- [ ] `make verify` 通過，App 行為不變。

完整的 `make verify-ui` 至少要跑 4 次：PR 1 一次，PR 2 三次。其餘以局部執行驗證。
