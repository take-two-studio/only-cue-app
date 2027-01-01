import CoreAudio
import Foundation

/// The system's default output device, where normal playback goes, and its changes.
@MainActor
final class DefaultAudioOutput: ObservableObject {

    static let shared: DefaultAudioOutput = {
        let output = DefaultAudioOutput { AudioOutputDeviceList.defaultOutput()?.uid }
        output.followSystem()
        return output
    }()

    @Published private(set) var uid: String?

    private let read: () -> String?

    init(read: @escaping () -> String?) {
        self.read = read
        uid = read()
    }

    func refresh() {
        let current = read()
        if current != uid { uid = current }
    }

    /// Never removed: only `shared` follows the system, and it lives as long as the app.
    private func followSystem() {
        var address = AudioObjectPropertyAddress(
            mSelector: kAudioHardwarePropertyDefaultOutputDevice,
            mScope: kAudioObjectPropertyScopeGlobal,
            mElement: kAudioObjectPropertyElementMain
        )
        AudioObjectAddPropertyListenerBlock(AudioObjectID(kAudioObjectSystemObject), &address, .main) { [weak self] _, _ in
            MainActor.assumeIsolated { self?.refresh() }
        }
    }
}
