import Foundation

/// The editing mode of one document window — which surface accepts edits.
/// Per-window working state (held in `@SceneStorage`), not document data.
enum EditorMode: String, CaseIterable, Codable {
    case cue
    case lyric
    case show

    /// Human-readable label for the switcher and menu.
    var title: String {
        switch self {
        case .cue: return "Cue"
        case .lyric: return "Lyric"
        case .show: return "Show"
        }
    }

    /// Cue markers accept select / drag / nudge only in Cue mode.
    var cueMarkersEditable: Bool { self == .cue }

    /// The lyric lane accepts placement / drag only in Lyric mode.
    var lyricsEditable: Bool { self == .lyric }

    /// Show mode is fully read-only.
    var isReadOnly: Bool { self == .show }

    /// The SF Symbol shown leading the segment label — carries mode identity
    /// by shape now that the switcher is achromatic (ADR-023 amendment).
    var symbolName: String {
        switch self {
        case .cue: return "smallcircle.filled.circle"
        case .lyric: return "text.quote"
        case .show: return "lock.fill"
        }
    }
}

/// The single predicate every cue-creation entry point consults (keyboard
/// Add Cue, the digit Add-Cue-of-Type host, OSC `/cue/add`): a cue may only be
/// created when a media item is loaded and the document is not in read-only
/// Show mode (#592).
enum CueCreationGate {
    static func allows(editorMode: EditorMode, hasActiveItem: Bool) -> Bool {
        hasActiveItem && !editorMode.isReadOnly
    }
}

/// Whether clicking a song in the media list may switch to it. During a show a
/// stray click must not cut off the song that is playing (#912), or the next one
/// while it loads (#941). Only for the list: Next Song, Follow MA2 and Auto-Next
/// switch songs while one is playing.
enum MediaListGate {
    static func allowsActivation(editorMode: EditorMode, isPlaying: Bool) -> Bool {
        !(editorMode.isReadOnly && isPlaying)
    }
}
