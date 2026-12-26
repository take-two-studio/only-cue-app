#if DEBUG
import Foundation

/// `#if DEBUG`-only launch handler that turns the MSC receiver on for a UI test:
/// `--ui-test-msc-port=<port>` (#898).
///
/// Uses the registration domain, so the setting ends with the process instead of
/// staying in the user's preferences.
enum UITestMSCHandler {

    private static let argumentPrefix = "--ui-test-msc-port="

    /// UI tests listen on loopback only: no firewall prompt over the test, and no
    /// message from a console that happens to be on the network.
    static var bindAddress: in_addr_t {
        UITestDefaultsResetHandler.isResetRequested(arguments: CommandLine.arguments) ? INADDR_LOOPBACK : INADDR_ANY
    }

    /// Runs after the defaults reset and before the receiver reads its settings.
    static func applyIfRequested() {
        guard let argument = CommandLine.arguments.first(where: { $0.hasPrefix(argumentPrefix) }),
              let port = Int(argument.dropFirst(argumentPrefix.count)) else { return }
        UserDefaults.standard.register(defaults: [
            MSCReceiverSettings.enabledKey: true,
            MSCReceiverSettings.portKey: port
        ])
    }
}
#endif
