import Foundation
@testable import OnlyCue

extension LTCDecodeGolden {

    // MARK: - Pipeline taps

    /// The decoder's stages, run in `decode`'s own order and with `decode`'s own
    /// guards, so a `null` in the vector means "the pipeline stopped here"
    /// rather than "the generator chose not to ask".
    struct Pipeline {
        let transitions: [Int]
        let halfBitSamples: Double?
        let framesPerSecond: Int?
        let bits: [Bool]?
    }

    static func pipeline(of samples: [Float], sampleRate: Double) -> Pipeline {
        let transitions = LTCDecoder.transitionIndices(in: samples)
        guard transitions.count >= 3,
              let halfBit = LTCDecoder.estimateHalfBitSamples(transitions: transitions) else {
            return Pipeline(transitions: transitions, halfBitSamples: nil, framesPerSecond: nil, bits: nil)
        }
        return Pipeline(
            transitions: transitions,
            halfBitSamples: halfBit,
            framesPerSecond: LTCDecoder.framesPerSecond(sampleRate: sampleRate, halfBitSamples: halfBit),
            bits: LTCDecoder.demodulate(transitions: transitions, halfBitSamples: halfBit).bits
        )
    }

    static func bitString(_ bits: [Bool]) -> String {
        String(bits.map { $0 ? "1" : "0" })
    }
}
