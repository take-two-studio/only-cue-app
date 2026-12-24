using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using OnlyCue.App.ViewModels.Localization;
using Windows.UI;

namespace OnlyCue.App.Views;

/// <summary>Function bindings for <c>x:Bind</c>.</summary>
public static class Bind
{
    public static Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility Collapsed(bool value) => value ? Visibility.Collapsed : Visibility.Visible;

    public static Visibility VisibleIfText(string? value) => string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible;

    public static bool Not(bool value) => !value;

    public static double Opacity(bool dimmed) => dimmed ? 0.35 : 1;

    /// <summary>Timecode output pill fill: off = hairline grey, ready = selection,
    /// sending = cue indigo, failed = danger.</summary>
    public static Brush PillBrush(OnlyCue.Core.Midi.TimecodeOutputState state) => (Brush)Application.Current.Resources[state switch
    {
        OnlyCue.Core.Midi.TimecodeOutputState.Sending => "DSCueIndigo",
        OnlyCue.Core.Midi.TimecodeOutputState.Failed => "DSDanger",
        OnlyCue.Core.Midi.TimecodeOutputState.Ready => "DSSelection",
        _ => "DSBorder"
    }];

    public static SolidColorBrush Brush(string? hex) => new(ParseColor(hex));

    public static Color ParseColor(string? hex, byte alpha = 255)
    {
        var text = (hex ?? string.Empty).TrimStart('#');
        if (text.Length == 6 && uint.TryParse(text, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var rgb))
        {
            return Color.FromArgb(alpha, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        }

        return Color.FromArgb(0, 0, 0, 0);
    }
}

/// <summary><c>{views:Loc Key='Import Media…'}</c> — localizes an English source
/// key through the shared macOS String Catalog (spec W6).</summary>
[MarkupExtensionReturnType(ReturnType = typeof(string))]
public sealed partial class Loc : MarkupExtension
{
    public string Key { get; set; } = string.Empty;

    protected override object ProvideValue() => L.T(Key);
}
