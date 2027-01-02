using OnlyCue.App.ViewModels.Infrastructure;
using OnlyCue.Core.Document;
using OnlyCue.Core.Media;

namespace OnlyCue.App.ViewModels.Tests;

internal sealed class InlineDispatcher : IUiDispatcher
{
    public void Post(Action action) => action();
}

internal sealed class ManualTimerFactory : IUiTimerFactory
{
    public List<ManualTimer> Timers { get; } = [];

    public IUiTimer Create(TimeSpan interval)
    {
        var timer = new ManualTimer();
        Timers.Add(timer);
        return timer;
    }

    /// <summary>Fires every running timer once.</summary>
    public void TickAll()
    {
        foreach (var timer in Timers.Where(timer => timer.IsRunning).ToList())
        {
            timer.Fire();
        }
    }

    internal sealed class ManualTimer : IUiTimer
    {
        public event EventHandler? Tick;

        public bool IsRunning { get; private set; }

        public void Start() => IsRunning = true;

        public void Stop() => IsRunning = false;

        public void Fire() => Tick?.Invoke(this, EventArgs.Empty);

        public void Dispose() => IsRunning = false;
    }
}

internal sealed class FakePlaybackEngine : IPlaybackEngine
{
    public event EventHandler? StateChanged;

    public event EventHandler? MediaEnded;

    public double CurrentTime { get; set; }

    public double Duration { get; set; } = 120;

    public bool IsPlaying { get; private set; }

    public bool IsLoaded => LoadedPath is not null;

    public double Rate { get; set; } = 1;

    public MediaKind? LoadedKind { get; private set; }

    public object? VideoSurface => null;

    public string? LoadedPath { get; private set; }

    public MediaPlaybackOptions? LoadedOptions { get; private set; }

    public List<string> Log { get; } = [];

    /// <summary>When set, a load waits for it, like a file on a slow disk.</summary>
    public TaskCompletionSource? LoadGate { get; set; }

