# Show 模式鎖住媒體清單

狀態：已核准（2026-12-28），issue #912；換歌空檔的規則於 2026-12-29 核准，issue #941

## 目的

Show 模式是唯讀的，但媒體清單沒有檢查模式。演出中仍能移除、重排、編輯歌曲，誤點另一首歌會切掉正在播的。
這次補上媒體清單與匯入的檢查，不改檔案格式。

不做：setlist 與待命歌曲（#911）；Undo、Manage Types、timecode 設定等其他全專案指令。

## 規則

| 操作 | Show 模式 |
| --- | --- |
| Edit Media、Color、Mute LTC、來源音訊、Remove | 選單項目停用（變灰），不隱藏 |
| 列上的鉛筆 | 不顯示 |
| 拖曳排序、Delete | 沒有作用 |
| 拖檔案進視窗、Import Media 選單與按鈕 | 不匯入；選單與按鈕停用 |
| 點另一首歌，正在播放 | 忽略，播放不中斷，不跳提示 |
| 點另一首歌，下一首正要開始（見「換歌的空檔」） | 忽略，下一首照常播放 |
| 點另一首歌，已暫停、停止或播完 | 切換到那首歌 |
| 已開啟的 Edit Media | 進入 Show 模式時關閉，不儲存草稿 |
| Show in Finder、Send to grandMA2、匯出 plugin、捲動 | 照常 |
| 上一首／下一首、GO、Follow MA2、Auto-Next、relink | 照常 |

Cue 與 Lyric 模式不變。

![Show 模式下的歌曲選單](2026-12-28-show-mode-media-list.png)

## 做法（macOS）

- `EditorMode.swift`：新增純函式 `MediaListGate.allowsActivation(editorMode:isPlaying:)`，比照 `CueCreationGate`。
  能否編輯直接用現有的 `EditorMode.isReadOnly`。
- `ItemListPane`：接收 `editorMode` 與 `engine`，依規則停用控制項。點歌的判斷放在 `selectionBinding`，
  不放在 `CueCommands.setActiveItem`，因為 Follow MA2 也用它。
- `importURLs`：在 Show 模式直接返回。拖放和檔案選擇視窗都經過這裡，所以選檔途中切到 Show 模式也擋得住。
- `AppCommands`：用視窗已經發布的 `moduleMenu.mode` 停用 Import Media。`DocumentView` 收到通知時再檢查一次，
  因為每個開著的文件都會收到（#889）。
- `DocumentEmptyState`：停用 Import Media 按鈕。

風險：點歌被忽略後，清單元件可能仍以為新的那列已選取，暫停後再點同一首就沒有反應。UI 測試要涵蓋這個順序。

## 做法（Windows）

規則放在共用的 view model，在 Mac 上就能測試：

- `MediaLibraryViewModel`：`SetColor`、`SetPlaysOriginalSourceAudio`、`ImportAsync`、`ImportPathsAsync` 在 Show 模式不動作；
  `ActivateAsync` 在播放中忽略，並讓選取回到原本的歌；不重建清單，否則會捲回頂端（#940）。`Remove`、`Move` 已有檢查。
- `DocumentViewModel.RequestSheet`：Show 模式拒絕開啟 Edit Media，雙擊與選單都經過這裡。
- `EditMediaViewModel`：Show 模式拒絕儲存。
- `TimecodeViewModel`：LTC 聲道、Re-detect、Clear 在 Show 模式不動作（#940）。

WinUI 介面（#940）：

- Import Media 的選單項目與按鈕、歌曲右鍵選單的 Edit Media、Color Tag、Source Audio、Remove 變灰。Show in Explorer 與 Relink 照常可用。
- 進入 Show 模式時，已經開著的 Edit Media 會關閉，草稿丟棄。
- 拖檔案進清單時，游標顯示不能放下。
- 播放中點別首歌，選取會回到播放中的歌，清單停在原來捲動的位置。

## 換歌的空檔（#941）

一首歌播完，到下一首載入並開始播放之間，播放器沒有在播，所以點歌會切走。硬碟慢時空檔會變長。

播放器多記一個狀態：下一首正要開始。從選定下一首算起，到它開始播放或載入失敗為止。這段時間點歌的規則和播放中相同。
適用 Auto-Next、上一首／下一首，包含 Mini Player。

- macOS：`PlayerEngine.startSong(_:)` 執行「換歌並播放」的工作，`DocumentView` 與 `MiniPlayerHostView` 的三個呼叫點
  都經過它。`ItemListPane` 點歌時檢查 `isPlayingOrStartingSong`。
  換歌時同一首會載入兩次：一次是 `startSong`，一次是 `DocumentView` 因為作用中的歌改變。所以也要算進「等另一次載入完成才播」，
  以及「較晚的那次把 `rate` 歸零，但播放器其實還在播」。
  所以這裡直接看播放器，不用 `isPlaying`。
- Windows：`DocumentViewModel.ReloadActiveAsync(playWhenLoaded: true)` 期間 `IsStartingSong` 為真，
  `MediaLibraryViewModel.ActivateAsync` 一併檢查。在顯示 relink 或錯誤訊息之前就結束。

不處理：

- Follow MA2（#905）尚未進 `dev`，併入時要接上這個狀態。
- Loop 回到開頭只是 seek，不用載入檔案，空檔極短。
- 檔案一直載入不完時，點歌會持續無效。可以按上一首／下一首，或離開 Show 模式。

## 測試

- Swift 單元測試：`MediaListGate` 的三種模式 × 播放／未播放。
- UI 測試，共用一次啟動：
  1. Cue 模式下 Remove 與 Import Media 可用。
  2. 切到 Show 模式：Remove、Edit Media、Color、來源音訊、Import Media 停用，Show in Finder、Send to grandMA2 可用，沒有鉛筆。
  3. 播放中點第二首：歌曲不變，仍在播放。暫停後再點同一首：切換過去。
  4. 開著 Edit Media 時進入 Show 模式：視窗關閉，名稱不變。
- C# view model 測試：上列每個規則，加上 Cue 模式照常。
- 手動確認：Show 模式下拖曳排序、拖檔案進視窗。這兩項 XCUITest 不易穩定重現。

文件：更新 `docs/ui-sections.md` 與 `docs/architecture.md` 的 Editor modes 一節。
