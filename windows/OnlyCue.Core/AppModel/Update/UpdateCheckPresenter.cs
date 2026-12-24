using System.Globalization;

namespace OnlyCue.Core.AppModel.Update;

/// <summary>The buttons an update alert can offer.</summary>
public enum UpdateAlertButton
{
    Download,
    ReleaseNotes,
    Later,
    Ok
}

/// <summary>
/// What the "Check for Updates" dialog shows, as data: the WinUI shell renders
/// it in a <c>ContentDialog</c> and opens <see cref="UrlFor"/> for the chosen
/// button. Strings are the English source text, which the <c>.resw</c> files
/// are keyed by (spec W6).
/// </summary>
public sealed record UpdateAlert(
    string MessageText,
    string InformativeText,
    IReadOnlyList<UpdateAlertButton> Buttons,
    bool IsWarning,
    Uri? DownloadUrl = null,
    Uri? ReleaseNotesUrl = null)
{
    public static string ButtonTitle(UpdateAlertButton button) => button switch
    {
        UpdateAlertButton.Download => "Download",
        UpdateAlertButton.ReleaseNotes => "Release Notes…",
        UpdateAlertButton.Later => "Later",
        UpdateAlertButton.Ok => "OK",
        _ => throw new ArgumentOutOfRangeException(nameof(button))
    };

    /// <summary>The page to open for <paramref name="button"/>, or <c>null</c>
    /// when it just dismisses.</summary>
    public Uri? UrlFor(UpdateAlertButton button) => button switch
    {
        UpdateAlertButton.Download => DownloadUrl,
        UpdateAlertButton.ReleaseNotes => ReleaseNotesUrl,
        _ => null
    };
}

/// <summary>
/// Runs a "Check for Updates" and hands the matching <see cref="UpdateAlert"/>
/// to the shell. Mirrors Swift <c>UpdateCheckPresenter</c>
/// (<c>OnlyCue/Update/UpdateCheckPresenter.swift</c>) with the <c>NSAlert</c>
/// replaced by the <paramref name="present"/> callback.
/// </summary>
/// <param name="currentVersionString">Shown verbatim in "you have …" —
/// Swift's <c>AppVersion.currentString</c>.</param>
public sealed class UpdateCheckPresenter(
    UpdateChecker checker,
    string currentVersionString,
    Func<UpdateAlert, Task> present)
{
    private const int MaximumNotesLength = 500;

    private bool _isChecking;

    /// <summary>Checks and presents. A run while one is in flight returns
    /// immediately (a double-click on the menu item).</summary>
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        if (_isChecking)
        {
            return;
        }

        _isChecking = true;
        try
        {
            var result = await checker.CheckForUpdateAsync(cancellationToken).ConfigureAwait(true);
            await present(Describe(result, currentVersionString)).ConfigureAwait(true);
        }
        finally
        {
            _isChecking = false;
        }
    }

    /// <summary>The pure half: which texts and buttons a result produces.</summary>
    public static UpdateAlert Describe(UpdateCheckResult result, string currentVersionString)
    {
        switch (result)
        {
            case UpdateCheckResult.UpdateAvailable(var release):
                var latest = release.Version?.ToString() ?? release.TagName;
                var info = string.Create(
                    CultureInfo.InvariantCulture,
                    $"OnlyCue {latest} is available — you have {currentVersionString}.");
                if (!string.IsNullOrEmpty(release.Body))
                {
                    info += "\n\n" + Prefix(release.Body, MaximumNotesLength);
                }

                return new UpdateAlert(
                    "Update Available",
                    info,
                    [UpdateAlertButton.Download, UpdateAlertButton.ReleaseNotes, UpdateAlertButton.Later],
                    IsWarning: false,
                    release.DownloadUrl,
                    release.HtmlUrl);

            case UpdateCheckResult.UpToDate(var current):
                return new UpdateAlert(
                    "You're up to date",
                    $"OnlyCue {current} is the latest release.",
                    [UpdateAlertButton.Ok],
                    IsWarning: false);

            case UpdateCheckResult.RunningNewerBuild(var current, var newest):
                return new UpdateAlert(
                    "You're up to date",
                    $"You're running a newer build ({current}) than the latest release ({newest}).",
                    [UpdateAlertButton.Ok],
                    IsWarning: false);

            case UpdateCheckResult.Failed(var message):
                return new UpdateAlert("Couldn't check for updates", message, [UpdateAlertButton.Ok], IsWarning: true);

            default:
                throw new ArgumentOutOfRangeException(nameof(result));
        }
    }

    /// <summary>The first <paramref name="count"/> user-perceived characters —
    /// Swift's <c>String.prefix</c> counts graphemes, not UTF-16 units.</summary>
    private static string Prefix(string text, int count)
    {
        var info = new StringInfo(text);
        return info.LengthInTextElements <= count ? text : info.SubstringByTextElements(0, count);
    }
}
