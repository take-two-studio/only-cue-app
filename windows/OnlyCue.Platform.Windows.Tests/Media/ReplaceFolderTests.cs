using OnlyCue.App.ViewModels.Infrastructure;
using OnlyCue.Core.Document;
using OnlyCue.Core.Export;
using OnlyCue.Platform.Windows.Media;
using OnlyCue.Services.Export;

namespace OnlyCue.Platform.Windows.Tests.Media;

/// <summary>Export Bundle over the bundle that is playing (#978). Windows refuses to move a folder
/// while a file in it is open, and <c>MediaPlayer</c> gives its file up late.</summary>
public sealed class ReplaceFolderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "onlycue-replace-" + Guid.NewGuid().ToString("N")[..8]);

    private readonly PlayerEngineAdapter _adapter =
        new(new WindowsPlaybackBackend(new NAudioPlaybackBackend(() => new ManualWavePlayer())));

    public void Dispose()
    {
        _adapter.Dispose();
        for (var attempt = 0; Directory.Exists(_root); attempt++)
        {
            try
            {
                Directory.Delete(_root, recursive: true);
            }
            catch (IOException) when (attempt < 20)
            {
                Thread.Sleep(100);
            }
        }
    }

    [Theory]
    [InlineData("tone-stereo-60s.m4a", MediaKind.Audio)]
    [InlineData("silent-video-90s.mov", MediaKind.Video)]
    public async Task ALoadedClip_IsReleased_AndLoadsAgain(string name, MediaKind kind)
    {
        var show = Path.Combine(_root, "Show");
        var clip = Path.Combine(show, "media", name);
        Directory.CreateDirectory(Path.GetDirectoryName(clip)!);
        File.Copy(Fixtures.Path(name), clip);
        var item = new MediaItem { Id = Guid.NewGuid(), Media = new MediaReference { DisplayName = name, Kind = kind, Duration = 60 } };
        var model = new ProjectModel { Name = "Show", Items = [item] };
        var layout = BundleWriter.Layout([new BundleLayout.Source(item.Id, name, clip)], show);
        Task Load() => _adapter.LoadAsync(clip, kind, new MediaPlaybackOptions(item.Id, MutedChannel: null), CancellationToken.None);
        await Load();
        _adapter.Play();
        await Task.Delay(300);

        ExportFolder.Write(layout, show, null, [], path => BundleWriter.Write(layout, model, path), releaseFiles: _adapter.Unload);

        Assert.Equal(["Show"], Directory.EnumerateFileSystemEntries(_root).Select(path => Path.GetFileName(path)));
        Assert.Equal(new FileInfo(Fixtures.Path(name)).Length, new FileInfo(clip).Length);
        await Load();
        Assert.True(_adapter.Duration > 50);
    }
}
