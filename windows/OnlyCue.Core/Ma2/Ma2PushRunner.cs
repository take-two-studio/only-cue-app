namespace OnlyCue.Core.Ma2;

/// <summary>
/// Transport seam for the push runners: one console session. The production
/// implementation is <c>OnlyCue.Services.Net.Ma2TelnetClient</c>. Mirrors Swift
/// <c>MA2PushTransport</c> (<c>OnlyCue/MA2/MA2PushRunner.swift</c>).
/// </summary>
/// <remarks>Failures are reported as <see cref="Ma2TelnetException"/>;
/// cancellation as <see cref="OperationCanceledException"/>.</remarks>
public interface IMa2PushTransport
{
    Task ConnectAsync(CancellationToken cancellationToken = default);

    Task LoginAsync(string username, string password, CancellationToken cancellationToken = default);

    /// <summary>Sends one command line; returns the console's response text, or
    /// <c>""</c> when it stays silent.</summary>
    Task<string> SendAsync(string command, CancellationToken cancellationToken = default);

    Task DisconnectAsync();
}

/// <summary>Upload seam for the XML-over-FTP push (<c>OnlyCue.Services.Net.Ma2FtpUploader</c>
/// in production). Mirrors Swift <c>MA2Uploading</c>.</summary>
/// <remarks>Failures are reported as <see cref="Ma2FtpUploadException"/>.</remarks>
public interface IMa2Uploader
{
    Task UploadAsync(string xml, string filename, string host, CancellationToken cancellationToken = default);
}

/// <summary>The four ways a console session fails. Mirrors Swift
/// <c>MA2TelnetClient.Failure</c>.</summary>
public enum Ma2TelnetFailureKind
{
    ConnectionFailed,
    NotConnected,
    LoginRejected,
    Console
}

/// <summary>A console-session failure, value-equal like the Swift enum.</summary>
/// <param name="Kind">Which failure.</param>
/// <param name="Text">The connection error text, or the console's response.</param>
/// <param name="Command">The rejected command, for <see cref="Ma2TelnetFailureKind.Console"/>.</param>
public sealed record Ma2TelnetFailure(Ma2TelnetFailureKind Kind, string Text, string? Command = null)
{
    public static Ma2TelnetFailure ConnectionFailed(string text) => new(Ma2TelnetFailureKind.ConnectionFailed, text);

    public static Ma2TelnetFailure NotConnected { get; } = new(Ma2TelnetFailureKind.NotConnected, "Not connected");

    public static Ma2TelnetFailure LoginRejected(string response) => new(Ma2TelnetFailureKind.LoginRejected, response);

    public static Ma2TelnetFailure Console(string command, string response) =>
        new(Ma2TelnetFailureKind.Console, response, command);

    /// <summary>A dropped or refused session aborts a batch; a rejected command does not.</summary>
    public bool IsFatal => Kind != Ma2TelnetFailureKind.Console;
}

public sealed class Ma2TelnetException(Ma2TelnetFailure failure) : Exception(failure.Text)
{
    public Ma2TelnetFailure Failure { get; } = failure;
}

/// <summary>An FTP upload failure. Mirrors Swift <c>MA2FTPUploader.Failure.uploadFailed</c>.</summary>
public sealed class Ma2FtpUploadException(string filename, string message) : Exception(message)
{
    public string Filename { get; } = filename;
}

/// <summary>Coarse state of a push step or song.</summary>
public enum Ma2StepStatus
{
    Pending,
    Running,
    Done,
    Failed
}

/// <summary>A step's state, with the failure text when failed. Mirrors Swift
/// <c>MA2PushRunner.StepState</c> / <c>MA2BatchPushRunner.SongState</c>.</summary>
public readonly record struct Ma2StepState(Ma2StepStatus Status, string? Message = null)
{
    public static Ma2StepState Pending => new(Ma2StepStatus.Pending);

    public static Ma2StepState Running => new(Ma2StepStatus.Running);

    public static Ma2StepState Done => new(Ma2StepStatus.Done);

    public static Ma2StepState Failed(string message) => new(Ma2StepStatus.Failed, message);
}

/// <summary>One row of the push progress list.</summary>
public sealed record Ma2PushStep(int Id, string Title, Ma2StepState State);

internal static class Ma2FailureText
{
    /// <summary>Human-readable text for the known failure shapes; the console's
    /// own error text is surfaced verbatim.</summary>
    public static string Message(Exception error) => error switch
    {
        OperationCanceledException => "Cancelled",
        Ma2TelnetException telnet => telnet.Failure.Text,
        Ma2FtpUploadException upload => upload.Message,
        _ => error.Message
    };
}

