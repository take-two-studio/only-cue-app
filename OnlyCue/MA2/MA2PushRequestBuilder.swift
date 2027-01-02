import Foundation

/// Glue between a media item and a push plan (#683): applies the saved
/// cue-type filter (`CueExportFilter` contract: empty = all), runs the
/// pre-flight, and assembles the plan from the clip's resolved name, start
/// timecode and duration.
enum MA2PushRequestBuilder {

    enum Outcome: Equatable {
        case blocked([MA2PushPreflight.Issue])
        case ready(MA2PushPlan)
    }

    /// The target's persisted name when usable, else one derived from the clip's resolved
    /// name (#686).
    static func resolvedSequenceName(item: MediaItem, target: MA2PushTarget) -> String {
        MA2Name.sequenceName(typed: target.sequenceName, songName: item.resolvedName, slot: target.sequenceSlot)
    }

    /// The cues a push sends: type-filtered copies with names and notes that grandMA2
    /// accepts and shows (#954).
    static func sentCues(item: MediaItem, target: MA2PushTarget) -> [Cue] {
        CueExportFilter.cues(item.cues, onlyTypeIDs: target.includedTypeIDs).map { cue in
            var sent = cue
            sent.name = MA2Name.cueText(cue.name)
            sent.notes = MA2Name.note(cue.notes)
            return sent
        }
    }

    static func outcome(
        item: MediaItem,
        target: MA2PushTarget,
        framerate: SMPTEFramerate,
        showfile: String,
        datetime: String
    ) -> Outcome {
        let cues = sentCues(item: item, target: target)
        let issues = MA2PushPreflight.validate(cues)
        guard issues.isEmpty else { return .blocked(issues) }

        let framesPerSecond = Double(framerate.framesPerSecond)
        let lengthFrames = item.startTimecodeFrames
            + Int((item.media.duration * framesPerSecond).rounded(.up))
        let sequenceName = resolvedSequenceName(item: item, target: target)

        return .ready(MA2PushPlanner.plan(
            cues: cues,
            target: target,
            sequenceName: sequenceName,
            timecodeName: "\(sequenceName) TC",
            startTimecodeFrames: item.startTimecodeFrames,
            lengthFrames: lengthFrames,
            framerate: framerate,
            showfile: showfile,
            datetime: datetime
        ))
    }

    enum CommandOutcome: Equatable {
        case blocked([MA2PushPreflight.Issue])
        case ready([String])
    }

    /// Approach A (#683): the same filter + pre-flight, then a pure telnet
    /// command list (no XML, no FTP). `showfile` / `datetime` are irrelevant to
    /// the command path and omitted.
    static func commandOutcome(
        item: MediaItem,
        target: MA2PushTarget,
        framerate: SMPTEFramerate
    ) -> CommandOutcome {
        let cues = sentCues(item: item, target: target)
        let issues = MA2PushPreflight.validate(cues)
        guard issues.isEmpty else { return .blocked(issues) }
        return .ready(MA2CommandPlanner.commands(
            cues: cues,
            target: target,
            sequenceName: resolvedSequenceName(item: item, target: target),
            startTimecodeFrames: item.startTimecodeFrames,
            framerate: framerate
        ))
    }

    enum PluginOutcome: Equatable {
        case blocked([MA2PushPreflight.Issue])
        case ready(MA2PluginBundle)
    }

    /// Approach C (#683): reuse the FTP-era plan builder, then wrap it into a
    /// downloadable Lua plugin instead of pushing over FTP.
    static func pluginOutcome(
        item: MediaItem,
        target: MA2PushTarget,
        framerate: SMPTEFramerate,
        datetime: String
    ) -> PluginOutcome {
        switch outcome(
            item: item,
            target: target,
            framerate: framerate,
            showfile: "OnlyCue",
            datetime: datetime
        ) {
        case .blocked(let issues):
            return .blocked(issues)
        case .ready(let plan):
            return .ready(MA2PluginGenerator.bundle(
                plan: plan,
                pluginName: MA2Name.pluginName(
                    sequenceName: resolvedSequenceName(item: item, target: target),
                    slot: target.sequenceSlot
                ),
                datetime: datetime
            ))
        }
    }
}
