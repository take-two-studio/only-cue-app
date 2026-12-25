import CoreGraphics

extension ModuleArrangement {

    /// The window as it was before modules could be moved: media, then the
    /// preview above the transport, then the inspector for `mode`.
    static func standard(for mode: EditorMode) -> Self {
        PaneLayout.default.arrangement(for: mode)
    }

    /// The waveform across the whole window, with media, video and the cue list
    /// above it. Show mode has a large clock and the notes instead of the picture.
    static func fullWidthWaveform(for mode: EditorMode) -> Self {
        let isShow = mode == .show
        let clock = ModuleLayout.module(.clock)
        let list = ModuleLayout.group([.cues, .lyrics], front: mode == .lyric ? .lyrics : .cues)
        let top: ModuleLayout = isShow
            ? .row(
                (240, .module(.media)),
                (400, .module(.video)),
                (880, .column((240, clock), (200, .module(.notes)))),
                (394, list)
            )
            : .row(
                (240, .module(.media)),
                (668, .module(.video)),
                (360, .column((ModuleKind.clock.minimumSize.height, clock), (300, list), (140, .module(.notes))))
            )
        let hidden: Set<ModuleKind> = switch mode {
        case .cue: [.lyrics, .notes]
        case .lyric: [.clock, .cues, .notes]
        case .show: [.media, .video, .lyrics]
        }
        return Self(
            .column((440, top), (228, .module(.waveform)), (ModuleKind.transportHeight, .module(.transport))),
            hidden: hidden
        )
    }
}

extension PaneLayout {

    /// This phase-A arrangement as modules. Widths carry over, and a collapsed
    /// pane becomes hidden modules, which come back at the width they had.
    func arrangement(for mode: EditorMode) -> ModuleArrangement {
        let layout = ModuleLayout.row(
            (max(sidebarWidth, ModuleKind.media.minimumSize.width), .module(.media)),
            (668, .column(
                (480, .module(.video)),
                (200, .module(.waveform)),
                (ModuleKind.transportHeight, .module(.transport))
            )),
            (max(inspectorWidth, ModuleKind.cues.minimumSize.width), .column(
                (ModuleKind.clock.minimumSize.height, .module(.clock)),
                (460, .group([.cues, .lyrics], front: mode == .lyric ? .lyrics : .cues)),
                (160, .module(.notes))
            ))
        )
        var hidden: Set<ModuleKind> = mode == .lyric ? [.clock, .cues, .notes] : [.lyrics, .notes]
        if isSidebarCollapsed { hidden.insert(.media) }
        if isInspectorCollapsed { hidden.formUnion([.clock, .cues, .lyrics, .notes]) }
        return ModuleArrangement(layout, hidden: hidden)
    }
}
