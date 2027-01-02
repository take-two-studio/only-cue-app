import Foundation

/// The names a push may send: only characters that grandMA2 accepts and can show, as
/// tested on onPC (#908, #954; the table is in
/// `docs/superpowers/specs/2026-07-20-ma2-push-ux-refinements-design.md`, Item 2).
/// Mirrored by C# `Ma2Name` (`windows/OnlyCue.Core/Ma2/Ma2Name.cs`).
enum MA2Name {

    /// End the command early (Error #3).
    private static let notInCommands = Set("\\^|".unicodeScalars)
    /// Also rejected by `Label` (Error #13).
    private static let notInLabels = notInCommands.union("!$&,;?[]{}~".unicodeScalars)
    /// Also not in file names, for Windows or for the console's `Import` (Error #42).
    private static let notInFileNames = notInLabels.union("*<>`".unicodeScalars)

    /// The sequence name derived from a song's name (#686), or `OnlyCue <slot>` when
    /// nothing usable is left, as with an all-Chinese name.
    static func sanitize(_ raw: String, fallbackSlot: Int) -> String {
        fromSong(raw) ?? fallback(fallbackSlot)
    }

    /// What is left of a song's name, or `nil`. Without accents, as the golden vectors
    /// have it, unless that leaves nothing, as with an all-Cyrillic name.
    static func fromSong(_ raw: String) -> String? {
        fromASCII(raw) ?? typed(raw)
    }

    private static func fromASCII(_ raw: String) -> String? {
        clean(raw, rejected: notInLabels, keepAccents: false)
    }

    /// What is left of a name the user typed, or `nil`.
    static func typed(_ raw: String?) -> String? {
        clean(raw ?? "", rejected: notInLabels, keepAccents: true)
    }

    /// The same, but `nil` also for the default. That one follows the song and the slot,
    /// so it is not to be saved.
    static func typed(_ raw: String?, songName: String, slot: Int) -> String? {
        guard let name = typed(raw), name != sanitize(songName, fallbackSlot: slot) else { return nil }
        return name
    }

    /// The typed part of a saved name. For a song without ASCII letters, the single-song
    /// sheets saved `OnlyCue <slot>` as if it had been typed, and kept it when the slot changed.
    static func saved(_ saved: String?, songName: String, slot: Int) -> String? {
        guard let name = typed(saved, songName: songName, slot: slot),
              !isFallback(name) || fromASCII(songName) != nil else { return nil }
        return name
    }

    /// The name a push sends for a song: the typed one when usable, else the song's own.
    static func sequenceName(typed name: String?, songName: String, slot: Int) -> String {
        typed(name) ?? sanitize(songName, fallbackSlot: slot)
    }

    /// The plugin is also a pair of files, which the console imports by name. It refuses
    /// accents there. The slot keeps songs apart whose names end up the same.
    static func pluginName(sequenceName: String, slot: Int) -> String {
        guard let name = clean(sequenceName, rejected: notInFileNames, keepAccents: false),
              name != fallback(slot) else { return fallback(slot) }
        return "\(name) \(slot)"
    }

    /// A cue name. Empty when nothing usable is left: the console then shows `Cue <n>`,
    /// where Chinese would be a blank.
    static func cueText(_ raw: String) -> String {
        clean(raw, rejected: notInCommands, keepAccents: true) ?? ""
    }

    /// A cue's notes, line by line.
    static func note(_ raw: String) -> String {
        raw.unicodeScalars
            .split { $0 == "\r" || $0 == "\n" }
            .map { cueText(String($0)) }
            .filter { !$0.isEmpty }
            .joined(separator: "\n")
    }

    private static func fallback(_ slot: Int) -> String { "OnlyCue \(slot)" }

    /// The default of any slot.
    private static func isFallback(_ name: String) -> Bool {
        name.split(separator: " ").last.flatMap { Int($0) }.map { name == fallback($0) } ?? false
    }
}

// MARK: - Cleaning

private extension MA2Name {