/// <summary>
/// Executes a push (#683) with per-step progress, stopping on the first error —
/// the push is idempotent, so re-pushing is the recovery path. Mirrors Swift
/// <c>MA2PushRunner</c> (<c>OnlyCue/MA2/MA2PushRunner.swift</c>).
/// </summary>
/// <remarks>Raises <see cref="Changed"/> from whatever thread the awaits resume
/// on; the view-model marshals it.</remarks>
public sealed class Ma2PushRunner
{
    private readonly IMa2PushTransport _transport;
    private readonly IMa2Uploader? _uploader;
    private readonly TimeSpan _interCommandDelay;
    private Ma2PushStep[] _steps = [];

    /// <param name="interCommandDelay">MA2's telnet remote drops lines fired
    /// back-to-back; ~0.3 s between commands (the default) is the rate the gma2
    /// community tooling settled on.</param>
    public Ma2PushRunner(IMa2PushTransport transport, IMa2Uploader? uploader = null, TimeSpan? interCommandDelay = null)
    {
        _transport = transport;
        _uploader = uploader;
        _interCommandDelay = interCommandDelay ?? TimeSpan.FromSeconds(0.3);
    }

    public event EventHandler? Changed;

    public IReadOnlyList<Ma2PushStep> Steps => _steps;

    public bool IsRunning { get; private set; }

    public bool DidSucceed { get; private set; }

    public string? FailureMessage { get; private set; }

    /// <summary>XML-over-FTP push: upload both files, then run the telnet plan.
    /// Retained for Approach C reuse; the live UI uses the commands-only run.</summary>
    public async Task RunAsync(Ma2PushPlan plan, string host, string username, string password, CancellationToken cancellationToken = default)
    {
        string[] titles =
        [
            $"Upload {plan.SequenceUpload.Filename}",
            $"Upload {plan.TimecodeUpload.Filename}",
            $"Connect to {host}",
            $"Login as {username}",
            .. plan.Commands
        ];
        Begin(titles);
        try
        {
            // Uploads first: if FTP is unavailable the console is left untouched.
            if (!await PerformAsync(0, () => Upload(plan.SequenceUpload, host, cancellationToken))
                || !await PerformAsync(1, () => Upload(plan.TimecodeUpload, host, cancellationToken)))
            {
                return;
            }

            await RunSessionAsync(firstStep: 2, plan.Commands, username, password, cancellationToken);
        }
        finally
        {
            End();
        }
    }

    /// <summary>Commands-only push (#683, Approach A): connect → login → each
    /// command, no FTP.</summary>
    public async Task RunAsync(IReadOnlyList<string> commands, string host, string username, string password, CancellationToken cancellationToken = default)
    {
        Begin([$"Connect to {host}", $"Login as {username}", .. commands]);
        try
        {
            await RunSessionAsync(firstStep: 0, commands, username, password, cancellationToken);
        }
        finally
        {
            End();
        }
    }

    private async Task RunSessionAsync(int firstStep, IReadOnlyList<string> commands, string username, string password, CancellationToken cancellationToken)
    {
        if (!await PerformAsync(firstStep, () => _transport.ConnectAsync(cancellationToken)))
        {
            return;
        }

        if (!await PerformAsync(firstStep + 1, () => _transport.LoginAsync(username, password, cancellationToken)))
        {
            await _transport.DisconnectAsync();
            return;
        }

        for (var offset = 0; offset < commands.Count; offset++)
        {
            var command = commands[offset];
            var succeeded = await PerformAsync(firstStep + 2 + offset, async () =>
            {
                await _transport.SendAsync(command, cancellationToken);
                if (_interCommandDelay > TimeSpan.Zero)
                {
                    await Task.Delay(_interCommandDelay, cancellationToken);
                }
            });
            if (!succeeded)
            {
                await _transport.DisconnectAsync();
                return;
            }
        }

        await _transport.DisconnectAsync();
        DidSucceed = true;
    }

    private Task Upload(Ma2PushPlan.Upload upload, string host, CancellationToken cancellationToken) =>
        _uploader is { } uploader
            ? uploader.UploadAsync(upload.Xml, upload.Filename, host, cancellationToken)
            : throw new Ma2FtpUploadException(upload.Filename, "No FTP uploader is configured");

    private void Begin(IReadOnlyList<string> titles)
    {
        _steps = titles.Select((title, index) => new Ma2PushStep(index, title, Ma2StepState.Pending)).ToArray();
        IsRunning = true;
        DidSucceed = false;
        FailureMessage = null;
        RaiseChanged();
    }

    private void End()
    {
        IsRunning = false;
        RaiseChanged();
    }

