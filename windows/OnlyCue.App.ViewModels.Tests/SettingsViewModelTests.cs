using OnlyCue.App.ViewModels.Localization;
using OnlyCue.App.ViewModels.Settings;
using OnlyCue.Core.AppModel;
using OnlyCue.Core.AppModel.Keyboard;
using OnlyCue.Core.Ltc;
using OnlyCue.Core.Ma2;
using OnlyCue.Core.Osc;
using OnlyCue.Core.Settings;

namespace OnlyCue.App.ViewModels.Tests;

/// <summary>The Settings window tabs (General, Keyboard, OSC, grandMA2) and
/// the Start page.</summary>
public sealed class SettingsViewModelTests
{
    private readonly InMemorySettingsStore _settings = new();

    [Fact]
    public void AudioHint_SaysTheMediaIsSilent_WithoutTrackChannels()
    {
        var routing = new LtcRoutingSettings(true, "interface", [ChannelRole.Ltc, ChannelRole.Silent]);

        Assert.StartsWith("No channel is assigned to Track L", AudioRoutingHint.For(routing));
        Assert.StartsWith("沒有聲道指派給 Track L", StringCatalog.Embedded.Get(AudioRoutingHint.For(routing)!, "zh-Hant"));
        Assert.Null(AudioRoutingHint.For(routing.Assigning(ChannelRole.TrackLeft, 1)));
        Assert.Null(AudioRoutingHint.For(LtcRoutingSettings.Default));
    }

    [Fact]
    public void Keyboard_RecordsAChordAndFlagsConflicts()
    {
        var store = new KeymapStore(_settings);
        var vm = new KeyboardSettingsViewModel(store);
        var addCue = vm.Rows.Single(row => row.Action == KeymapAction.AddCue);
        Assert.Equal("M", addCue.ChordText);

        vm.BeginRecording(KeymapAction.AddCue);
        Assert.True(vm.IsRecording);
        vm.Record(KeyChord.From("s", KeyModifiers.None)!);

        Assert.False(vm.IsRecording);
        Assert.Equal(KeyChord.From("s", KeyModifiers.None), store.ChordFor(KeymapAction.AddCue));
        Assert.Contains(vm.Rows, row => row.Action == KeymapAction.AddCue && row.HasConflict);
        Assert.NotEqual(vm.NoConflictsText, vm.ConflictText);

        vm.Reset(KeymapAction.AddCue);
        Assert.Equal(Keymap.Default.ChordFor(KeymapAction.AddCue), store.ChordFor(KeymapAction.AddCue));
        Assert.Equal(vm.NoConflictsText, vm.ConflictText);
    }

    [Fact]
    public void Keyboard_EscapeCancelsRecording()
    {
        var store = new KeymapStore(_settings);
        var vm = new KeyboardSettingsViewModel(store);

        vm.BeginRecording(KeymapAction.PlayPause);
        vm.CancelRecording();

        Assert.False(vm.IsRecording);
        Assert.Equal(Keymap.Default.ChordFor(KeymapAction.PlayPause), store.ChordFor(KeymapAction.PlayPause));
    }

    [Fact]
    public void Osc_ValidatesThePortAndPersists()
    {
        var store = new OscServerSettingsStore(_settings);
        var vm = new OscSettingsViewModel(store, server: null);

        vm.Enabled = true;
        vm.PortText = "9001";
        Assert.True(vm.CommitPort());
        Assert.True(store.Enabled);
        Assert.Equal(9001, store.Port);

        vm.PortText = "99999";
        Assert.False(vm.CommitPort());
        Assert.Equal(9001, store.Port);
        Assert.NotEmpty(vm.Addresses);
    }

    [Fact]
    public async Task Ma2_ScanFillsTheHost()
    {
        var store = new Ma2ConnectionStore(_settings);
        var vm = new Ma2SettingsViewModel(store, _ => Task.FromResult<IReadOnlyList<string>>(["192.168.1.50"]), () => ["192.168.1.10"]);

        await vm.ScanAsync();

        Assert.Equal("192.168.1.50", store.Host);
        Assert.Equal("192.168.1.50", vm.Host);
    }

    [Fact]
    public void Ma2_PortMustBeValid()
    {
        var store = new Ma2ConnectionStore(_settings);
        var vm = new Ma2SettingsViewModel(store, _ => Task.FromResult<IReadOnlyList<string>>([]), () => []);

        vm.Host = "10.0.0.2";
        vm.PortText = "0";

        Assert.False(vm.Commit());
        vm.PortText = "30000";
        Assert.True(vm.Commit());
        Assert.Equal("10.0.0.2", store.Host);
    }

    [Fact]
    public void General_LanguageChangeAsksForARestart()
    {
        var vm = new GeneralSettingsViewModel(_settings);
        Assert.False(vm.NeedsRestart);

        vm.SelectedLanguage = AppLanguage.TraditionalChinese;

        Assert.True(vm.NeedsRestart);
        Assert.Equal(AppLanguage.TraditionalChinese, LanguagePreference.Current(_settings));
    }

    [Fact]
    public void Start_ListsRecentsThatStillExist()
    {
        var dir = Path.Combine(Path.GetTempPath(), "onlycue-start-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var existing = Path.Combine(dir, "Show.cuelist");
            File.WriteAllBytes(existing, [1]);
            var recents = new RecentProjectsStore(_settings);
            recents.NoteOpened(Path.Combine(dir, "Gone.cuelist"));
            recents.NoteOpened(existing);

            var vm = new StartViewModel(recents);

            var row = Assert.Single(vm.Recents);
            Assert.Equal("Show", row.Name);
            Assert.Equal(existing, row.Path);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
