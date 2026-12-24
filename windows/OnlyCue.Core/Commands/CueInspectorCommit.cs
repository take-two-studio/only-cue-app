using System.Globalization;
using OnlyCue.Core.Document;

namespace OnlyCue.Core.Commands;

/// <summary>
/// Parse-or-revert decisions for the cue inspector's field commits. Mirrors
/// Swift <c>CueInspectorCommit</c> (<c>OnlyCue/UI/CueInspectorCommit.swift</c>):
/// the view asks this and acts on the outcome, so the decision tree is tested
/// without a UI host.
/// </summary>
public static class CueInspectorCommit
{
    public enum FadeOutcomeKind
    {
        Parsed,
        NoChange,
        Revert
    }

    /// <summary>Swift <c>FadeOutcome</c>: <c>.parsed(FadeTime)</c>,
    /// <c>.noChange</c> or <c>.revert(canonical:)</c>. The fade is carried as its
    /// two legs so the outcome compares by value.</summary>
    public readonly record struct FadeOutcome(FadeOutcomeKind Kind, double FadeIn, double FadeOut, string? Canonical)
    {
        public static FadeOutcome NoChange => new(FadeOutcomeKind.NoChange, 0, 0, null);

        public static FadeOutcome Parsed(FadeTime fade) => new(FadeOutcomeKind.Parsed, fade.FadeIn, fade.FadeOut, null);

        public static FadeOutcome Revert(string canonical) => new(FadeOutcomeKind.Revert, 0, 0, canonical);

        /// <summary>The parsed fade for <see cref="FadeOutcomeKind.Parsed"/>, else <c>null</c>.</summary>
        public FadeTime? Fade => Kind == FadeOutcomeKind.Parsed ? new FadeTime { FadeIn = FadeIn, FadeOut = FadeOut } : null;
    }

    public enum NumberOutcomeKind
    {
        Parsed,

        /// <summary>The draft was emptied while the cue has a number — clear it.
        /// (An empty draft over an already-null number is <see cref="NoChange"/>.)</summary>
        Cleared,
        NoChange,
        Revert
    }

    /// <summary>Swift <c>NumberOutcome</c>.</summary>
    public readonly record struct NumberOutcome(NumberOutcomeKind Kind, double? Value, string? Canonical)
    {
        public static NumberOutcome Cleared => new(NumberOutcomeKind.Cleared, null, null);

        public static NumberOutcome NoChange => new(NumberOutcomeKind.NoChange, null, null);

        public static NumberOutcome Parsed(double value) => new(NumberOutcomeKind.Parsed, value, null);

        public static NumberOutcome Revert(string canonical) => new(NumberOutcomeKind.Revert, null, canonical);
    }

    public static FadeOutcome CommitFadeTime(string draft, FadeTime current)
    {
        if (FadeTime.Parse(draft) is not { } parsed)
        {
            return FadeOutcome.Revert(current.Format());
        }

        return parsed.ValueEquals(current) ? FadeOutcome.NoChange : FadeOutcome.Parsed(parsed);
    }

    /// <summary>
    /// Parses only; sign and range belong to <c>CueNumberValidator</c>, which
    /// <see cref="CueCommands.SetCueNumber"/> applies.
    /// </summary>
    public static NumberOutcome CommitCueNumber(string draft, double? current)
    {
        // Swift trims `.whitespaces`, which excludes newlines.
        var trimmed = draft.Trim(' ', '\t', ' ');
        if (trimmed.Length == 0)
        {
            return current is null ? NumberOutcome.NoChange : NumberOutcome.Cleared;
        }

        var canonical = current is { } number ? FadeTimeFormatting.FormatNumber(number) : string.Empty;
        if (!double.TryParse(
                trimmed,
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
                CultureInfo.InvariantCulture,
                out var parsed)
            || !double.IsFinite(parsed))
        {
            return NumberOutcome.Revert(canonical);
        }

        return parsed == current ? NumberOutcome.NoChange : NumberOutcome.Parsed(parsed);
    }

    /// <summary>
    /// The name to write, or <c>null</c> when nothing changed (#786). Trimmed;
    /// an empty result is a legal name (#661 renders it blank), so clearing the
    /// field is an edit the user meant.
    /// </summary>
    public static string? CommitCueName(string draft, string current)
    {
        var trimmed = draft.Trim();
        return trimmed == current ? null : trimmed;
    }
}