    /// <summary>Runs one step, tracking running → done / failed. Returns whether to continue.</summary>
    private async Task<bool> PerformAsync(int index, Func<Task> work)
    {
        SetState(index, Ma2StepState.Running);
        try
        {
            await work();
            SetState(index, Ma2StepState.Done);
            return true;
        }
        catch (Exception error)
        {
            var message = Ma2FailureText.Message(error);
            FailureMessage = message;
            SetState(index, Ma2StepState.Failed(message));
            return false;
        }
    }

    private void SetState(int index, Ma2StepState state)
    {
        _steps[index] = _steps[index] with { State = state };
        RaiseChanged();
    }

    private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);
}

/// <summary>One song's progress in a batch push.</summary>
public sealed record Ma2SongProgress(Guid ItemId, string Name, Ma2StepState State);

/// <summary>
/// Executes a multi-song push over one console session (#765). A rejected
/// command fails that song and the batch continues; a connection or login
/// failure is fatal and fails every remaining song. Mirrors Swift
/// <c>MA2BatchPushRunner</c> (<c>OnlyCue/MA2/MA2BatchPushRunner.swift</c>).
/// </summary>
public sealed class Ma2BatchPushRunner
{
    private readonly IMa2PushTransport _transport;
    private readonly TimeSpan _interCommandDelay;
    private Ma2SongProgress[] _songs = [];

    public Ma2BatchPushRunner(IMa2PushTransport transport, TimeSpan? interCommandDelay = null)
    {
        _transport = transport;
        _interCommandDelay = interCommandDelay ?? TimeSpan.FromSeconds(0.3);
    }

    public event EventHandler? Changed;

    public IReadOnlyList<Ma2SongProgress> Songs => _songs;

    public bool IsRunning { get; private set; }

    /// <summary>Set when the whole batch aborts (connection/login failure).</summary>
    public string? FatalMessage { get; private set; }

    public int SucceededCount => _songs.Count(song => song.State.Status == Ma2StepStatus.Done);

    public int FailedCount => _songs.Count(song => song.State.Status == Ma2StepStatus.Failed);

    public bool IsComplete =>
        !IsRunning && _songs.Length > 0
        && _songs.All(song => song.State.Status is not (Ma2StepStatus.Pending or Ma2StepStatus.Running));

    public async Task RunAsync(IReadOnlyList<Ma2SongCommands> input, string host, string username, string password, CancellationToken cancellationToken = default)
    {
        _songs = input.Select(song => new Ma2SongProgress(song.ItemId, song.Name, Ma2StepState.Pending)).ToArray();
        IsRunning = true;
        FatalMessage = null;
        RaiseChanged();
        try
        {
            try
            {
                await _transport.ConnectAsync(cancellationToken);
                await _transport.LoginAsync(username, password, cancellationToken);
            }
            catch (Exception error)
            {
                var message = Ma2FailureText.Message(error);
                FatalMessage = message;
                for (var index = 0; index < _songs.Length; index++)
                {
                    SetState(index, Ma2StepState.Failed(message));
                }

                await _transport.DisconnectAsync();
                return;
            }

            for (var index = 0; index < input.Count; index++)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    for (var remaining = index; remaining < _songs.Length; remaining++)
                    {
                        if (_songs[remaining].State.Status == Ma2StepStatus.Pending)
                        {
                            SetState(remaining, Ma2StepState.Failed("Cancelled"));
                        }
                    }

                    break;
                }

                SetState(index, Ma2StepState.Running);
                try
                {
                    foreach (var command in input[index].Commands)
                    {
                        await _transport.SendAsync(command, cancellationToken);
                        if (_interCommandDelay > TimeSpan.Zero)
                        {
                            await Task.Delay(_interCommandDelay, cancellationToken);
                        }
                    }

                    SetState(index, Ma2StepState.Done);
                }
                catch (Ma2TelnetException error) when (error.Failure.IsFatal)
                {
                    // The session is gone — fail this song and every remaining one.
                    var message = Ma2FailureText.Message(error);
                    FatalMessage = message;
                    for (var remaining = index; remaining < _songs.Length; remaining++)
                    {
                        if (_songs[remaining].State.Status != Ma2StepStatus.Done)
                        {
                            SetState(remaining, Ma2StepState.Failed(message));
                        }
                    }

                    break;
                }
                catch (Exception error)
                {
                    // A rejected command (or a cancel mid-song) — skip this song.
                    SetState(index, Ma2StepState.Failed(Ma2FailureText.Message(error)));
                }
            }

            await _transport.DisconnectAsync();
        }
        finally
        {
            IsRunning = false;
            RaiseChanged();
        }
    }

    private void SetState(int index, Ma2StepState state)
    {
        _songs[index] = _songs[index] with { State = state };
        RaiseChanged();
    }

    private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);
}
