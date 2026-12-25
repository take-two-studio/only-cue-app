import CoreGraphics

enum PreviewLayout {

    /// The playhead track's horizontal inset inside the waveform module. The
    /// waveform (`WaveformContainer`) and the LTC strip both use it, so their
    /// playheads stay on one vertical line at every width (#663). Equal to
    /// `DS.Space.sm`.
    static let trackContentInset: CGFloat = 8
}
