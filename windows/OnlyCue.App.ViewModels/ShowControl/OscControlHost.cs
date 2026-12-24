using OnlyCue.App.ViewModels.Document;
using OnlyCue.App.ViewModels.Infrastructure;
using OnlyCue.Core.Osc;

namespace OnlyCue.App.ViewModels.ShowControl;

/// <summary>
/// Drives the receive-only OSC server and applies its commands to the
/// frontmost document. Mirrors macOS <c>OSCServerHost</c>'s dispatch, with one
/// deliberate difference: macOS binds one server per document window and the
/// kernel picks which one receives (ADR-016); Windows runs one app-level server
/// that targets the active window, which is the "one document responds"
/// behaviour made deterministic.
/// </summary>
public sealed class OscControlHost : IDisposable
{
    private readonly IOscServer _server;
    private readonly OscServerSettingsStore _settings;
    private readonly IUiDispatcher _dispatcher;
    private readonly Func<DocumentViewModel?> _activeDocument;

    public OscControlHost(IOscServer server, OscServerSettingsStore settings, IUiDispatcher dispatcher, Func<DocumentViewModel?> activeDocument)
    {
        _server = server;
        _settings = settings;
        _dispatcher = dispatcher;
        _activeDocument = activeDocument;
        _server.CommandReceived += OnCommand;
        _settings.Changed += OnSettingsChanged;
        OscServerHost.Sync(_server, _settings);
    }

    public IOscServer Server => _server;

    public OscServerSettingsStore Settings => _settings;

    private void OnSettingsChanged(object? sender, EventArgs e) => OscServerHost.Sync(_server, _settings);

    private void OnCommand(object? sender, OscCommand command) => _dispatcher.Post(() => _ = ApplyAsync(command));

    /// <summary>Applies one command to the active document. Public for tests.</summary>
    public async Task ApplyAsync(OscCommand command)
    {
        if (_activeDocument() is not { } document)
        {
            return;
        }

        switch (OscServerHost.Effect(command, document.Engine.CurrentTime))
        {
            case OscEffect.Seek seek:
                if (seek.PauseFirst)
                {
                    document.Engine.Pause();
                }

                await document.SeekAsync(seek.Time);
                break;
            case OscEffect.Play:
                document.Engine.Play();
                break;
            case OscEffect.Pause:
                document.Engine.Pause();
                break;
            case OscEffect.AddCue:
                // Read-only Show mode forbids cue creation by any means (#592).
                document.AddCueAtPlayheadCommand.Execute(null);
                break;
            case OscEffect.StepNext:
                await document.StepCueAsync(forward: true);
                break;
            case OscEffect.StepPrevious:
                await document.StepCueAsync(forward: false);
                break;
            case OscEffect.GoNextAndPlay:
                // Not mode-gated — an external sender fires it deliberately (#645).
                await document.GoAsync();
                break;
        }

        document.Transport.Refresh();
    }

    public void Dispose()
    {
        _server.CommandReceived -= OnCommand;
        _settings.Changed -= OnSettingsChanged;
        _server.Stop();
    }
}
