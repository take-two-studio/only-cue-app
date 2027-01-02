import SwiftUI
import AppKit

/// "Export grandMA2 plugin…" config sheet (#688): the full target — sequence
/// name/slot, executor, **timecode slot + Go/Goto command** (Approach C builds a
/// real timecode-pool object, so unlike the live push it uses these) — plus the
/// cue-type filter and pre-flight, then Export → a folder picker, and writing the
/// `.lua` + `.xml`. Shares the per-clip `MA2PushTarget` with the live push sheet.
struct MA2PluginExportSheet: View {

    let source: MA2PluginExportSource
    let cuePointTypes: [CuePointType]
    let framerate: SMPTEFramerate
    let onDismiss: () -> Void

    /// The usable part of a typed name; `nil` for the default, which follows the slot (#954).
    @State private var typedName: String?
    @State private var sequenceSlot: Int
    @State private var timecodeSlot: Int
    @State private var executorPage: Int
    @State private var executorNumber: Int
    @State private var timecodeCommand: MA2TimecodeCommand
    @State private var includedTypeIDs: Set<UUID>
    @State private var preflightIssues: [MA2PushPreflight.Issue] = []
    @State private var writeErrorMessage: String?
    @State private var showingWriteError = false

    init(
        source: MA2PluginExportSource,
        cuePointTypes: [CuePointType],
        framerate: SMPTEFramerate,
        onDismiss: @escaping () -> Void
    ) {
        self.source = source
        self.cuePointTypes = cuePointTypes
        self.framerate = framerate
        self.onDismiss = onDismiss
        let item = source.item
        let saved = item.ma2PushTarget ?? MA2PushTarget(
            sequenceSlot: 1,
            timecodeSlot: 1,
            executorPage: 1,
            executorNumber: 1,
            timecodeCommand: .goto,
            includedTypeIDs: []
        )
        _sequenceSlot = State(initialValue: saved.sequenceSlot)
        _timecodeSlot = State(initialValue: saved.timecodeSlot)
        _executorPage = State(initialValue: saved.executorPage ?? 1)
        _executorNumber = State(initialValue: saved.executorNumber ?? 1)
        _timecodeCommand = State(initialValue: saved.timecodeCommand)
        _includedTypeIDs = State(initialValue: saved.includedTypeIDs)
        _typedName = State(initialValue: MA2Name.saved(
            saved.sequenceName, songName: item.resolvedName, slot: saved.sequenceSlot
        ))
    }

    private var item: MediaItem { source.item }

    private var currentTarget: MA2PushTarget {
        MA2PushTarget(
            sequenceSlot: sequenceSlot,
            timecodeSlot: timecodeSlot,
            executorPage: executorPage,
            executorNumber: executorNumber,
            timecodeCommand: timecodeCommand,
            includedTypeIDs: includedTypeIDs,
            sequenceName: typedName
        )
    }

    private var sequenceName: Binding<String> {
        Binding(
            get: { typedName ?? MA2Name.sanitize(item.resolvedName, fallbackSlot: sequenceSlot) },
            set: { typedName = MA2Name.typed($0, songName: item.resolvedName, slot: sequenceSlot) }
        )
    }

    var body: some View {
        VStack(alignment: .leading, spacing: DS.Space.lg) {
            Text("Export grandMA2 plugin")
                .font(.title2)
                .accessibilityIdentifier("ma2PluginExportSheetTitle")
            Text("\(item.resolvedName) → a .lua + .xml plugin you import and run on the console")
                .font(.callout)
                .foregroundStyle(DS.Color.textSecondary)

            targetCard
            typesCard
            numberingNote
            preflightCard

            Spacer(minLength: DS.Space.sm)
            actionRow
        }
        .padding(DS.Space.xl)
        .frame(minWidth: 480, idealWidth: 480, minHeight: 380)
        .background(DS.Color.panel)
        .overlay(
            RoundedRectangle(cornerRadius: DS.Radius.xl, style: .continuous)
                .strokeBorder(DS.Color.border, lineWidth: 1)
        )
        .clipShape(RoundedRectangle(cornerRadius: DS.Radius.xl, style: .continuous))
        .accessibilityIdentifier("ma2PluginExportSheet")
        .alert("Plugin export failed", isPresented: $showingWriteError) {
            Button("OK", role: .cancel) {}
        } message: {
            Text(writeErrorMessage ?? "")
        }
    }

    private var actionRow: some View {
        HStack {
            Button("Cancel") { onDismiss() }
                .keyboardShortcut(.cancelAction)
            Spacer()
            Button("Export…") { export() }
                .keyboardShortcut(.defaultAction)
                .disabled(!currentTarget.isValid)
                .accessibilityIdentifier("ma2PluginExportButton")
        }
    }

