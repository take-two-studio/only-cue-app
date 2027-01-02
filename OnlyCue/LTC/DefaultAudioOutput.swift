import CoreAudio
import Foundation

/// The system's default output device, where normal playback goes, the output devices
/// there are, and their changes.
@MainActor
final class DefaultAudioOutput: ObservableObject {

    static let shared: DefaultAudioOutput = {
        let output = DefaultAudioOutput(
            read: { AudioOutputDeviceList.defaultOutput()?.uid },
            readDevices: {
                // Core Audio makes and removes these for running engines.
                AudioOutputDeviceList.current().map(\.uid).filter { !$0.hasPrefix("CADefaultDeviceAggregate") }
            }
        )
        output.followSystem()
        return output
    }()

    @Published private(set) var uid: String?

    @Published private(set) var deviceUIDs: [String]

    private let read: () -> String?
    private let readDevices: () -> [String]

    init(read: @escaping () -> String?, readDevices: @escaping () -> [String] = { [] }) {
        self.read = read
        self.readDevices = readDevices
        uid = read()
        deviceUIDs = readDevices()
    }

    func refresh() {
        let current = read()
        if current != uid { uid = current }
        let devices = readDevices()
        if devices != deviceUIDs { deviceUIDs = devices }
    }

    /// Never removed: only `shared` follows the system, and it lives as long as the app.
    private func followSystem() {
        for selector in [kAudioHardwarePropertyDefaultOutputDevice, kAudioHardwarePropertyDevices] {
            var address = AudioObjectPropertyAddress(
                mSelector: selector,
                mScope: kAudioObjectPropertyScopeGlobal,
                mElement: kAudioObjectPropertyElementMain
            )
            AudioObjectAddPropertyListenerBlock(AudioObjectID(kAudioObjectSystemObject), &address, .main) { [weak self] _, _ in
                MainActor.assumeIsolated { self?.refresh() }
            }
        }
    }
}
