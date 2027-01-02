import AVFoundation
import SwiftUI

/// The taps on the playing item: the music for the Track channels, or the filter that
/// keeps the clip's own LTC out of normal playback.
extension LTCOutputHost {

    /// Filters `item` before it enters the player. Goes by the selection and the
    /// remembered track: an Auto clip never scanned before has neither, and is
    /// filtered once its scan finds the channel.
    func prepare(_ item: AVPlayerItem, for clipID: MediaItem.ID?) async {
        preparedTap?.detach()
        preparedTap = nil
        guard let mediaItem = document.model.items.first(where: { $0.id == clipID }),
              !mediaItem.playsOriginalSourceAudio,
              let channel = LTCChannelFilter.excludedChannel(
                selection: mediaItem.ltcChannelSelection,
                track: LTCFallback.resolve(
                    detected: nil, remembered: mediaItem.rememberedLTC, selection: mediaItem.ltcChannelSelection
                ),
                channelCount: nil
              ) else { return }
        let tap = MusicOnlyTap(ltcChannel: channel)
        preparedTap = tap
        await tap.attach(to: item)
    }

    /// Takes over the prepared tap once its item is the one in the player.
    func adoptPreparedTap() {
        guard let preparedTap, let item = engine.loadedItem, preparedTap.attachedItem === item else { return }
        removeMusicOnlyTap()
        musicOnlyTap = preparedTap
        filteredChannel = preparedTap.ltcChannel
        self.preparedTap = nil
    }

    /// Brings whichever tap is in use in line with the channel to filter. Leaves
    /// it alone while the next clip is still loading.
    func updateFilter() {
        adoptPreparedTap()
        guard engine.loadedClipID == document.model.activeItem?.id else { return }
        let changed = filteredChannel != excludedChannel
        filteredChannel = excludedChannel
        guard let item = engine.loadedItem else {
            removeMusicOnlyTap()
            return
        }
        if programTap != nil {
            if changed { installTap(on: item, startsLTC: output.isWaitingForMusic) }
        } else if let filteredChannel {
            // Plain path: mute the source LTC channel when the clip is music-only.
            installMusicOnlyTap(on: item, ltcChannel: filteredChannel)
        } else {
            removeMusicOnlyTap()
        }
    }

    /// With `startsLTC`, LTC is waiting for the first sound this tap brings.
    func installTap(on item: AVPlayerItem, startsLTC: Bool) {
        removeTap()
        // Music-only mode: exclude the LTC channel from the program audio fed to
        // the routed Track channels — the same decision the plain path makes.
        let onStart = startsLTC ? startingLTC() : nil
        let tap = ProgramAudioTap(
            ring: programRing,
            renderSampleRate: output.currentRenderSampleRate ?? 48_000,
            ltcChannel: filteredChannel,
            onStart: onStart
        )
        programTap = tap
        if let track = ProgramAudioTap.loadedTrack(of: item) { return tap.attach(to: item, track: track) }
        Task { @MainActor in
            // Bail if a teardown/replace happened while the asset's tracks loaded.
            guard programTap === tap else { return }
            await tap.attach(to: item)
        }
    }

    func removeTap() {
        let tap = programTap
        programTap = nil
        tap?.detach()
    }

    /// Idempotent: leaves an already-attached tap for this same channel in place,
    /// so repeated refreshes don't thrash `item.audioMix`.
    func installMusicOnlyTap(on item: AVPlayerItem, ltcChannel: Int) {
        if let existing = musicOnlyTap, existing.ltcChannel == ltcChannel, existing.attachedItem === item {
            return
        }
        removeMusicOnlyTap()
        let tap = MusicOnlyTap(ltcChannel: ltcChannel)
        musicOnlyTap = tap
        Task { @MainActor in
            // Bail if a teardown/replace happened while the asset's tracks loaded.
            guard musicOnlyTap === tap else { return }
            await tap.attach(to: item)
        }
    }

    func removeMusicOnlyTap() {
        musicOnlyTap?.detach()
        musicOnlyTap = nil
    }

    func teardown() {
        engine.prepareItem = nil
        engine.willPlay = nil
        output.onDeviceChange = nil
        engine.timecodeStart = .withPlayback
        preparedTap?.detach()
        preparedTap = nil
        output.stop()
        removeTap()
        removeMusicOnlyTap()
        engine.setAudioMuted(false)
    }
}
