import CoreGraphics
import Foundation

/// One region of the document window that can be placed on its own (#872).
/// The raw value is stored in saved workspaces, so never rename a case.
enum ModuleKind: String, Codable, CaseIterable, Identifiable {
    case media, video, waveform, transport, clock, cues, lyrics, notes

    var id: String { rawValue }

    var title: String {
        switch self {
        case .media: String(localized: "Media")
        case .video: String(localized: "Video")
        case .waveform: String(localized: "Waveform")
        case .transport: String(localized: "Transport")
        case .clock: String(localized: "Clock")
        case .cues: String(localized: "Cue List")
        case .lyrics: String(localized: "Lyrics")
        case .notes: String(localized: "Notes")
        }
    }

    /// The smallest size the module is usable at, including its header.
    var minimumSize: CGSize {
        switch self {
        case .media: CGSize(width: 240, height: 140)
        case .video: CGSize(width: 240, height: 150)
        case .waveform: CGSize(width: 420, height: 180)
        case .transport: CGSize(width: 560, height: Self.transportHeight)
        case .clock: CGSize(width: 240, height: 116)
        case .cues: CGSize(width: 300, height: 180)
        case .lyrics: CGSize(width: 260, height: 180)
        case .notes: CGSize(width: 200, height: 110)
        }
    }

    static let headerHeight: CGFloat = 28

    /// The transport is one row of controls, so extra height is wasted on it.
    static let transportHeight: CGFloat = 80

    /// Whether the module takes up the slack when its surroundings get wider or
    /// taller. The rest keep the size the user gave them, the way the sidebar and
    /// inspector always have.
    func isElastic(along axis: ModuleLayout.Axis) -> Bool {
        switch self {
        case .video, .waveform: true
        case .media, .cues, .lyrics: axis == .column
        case .transport, .clock, .notes: false
        }
    }

    /// Whether the module can share an area with others. The transport can't,
    /// or the playback controls could end up behind another tab.
    var allowsTabs: Bool { self != .transport }
}
