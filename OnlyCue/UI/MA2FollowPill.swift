import SwiftUI

/// "Follow MA2" below the playhead clock: turns following the console on and off
/// for this window (#898). Below rather than beside the LTC and MTC pills, which
/// already reach the digits at the module's usual width.
struct MA2FollowPill: View {

    enum State: Equatable {
        /// Receiving is turned off in Settings.
        case unavailable
        case off
        case on
        case failed(MSCReceiver.Failure)

        init(status: MSCReceiver.Status, isFollowing: Bool) {
            switch status {
            case .off: self = .unavailable
            case .listening: self = isFollowing ? .on : .off
            case .failed(let failure): self = .failed(failure)
            }
        }
    }

    @Environment(\.ma2FollowPlayer) private var player
    @Environment(\.openSettings) private var openSettings

    var body: some View {
        if let player {
            let coordinator = MA2FollowCoordinator.shared
            let state = State(status: MSCReceiver.shared.status, isFollowing: coordinator.isFollowing(player))
            Button {
                switch state {
                case .off, .on:
                    coordinator.toggle(player)
                case .unavailable, .failed:
                    SettingsNavigation.shared.tab = .grandMA2
                    openSettings()
                }
            } label: {
                MA2FollowPillLabel(state: state)
            }
            .buttonStyle(.plain)
            .accessibilityIdentifier("ma2FollowButton")
            .accessibilityLabel(Text("Follow MA2"))
            .accessibilityValue(value(for: state))
            .help(help(for: state))
        }
    }

    private func value(for state: State) -> Text {
        switch state {
        case .unavailable: Text("Unavailable")
        case .off: Text("Off")
        case .on: Text("On")
        case .failed: Text("Error")
        }
    }

    private func help(for state: State) -> Text {
        switch state {
        case .unavailable: Text("Receiving is off — enable it in Settings → grandMA2.")
        case .off: Text("Play from the matching cue when grandMA2 runs one")
        case .on: Text("Following grandMA2. Click to stop.")
        case .failed(let failure): MSCStatusLabel.text(for: .failed(failure))
        }
    }
}

private struct MA2FollowPillLabel: View {

    let state: MA2FollowPill.State

    var body: some View {
        HStack(spacing: DS.Space.xs) {
            Image(systemName: isFailed ? "exclamationmark.triangle.fill" : "arrow.triangle.turn.up.right.diamond")
                .imageScale(.small)
            Text("Follow MA2")
        }
        .font(DS.Text.label)
        .lineLimit(1)
        .foregroundStyle(foreground)
        .padding(.horizontal, DS.Space.sm)
        .padding(.vertical, 1)   // off-grid: matches LTCStatusPill
        .background(shape.fill(background))
        .overlay(shape.strokeBorder(state == .off ? DS.Color.borderStrong : Color.clear))
        .contentShape(shape)
    }

    private var shape: RoundedRectangle {
        RoundedRectangle(cornerRadius: DS.Radius.sm, style: .continuous)
    }

    private var isFailed: Bool {
        if case .failed = state { true } else { false }
    }

    private var foreground: Color {
        switch state {
        case .failed: Color.white   // semantic: text on the failure fill, as in LTCStatusPill
        case .on: DS.Color.onCueIndigo
        case .off: DS.Color.textSecondary
        case .unavailable: DS.Color.textTertiary
        }
    }

    private var background: Color {
        switch state {
        case .failed: Color.red   // semantic: failure, as in LTCStatusPill
        case .on: DS.Color.cueIndigo
        case .off, .unavailable: Color.clear
        }
    }
}