    public async Task LoadAsync(string path, MediaKind kind, MediaPlaybackOptions options, CancellationToken cancellationToken)
    {
        if (LoadGate is { } gate)
        {
            // Like the real one: opening a file cannot be stopped, only its result ignored.
            await gate.Task;
            cancellationToken.ThrowIfCancellationRequested();
        }

        LoadedPath = path;
        LoadedKind = kind;
        LoadedOptions = options;
        CurrentTime = 0;
        Log.Add($"load {Path.GetFileName(path)}");
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Unload()
    {
        LoadedPath = null;
        LoadedKind = null;
        IsPlaying = false;
        Log.Add("unload");
    }

    public void Play()
    {
        IsPlaying = true;
        Log.Add("play");
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Pause()
    {
        IsPlaying = false;
        Log.Add("pause");
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>When set, a seek waits for it, like a video.</summary>
    public TaskCompletionSource? SeekGate { get; set; }

    public async Task SeekAsync(double seconds)
    {
        if (SeekGate is { } gate)
        {
            await gate.Task;
        }

        CurrentTime = seconds;
        Log.Add($"seek {seconds.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
    }

    public void RaiseEnded() => MediaEnded?.Invoke(this, EventArgs.Empty);

    public void Dispose()
    {
    }
}

internal sealed class FakeDialogService : IDialogService
{
    public Queue<string?> OpenFileAnswers { get; } = new();

    public Queue<IReadOnlyList<string>> OpenFilesAnswers { get; } = new();

    public Queue<string?> SaveFileAnswers { get; } = new();

    public Queue<string?> FolderAnswers { get; } = new();

    public Queue<bool> ConfirmAnswers { get; } = new();

    public Queue<SaveChangesChoice> SaveChangesAnswers { get; } = new();

    public Queue<DialogChoice> ChoiceAnswers { get; } = new();

    public List<(string Title, string Message)> Alerts { get; } = [];

    public List<(string Title, string Message)> Confirms { get; } = [];

    public Task<string?> PickOpenFileAsync(string title, IReadOnlyList<FileTypeFilter> filters) =>
        Task.FromResult(OpenFileAnswers.Count > 0 ? OpenFileAnswers.Dequeue() : null);

    public Task<IReadOnlyList<string>> PickOpenFilesAsync(string title, IReadOnlyList<FileTypeFilter> filters) =>
        Task.FromResult(OpenFilesAnswers.Count > 0 ? OpenFilesAnswers.Dequeue() : (IReadOnlyList<string>)[]);

    public Task<string?> PickSaveFileAsync(string title, string suggestedFileName, IReadOnlyList<FileTypeFilter> filters) =>
        Task.FromResult(SaveFileAnswers.Count > 0 ? SaveFileAnswers.Dequeue() : null);

    /// <summary>What happens to the document while the folder picker is open.</summary>
    public Action? OnPickFolder { get; set; }

    public Task<string?> PickFolderAsync(string title)
    {
        OnPickFolder?.Invoke();
        return Task.FromResult(FolderAnswers.Count > 0 ? FolderAnswers.Dequeue() : null);
    }

    public Task AlertAsync(string title, string message)
    {
        Alerts.Add((title, message));
        return Task.CompletedTask;
    }

    public Task<bool> ConfirmAsync(string title, string message, string primaryButton, string closeButton)
    {
        Confirms.Add((title, message));
        return Task.FromResult(ConfirmAnswers.Count > 0 && ConfirmAnswers.Dequeue());
    }

    public Task<DialogChoice> ChooseAsync(string title, string message, string primaryButton, string secondaryButton, string closeButton)
    {
        Confirms.Add((title, message));
        return Task.FromResult(ChoiceAnswers.Count > 0 ? ChoiceAnswers.Dequeue() : DialogChoice.Cancel);
    }

    public Task<SaveChangesChoice> AskSaveChangesAsync(string documentName) =>
        Task.FromResult(SaveChangesAnswers.Count > 0 ? SaveChangesAnswers.Dequeue() : SaveChangesChoice.Cancel);
}

/// <summary>Resolves every item to <c>{root}/{displayName}</c> unless the
/// display name is listed as missing.</summary>
internal sealed class FakeMediaPathResolver(string root, bool requireExisting = false) : IMediaPathResolver
{
    public HashSet<string> Missing { get; } = [];

    public string? Resolve(MediaItem item, string? documentDirectory)
    {
        var path = Path.Combine(root, item.Media.DisplayName);
        if (Missing.Contains(item.Media.DisplayName) || requireExisting && !File.Exists(path))
        {
            return null;
        }

        return path;
    }
}

internal sealed class FakeWaveformProvider : IWaveformProvider
{
    public int Calls { get; private set; }

    public int? LastExcludedChannel { get; private set; }

    /// <summary>When set, decoding waits for it, like a long file.</summary>
    public TaskCompletionSource? Gate { get; set; }

    public async Task<WaveformData?> LoadAsync(string path, int? excludingChannel, IProgress<WaveformData>? progress, CancellationToken cancellationToken)
    {
        Calls++;
        LastExcludedChannel = excludingChannel;
        if (Gate is { } gate)
        {
            await gate.Task.WaitAsync(cancellationToken);
        }

        return new WaveformData(120, 10, [new float[1200]], [new float[1200]]);
    }
}

/// <summary>A decoder stand-in: answers with a configured track and channel count.</summary>
internal sealed class FakeStripedTimecodeResolver : OnlyCue.Core.Ltc.IStripedTimecodeResolver
{
    public StripedTimecodeTrack? Track { get; set; }

    public StripedTimecodeTrack? FullFileTrack { get; set; }

    public int ChannelCount { get; set; } = 2;

    public int DetectCalls { get; private set; }

    /// <summary>Fails the scan the way an unreadable file does.</summary>
    public bool FailsToRead { get; set; }

    public Task<StripedTimecodeTrack?> StripedTimecodeAsync(MediaItem? item, CancellationToken cancellationToken = default)
    {
        DetectCalls++;
        if (FailsToRead)
        {
            return Task.FromException<StripedTimecodeTrack?>(new AudioDecodeException(AudioDecodeError.ReaderFailed, "not media"));
        }

        var denied = item?.LtcChannelSelection.DeniesLtc == true;
        return Task.FromResult(denied ? null : Track);
    }

    public Task<StripedTimecodeTrack?> FullFileStripedTimecodeAsync(MediaItem? item, int channel, CancellationToken cancellationToken = default) =>
        Task.FromResult(FullFileTrack);

    public Task<int> AudioChannelCountAsync(MediaItem? item, CancellationToken cancellationToken = default) =>
        Task.FromResult(ChannelCount);
}
