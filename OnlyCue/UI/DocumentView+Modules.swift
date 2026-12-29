import SwiftUI

/// What each module of the document window shows.
extension DocumentView {

    /// Modules with nothing to show for `item`, so they give up their space.
    ///
    /// An audio item has no picture. With no item at all, the video module holds
    /// the import prompt and the waveform and transport have nothing to act on.
    /// If that would leave the window empty, everything stays.
    static func absentModules(for item: MediaItem?, in arrangement: ModuleArrangement) -> Set<ModuleKind> {
        let absent: Set<ModuleKind> = switch item?.media.kind {
        case .video: []
        case .audio: [.video]
        case nil: arrangement.isInFront(.video) ? [.waveform, .transport] : [.transport]
        }
        return Set(arrangement.visible).isSubset(of: absent) ? [] : absent
    }

    private var hasPicture: Bool { document.model.activeItem?.media.kind == .video }

    var workspace: some View {
        let arrangement = currentArrangement
        return WorkspaceView(
            arrangement: arrangement,
            absent: Self.absentModules(for: document.model.activeItem, in: arrangement),
            detail: moduleDetail,
            onChange: { currentArrangement = $0 },
            content: moduleContent
        )
    }

    private func moduleDetail(_ kind: ModuleKind) -> String? {
        guard let item = document.model.activeItem else { return nil }
        return switch kind {
        case .cues: CueListPane.countText(for: item.cues.count)
        case .lyrics: LyricsInspectorPane.lineCountText(for: item.lyrics.lines.count)
        default: nil
        }
    }

    @ViewBuilder
    private func moduleContent(_ kind: ModuleKind) -> some View {
        switch kind {
        case .media:
            ItemListPane(document: document, engine: engine, editorMode: editorMode, onDropURLs: importURLs)
        case .video:
            if let item = document.model.activeItem {
                VideoPane(engine: engine, hasPicture: hasPicture)
                    .modifier(PreviewOverlays(item: item, engine: engine, activeCueTypeID: showGoTypeID))
            } else {
                DocumentEmptyState(canImport: !editorMode.isReadOnly, onImport: { showImporter = true })
                    .padding(DS.Space.sm)
            }
        case .waveform:
            waveformModule
        case .transport:
            transportModule
        case .clock:
            PlayheadClockPane(document: document, engine: engine)
        case .cues:
            CueListPane(document: document, engine: engine, selection: $cueSelection, editorMode: editorMode)
        case .lyrics:
            LyricsInspectorPane(
                document: document,
                engine: engine,
                lyricsCursor: $lyricsCursor,
                editorMode: editorMode
            )
        case .notes:
            NotesPane(cue: document.model.activeItem?.activeCue(at: engine.currentTime, typeID: showGoTypeID))
        }
    }

    /// The LTC ruler stays under the waveform: they share zoom, scroll and the
    /// playhead line, which only line up at the same width (#669).
    @ViewBuilder private var waveformModule: some View {
        if let item = document.model.activeItem {
            VStack(spacing: 0) {
                TimelinePane(
                    document: document,
                    engine: engine,
                    item: item,
                    selectedCueIDs: cueSelection,
                    onSelectCue: { cueSelection = [$0] },
                    onToggleCue: { cueSelection.formSymmetricDifference([$0]) },
                    editorMode: editorMode,
                    lyricsCursor: $lyricsCursor,
                    waveformZoom: waveformZoom
                )
                .frame(maxWidth: .infinity, maxHeight: .infinity)
                .modifier(PreviewOverlays(
                    item: item,
                    engine: engine,
                    activeCueTypeID: showGoTypeID,
                    isOn: !(hasPicture && currentArrangement.isInFront(.video))
                ))
                if ltcRoutingStore.settings.isEnabled {
                    LTCStrip(
                        item: item,
                        framerate: document.model.timecodeSettings.framerate,
                        duration: item.media.duration,
                        engine: engine,
                        zoom: waveformZoom
                    )
                    .padding(.horizontal, PreviewLayout.trackContentInset)
                }
            }
            .background(DS.Color.surfaceSunken)
        } else {
            DocumentEmptyState(canImport: !editorMode.isReadOnly, onImport: { showImporter = true })
                .padding(DS.Space.sm)
        }
    }

    private var transportModule: some View {
        let item = document.model.activeItem
        return TransportControls(
            engine: engine,
            cues: item?.cues ?? [],
            mediaDuration: item?.media.duration ?? 0,
            timecodeSettings: document.model.timecodeSettings,
            activeItem: item,
            playbackMode: document.model.playbackMode,
            onStepPrevCue: { stepPlayhead(.previous) },
            onStepNextCue: { stepPlayhead(.next) },
            onStepPrevSong: { stepSong(.previous) },
            onStepNextSong: { stepSong(.next) },
            canStepPrevSong: canStepPrevSong,
            canStepNextSong: canStepNextSong,
            activeCueTypeID: showGoTypeID,
            onGo: editorMode == .show ? { performGo() } : nil
        )
        .frame(maxHeight: .infinity)
    }
}

extension CueListPane {

    /// The total shown in the module header.
    static func countText(for count: Int) -> String {
        count == 1 ? "1 cue" : "\(count) cues"
    }
}
