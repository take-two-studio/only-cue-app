namespace OnlyCue.App.ViewModels.Localization;

/// <summary>
/// zh-Hant for the menu-bar and dialog words macOS takes from AppKit rather
/// than from <c>Localizable.xcstrings</c> (File, Edit, Save As…, Exit…). Only
/// consulted when the shared catalog has no translation, so the catalog stays
/// the source of truth for everything it covers (ADR-035). Wording follows the
/// Windows zh-TW shell.
/// </summary>
internal static class PlatformChromeStrings
{
    public static readonly IReadOnlyDictionary<string, string> TraditionalChinese = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["File"] = "檔案",
        ["Edit"] = "編輯",
        ["View"] = "顯示方式",
        ["Help"] = "說明",
        ["New"] = "新增",
        ["Open…"] = "開啟…",
        ["Open Recent"] = "最近使用的項目",
        ["Save"] = "儲存",
        ["Save As…"] = "另存新檔…",
        ["Close"] = "關閉",
        ["Exit"] = "結束",
        ["Undo"] = "復原",
        ["Redo"] = "取消復原",
        ["Undo %@"] = "復原 %@",
        ["Redo %@"] = "取消復原 %@",
        ["Delete"] = "刪除",
        ["Settings"] = "設定",
        ["Settings…"] = "設定…",
        ["Select All Cues"] = "選取所有 Cue",
        ["Untitled"] = "未命名",
        ["OK"] = "確定",
        ["Cancel"] = "取消",
        ["Don’t Save"] = "不要儲存",
        ["Your changes will be lost if you don’t save them."] = "如果不儲存，所做的變更將會遺失。",
        ["Show Media Sidebar"] = "顯示媒體側邊欄",
        ["Show Inspector"] = "顯示檢閱器",
        ["Follow Playhead"] = "跟隨播放頭",
        ["Previous Song"] = "上一首",
        ["Next Song"] = "下一首",
        ["Keyboard Shortcuts"] = "鍵盤快速鍵",
        ["About OnlyCue"] = "關於 OnlyCue",
        ["Send Songs to grandMA2…"] = "將多首歌曲送到 grandMA2…",
        ["Auto-Number Cues"] = "自動編號 Cue",
        ["Renumber…"] = "重新編號…",
        ["Mini Player"] = "迷你播放器",
        ["Show Main Window"] = "顯示主視窗",
        ["No active cue"] = "沒有作用中的 Cue",
        ["Playback progress"] = "播放進度",
        ["Remove"] = "移除",
        ["Color Tag"] = "顏色標籤",
        ["None"] = "無",
        ["Add Type"] = "新增類型",
        ["Relaunch"] = "重新啟動",
        ["Scan Network"] = "掃描網路",
        ["Generate LTC"] = "產生 LTC",
        ["Output device"] = "輸出裝置",
        ["Channel roles"] = "聲道角色",
        ["No channel is assigned to Track L / Track R — the media’s audio will be silent on this device while LTC is on."] =
            "沒有聲道指派給 Track L / Track R — LTC 開啟時，媒體的音訊在此裝置上不會有聲音。",
        ["LTC level"] = "LTC 音量",
        ["Send MIDI Timecode"] = "送出 MIDI Timecode",
        ["MTC destination"] = "MTC 目的地",
        ["MIDI input"] = "MIDI 輸入",
        ["Learn"] = "學習",
        ["Clear"] = "清除",
        ["Drop audio or video here"] = "將音訊或視訊拖放到這裡",
        ["No media"] = "沒有媒體",
        ["Click to import audio or video, or drop files here."] = "按一下以匯入音訊或視訊，或將檔案拖放到這裡。",
        ["Remove from Recents"] = "從最近使用的項目中移除",
        ["Timeline Breakdown"] = "時間軌分解",
        ["Song"] = "歌曲",
        ["MA name"] = "MA 名稱",
        ["%lld cue(s) have no cue number."] = "有 %lld 個 Cue 沒有編號。",
        ["Cue number %@ is used by %lld cues."] = "Cue 編號 %@ 有 %lld 個 Cue 重複使用。",
        ["The cues have changed. Nothing was sent. Open the sheet again to check them."] = "Cue 已經改變，沒有送出任何內容。請重新開啟這個視窗確認。",
        ["%lld cue(s) without a number will be numbered."] = "有 %lld 個沒有編號的 Cue 會自動編號。",
        ["Slot"] = "編號",
        ["Executor"] = "Executor",
        ["%lld songs will be sent with the same name, “%@”."] = "有 %lld 首歌會以相同的名稱「%@」送出。",
        ["“%@” has no characters that grandMA2 can show. It will be sent as “%@”."] = "「%@」沒有 grandMA2 能顯示的文字，會以「%@」送出。",
        ["“%@” has cue names that grandMA2 cannot show (%lld). The console will show only their numbers."] = "「%@」有 grandMA2 無法顯示的 Cue 名稱（%lld 個），控台上只會顯示編號。",
        ["“%@” has notes that grandMA2 cannot show (%lld). They will not be sent."] = "「%@」有 grandMA2 無法顯示的備註（%lld 則），不會送出。"
    };
}
