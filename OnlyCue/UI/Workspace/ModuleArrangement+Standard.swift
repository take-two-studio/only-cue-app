import CoreGraphics

extension ModuleArrangement {

    /// The window as it was before modules could be moved: media, then the
    /// preview above the transport, then the inspector for `mode`.
    static func standard(for mode: EditorMode) -> Self {
        PaneLayout.default.arrangement(for: mode)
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
