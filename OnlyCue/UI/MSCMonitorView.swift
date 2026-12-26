import AppKit
import SwiftUI

/// `Tools → MSC Monitor…`: whether the receiver is listening, and the messages
/// the console sent. A window rather than a sheet like the OSC and MIDI monitors:
/// the receiver belongs to the app, not to a document (ADR-039), and it can stay
/// open while working.
struct MSCMonitorView: View {

    let receiver: MSCReceiver

    var body: some View {
        VStack(alignment: .leading, spacing: DS.Space.md) {
            MSCStatusLabel(status: receiver.status)
                .font(.headline)
            Divider()
            Text("Recent messages")
                .font(.subheadline.weight(.semibold))
            if receiver.entries.isEmpty {
                Text(receiver.status == .off
                     ? "Receiving is off — enable it in Settings → grandMA2."
                     : "No messages received yet.")
                    .font(.callout)
                    .foregroundStyle(DS.Color.textSecondary)
                    .accessibilityIdentifier("mscMonitorEmpty")
                if #available(macOS 15, *), case .listening = receiver.status, !receiver.hasReceived {
                    // Without the permission the socket still opens, and nothing arrives.
                    Text("If this stays empty, allow OnlyCue in System Settings → Privacy & Security → Local Network.")
                        .font(.caption)
                        .foregroundStyle(DS.Color.textSecondary)
                }
                Spacer(minLength: 0)
            } else {
                entryList
            }
            HStack {
                Text(receiver.entries.count == 1 ? "1 message" : "\(receiver.entries.count) messages")
                    .font(.caption)
                    .foregroundStyle(DS.Color.textSecondary)
                Spacer()
                Button("Clear") { receiver.clear() }
                    .buttonStyle(.bordered)
                    .disabled(receiver.entries.isEmpty)
                    .accessibilityIdentifier("mscMonitorClear")
            }
        }
        .padding()
        .frame(minWidth: 760, minHeight: 340)
    }

    private var entryList: some View {
        ScrollView {
            LazyVStack(spacing: 0) {
                ForEach(receiver.entries) { entry in
                    HStack(spacing: DS.Space.md) {
                        Text(entry.timeText).foregroundStyle(DS.Color.textSecondary)
                        Text(entry.commandText).frame(width: 90, alignment: .leading)
                        Text(entry.cueText).frame(width: 90, alignment: .leading)
                        Text(entry.executorText).frame(width: 100, alignment: .leading)
                        Text(entry.resultText)
                            .foregroundStyle(entry.isJump ? DS.Color.textPrimary : DS.Color.textSecondary)
                            .help(entry.resultText)
                        Spacer(minLength: 0)
                        Text(entry.sender).foregroundStyle(DS.Color.textSecondary)
                    }
                    .font(.system(.callout, design: .monospaced))
                    .lineLimit(1)
                    .padding(.horizontal, DS.Space.xs)
                    .padding(.vertical, 2)
                    // By id, not by position: rows keep their stripe as new ones arrive.
                    .background(entry.id.isMultiple(of: 2) ? Color.clear : DS.Color.surfaceSunken)
                }
            }
        }
    }
}

/// The receiver's state as a coloured dot and one line. Shared by the monitor
/// and Settings → grandMA2.
struct MSCStatusLabel: View {

    let status: MSCReceiver.Status

    var body: some View {
        HStack(spacing: DS.Space.sm) {
            Circle()
                .fill(color)
                .frame(width: 10, height: 10)
            Self.text(for: status)
                .accessibilityIdentifier("mscStatus")
        }
    }

    private var color: Color {
        switch status {
        case .off: .secondary
        case .listening: .green
        case .failed: .red
        }
    }

    static func text(for status: MSCReceiver.Status) -> Text {
        switch status {
        case .off: Text("Not listening")
        case .listening(let port): Text("Listening on port \(String(port))")
        case .failed(.invalidPort): Text("The port must be between 1 and 65535")
        case .failed(.portInUse(let port)): Text("Port \(String(port)) is in use by another app")
        case .failed(.system(let reason)): Text("Could not listen: \(reason)")
        }
    }
}

/// Owns the monitor window. AppKit for the same reason as the welcome window: a
/// SwiftUI `Window` scene is restored at launch in a `DocumentGroup` app.
@MainActor
enum MSCMonitorWindow {

    private static let window: NSWindow = {
        let window = MonitorWindow(
            contentViewController: NSHostingController(rootView: MSCMonitorView(receiver: .shared))
        )
        window.title = String(localized: "MSC Monitor")
        window.styleMask = [.titled, .closable, .resizable]
        window.isReleasedWhenClosed = false
        // A window that cannot be main is announced as a dialog otherwise.
        window.setAccessibilitySubrole(.standardWindow)
        window.center()
        return window
    }()

    static func show() {
        window.makeKeyAndOrderFront(nil)
    }

    /// Never the main window, like the Mini Player panel: document commands count
    /// the windows that can be main, and with two they ignore the only document.
    private final class MonitorWindow: NSWindow {
        override var canBecomeMain: Bool { false }
    }
}
