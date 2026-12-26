import Foundation
import Observation

@MainActor
@Observable
final class MSCReceiver {

    enum Status: Equatable {
        case off
        case listening(port: Int)
        case failed(Failure)
    }

    enum Failure: Equatable {
        case invalidPort
        case portInUse(Int)
        case system(String)
    }

    private(set) var status = Status.off
    private(set) var entries: [MSCMonitorEntry] = []

    init(bindAddress: in_addr_t = INADDR_ANY) {}

    func update(enabled: Bool, port: Int) {}

    func clear() {}
}