    /// Removes what the console shows as blank, turns `rejected` characters into spaces
    /// and collapses those. If that leaves only punctuation, such as the brackets around a
    /// Chinese word or the × between two, nothing is left: `nil`. Works on scalars, as C#
    /// does, so an emoji is dropped whole.
    static func clean(_ raw: String, rejected: Set<Unicode.Scalar>, keepAccents: Bool) -> String? {
        var kept = String.UnicodeScalarView()
        var changed = false
        var readable = false
        let text = keepAccents ? raw.precomposedStringWithCanonicalMapping : raw
        for scalar in text.unicodeScalars {
            guard let sent = replacement(for: scalar, rejected: rejected, keepAccents: keepAccents) else {
                changed = true
                continue
            }
            if sent == " ", !scalar.properties.isWhitespace { changed = true }
            if scalar != "×", isLetterOrDigit(sent) { readable = true }
            kept.append(sent)
        }
        let name = kept.split(separator: " ").map { String($0) }.joined(separator: " ")
        return name.isEmpty || (changed && !readable) ? nil : name
    }

    /// What is sent for one character; `nil` removes it.
    static func replacement(
        for scalar: Unicode.Scalar, rejected: Set<Unicode.Scalar>, keepAccents: Bool
    ) -> Unicode.Scalar? {
        switch scalar {
        case "‘", "’", "´": return "'"
        case "–", "—", "−", "～", "〜": return "-"
        case "×": return "x"
        case "\"", "“", "”": return nil
        default: break
        }
        if scalar.properties.isWhitespace { return " " }
        if scalar.properties.generalCategory == .control { return nil }
        if scalar.isASCII { return rejected.contains(scalar) ? " " : scalar }
        if keepAccents, let letter = shown(scalar) { return letter }
        return isPunctuationOrSymbol(scalar) ? " " : nil
    }

    /// The character if onPC shows it, else the letter without its accent, else `nil`.
    static func shown(_ scalar: Unicode.Scalar) -> Unicode.Scalar? {
        if isShown(scalar) { return scalar }
        guard let plain = String(scalar).decomposedStringWithCanonicalMapping.unicodeScalars.first,
              isLetter(plain), plain.isASCII || isShown(plain) else { return nil }
        return plain
    }

    /// The characters beyond ASCII that the font of onPC 3.9.63 has.
    static func isShown(_ scalar: Unicode.Scalar) -> Bool {
        switch scalar.value {
        case 0xCC, 0xD0, 0xD2, 0xD7, 0xDD, 0xDE, 0xF0, 0xF7, 0xFD, 0xFE, 0x387, 0x38B, 0x38D, 0x3A2, 0x450:
            return false
        case 0xC0...0xFF, 0x386...0x3CE, 0x401...0x45F, 0x490, 0x491: // accented, Greek, Cyrillic
            return true
        default:
            return otherShown.contains(scalar)
        }
    }

    static let otherShown = Set("¡§©ª«°±²³µº»¿ĄąĆćĐđĘęŁłŃńŒœŚśŸŹźŻż".unicodeScalars)

    static func isLetter(_ scalar: Unicode.Scalar) -> Bool {
        switch scalar.properties.generalCategory {
        case .uppercaseLetter, .lowercaseLetter, .titlecaseLetter, .modifierLetter, .otherLetter: return true
        default: return false
        }
    }

    static func isLetterOrDigit(_ scalar: Unicode.Scalar) -> Bool {
        isLetter(scalar) || scalar.properties.generalCategory == .decimalNumber
    }

    static func isPunctuationOrSymbol(_ scalar: Unicode.Scalar) -> Bool {
        switch scalar.properties.generalCategory {
        case .connectorPunctuation, .dashPunctuation, .openPunctuation, .closePunctuation,
             .initialPunctuation, .finalPunctuation, .otherPunctuation,
             .mathSymbol, .currencySymbol, .modifierSymbol, .otherSymbol: return true
        default: return false
        }
    }
}