    private var targetCard: some View {
        VStack(alignment: .leading, spacing: DS.Space.sm) {
            Text("Target").dsSectionHeader()
            HStack {
                Text("Sequence name")
                MA2NameField(name: sequenceName)
                    .accessibilityIdentifier("ma2PluginSequenceNameField")
            }
            Grid(alignment: .leading, horizontalSpacing: DS.Space.md, verticalSpacing: DS.Space.xs) {
                GridRow {
                    Text("Sequence slot")
                    TextField("", value: $sequenceSlot, format: .number.grouping(.never))
                        .frame(width: 70)
                        .accessibilityIdentifier("ma2PluginSequenceSlotField")
                    Text("Timecode slot")
                    TextField("", value: $timecodeSlot, format: .number.grouping(.never))
                        .frame(width: 70)
                        .accessibilityIdentifier("ma2PluginTimecodeSlotField")
                }
                GridRow {
                    Text("Executor (page.exec)")
                    HStack(spacing: 2) {
                        TextField("", value: $executorPage, format: .number.grouping(.never))
                            .frame(width: 40)
                            .accessibilityIdentifier("ma2PluginExecutorPageField")
                        Text(".")
                        TextField("", value: $executorNumber, format: .number.grouping(.never))
                            .frame(width: 40)
                            .accessibilityIdentifier("ma2PluginExecutorNumberField")
                    }
                    Text("TC command")
                    Picker("", selection: $timecodeCommand) {
                        Text("Goto").tag(MA2TimecodeCommand.goto)
                        Text("Go").tag(MA2TimecodeCommand.go)
                    }
                    .labelsHidden()
                    .frame(width: 90)
                    .accessibilityIdentifier("ma2PluginTimecodeCommandPicker")
                }
            }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .dsCard()
    }

    private var typesCard: some View {
        VStack(alignment: .leading, spacing: DS.Space.xs) {
            Text("Filter by Type").dsSectionHeader()
            Text("Leave all unchecked to export every cue.")
                .font(.caption)
                .foregroundStyle(DS.Color.textSecondary)
            ScrollView {
                VStack(alignment: .leading, spacing: DS.Space.xs) {
                    ForEach(cuePointTypes) { type in
                        Toggle(type.name, isOn: typeBinding(for: type.id))
                            .accessibilityIdentifier("ma2PluginTypeRow.\(type.id.uuidString)")
                    }
                }
            }
            .frame(maxHeight: 120)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .dsCard()
    }

    @ViewBuilder
    private var numberingNote: some View {
        let count = source.cuesToNumber
        if count > 0 {
            Label("\(count) cue(s) without a number will be numbered.", systemImage: "info.circle")
                .font(.callout)
                .foregroundStyle(DS.Color.textSecondary)
                .accessibilityIdentifier("ma2PluginNumberingNote")
        }
    }

    @ViewBuilder
    private var preflightCard: some View {
        if !preflightIssues.isEmpty {
            VStack(alignment: .leading, spacing: DS.Space.xs) {
                ForEach(Array(preflightIssues.enumerated()), id: \.offset) { _, issue in
                    Label(MA2PushSheet.describe(issue), systemImage: "exclamationmark.triangle")
                        .foregroundStyle(.yellow)
                        .font(.callout)
                }
            }
            .accessibilityIdentifier("ma2PluginPreflightIssues")
        }
    }

    private func typeBinding(for id: UUID) -> Binding<Bool> {
        Binding(
            get: { includedTypeIDs.contains(id) },
            set: { isOn in
                if isOn { includedTypeIDs.insert(id) } else { includedTypeIDs.remove(id) }
            }
        )
    }

    private func export() {
        let target = currentTarget
        guard let preview = bundle(for: target) else { return }

        let folder = pickFolder(for: preview)
        // Not before the panel: its undo step would stay open and take in all that
        // happens meanwhile.
        source.saveTarget(target)
        guard let folder else { return }

        // Again, because OSC and MIDI reach the document while the panel is open.
        guard let bundle = bundle(for: target) else { return }
        do {
            try MA2PluginWriter.write(bundle, toDirectory: folder)
            source.saveNumbers()
            onDismiss()
        } catch {
            writeErrorMessage = error.localizedDescription
            showingWriteError = true
        }
    }

    /// A folder and not a file name: the two files refer to each other, and the console has
    /// to be able to read their names. `nil` if the user cancels, or keeps what is there.
    private func pickFolder(for bundle: MA2PluginBundle) -> URL? {
        let panel = NSOpenPanel()
        panel.canChooseFiles = false
        panel.canChooseDirectories = true
        panel.canCreateDirectories = true
        panel.prompt = String(localized: "Export")
        panel.message = String(localized: "Both the .xml and its _PLUGIN.lua are written next to each other.")
        guard panel.runModal() == .OK, let folder = panel.url else { return nil }

        return MA2PluginWriter.folder(folder, for: bundle, confirm: confirmReplacing)
    }

    private func confirmReplacing(_ files: [String]) -> Bool {
        let alert = NSAlert()
        alert.alertStyle = .warning
        alert.messageText = String(localized: "Replace the plugin that is already in this folder?")
        alert.informativeText = files.joined(separator: "\n")
        let replace = alert.addButton(withTitle: String(localized: "Replace"))
        // Not with Return, which may still be on its way from the folder picker.
        replace.keyEquivalent = ""
        replace.hasDestructiveAction = true
        alert.addButton(withTitle: String(localized: "Cancel"))
        return alert.runModal() == .alertFirstButtonReturn
    }

    /// The plugin for the song as it is now, or `nil` after showing what blocks it.
    private func bundle(for target: MA2PushTarget) -> MA2PluginBundle? {
        let datetime = ISO8601DateFormatter().string(from: Date())
        switch MA2PushRequestBuilder.pluginOutcome(
            item: source.itemToExport(), target: target, framerate: framerate, datetime: datetime
        ) {
        case .blocked(let issues):
            preflightIssues = issues
            return nil
        case .ready(let bundle):
            preflightIssues = []
            return bundle
        }
    }
}
