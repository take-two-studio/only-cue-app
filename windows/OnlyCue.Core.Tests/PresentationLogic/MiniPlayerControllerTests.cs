using OnlyCue.Core.Presentation;

namespace OnlyCue.Core.Tests.PresentationLogic;

/// <summary>
/// Ports <c>OnlyCueTests/MiniPlayerControllerTests.swift</c> and
/// <c>OnlyCueTests/MiniPlayerControllerConfigTests.swift</c> against a fake
/// panel. The <c>NSPanel</c> becomes <see cref="IMiniPlayerPanel"/>, which the
/// WinUI shell implements with a window; the configuration the Swift tests read
/// off the live panel is now the <see cref="MiniPlayerPanelConfiguration"/> the
/// controller hands the factory.
/// </summary>
public sealed class MiniPlayerControllerTests
{
    private readonly List<FakePanel> _made = [];

    private MiniPlayerController MakeController() => new(configuration =>
    {
        var panel = new FakePanel(configuration);
        _made.Add(panel);
        return panel;
    });

    [Fact]
    public void StartsHidden()
    {
        var controller = MakeController();
        Assert.False(controller.IsVisible);
        Assert.Null(controller.ConfiguredPanel);
    }

    [Fact]
    public void ShowThenHide()
    {
        var controller = MakeController();
        controller.Show("Clip.wav", "OnlyCue.MiniPlayerTest");
        Assert.True(controller.IsVisible);
        controller.Hide();
        Assert.False(controller.IsVisible);
    }

    [Fact]
    public void ToggleFlipsVisibility()
    {
        var controller = MakeController();
        controller.Toggle("Clip.wav", "OnlyCue.MiniPlayerTest");
        Assert.True(controller.IsVisible);
        controller.Toggle("Clip.wav", "OnlyCue.MiniPlayerTest");
        Assert.False(controller.IsVisible);
    }

    [Fact]
    public void ReshowReusesPanelAndUpdatesTitle()
    {
        var controller = MakeController();
        controller.Show("First.wav", "OnlyCue.MiniPlayerTest");
        controller.Hide();
        controller.Show("Second.wav", "OnlyCue.MiniPlayerTest");

        Assert.True(controller.IsVisible);
        Assert.Single(_made);
        Assert.Equal("Second.wav", _made[0].Title);

        controller.Close();
        Assert.False(controller.IsVisible);
        Assert.True(_made[0].IsClosed);
        Assert.Null(controller.ConfiguredPanel);
    }

    [Fact]
    public void SetTitle_UpdatesTheLivePanel()
    {
        var controller = MakeController();
        controller.Show("First.wav", "OnlyCue.MiniPlayerTest");
        controller.SetTitle("Renamed.wav");
        Assert.Equal("Renamed.wav", _made[0].Title);
    }

    [Fact]
    public void IsKeyMiniPanel_IsFalseWhenPanelHidden()
    {
        var controller = MakeController();
        Assert.False(controller.IsKeyMiniPanel);
        controller.Show("Clip.wav", "OnlyCue.MiniPlayerTest");
        controller.Hide();
        Assert.False(controller.IsKeyMiniPanel);
    }

    [Fact]
    public void IsKeyMiniPanel_ReadsThePanelAtCallTime()
    {
        var controller = MakeController();
        controller.Show("Clip.wav", "OnlyCue.MiniPlayerTest");
        _made[0].IsKeyWindow = true;
        Assert.True(controller.IsKeyMiniPanel);
    }

    [Fact]
    public void UserClose_IsForwarded_UntilTheControllerCloses()
    {
        var controller = MakeController();
        var closes = 0;
        controller.OnUserClosedPanel = () => closes++;
        controller.Show("Clip.wav", "OnlyCue.MiniPlayerTest");

        _made[0].SimulateUserClose();
        Assert.Equal(1, closes);

        controller.Close();
        _made[0].SimulateUserClose();
        Assert.Equal(1, closes);
    }

    // MARK: - Configuration (#761)

    [Fact]
    public void Panel_IsFocusable_ForClickToFocus()
    {
        Assert.True(MiniPlayerController.Configuration("x").CanTakeFocus);
    }

    [Fact]
    public void Panel_MovesByTitleBarOnly()
    {
        Assert.False(MiniPlayerController.Configuration("x").IsMovableByBody);
    }

    [Fact]
    public void Panel_ResizableWidthClampedToPolicy()
    {
        var configuration = MiniPlayerController.Configuration("x");
        Assert.True(configuration.IsResizable);
        Assert.Equal(MiniPlayerSize.Min, configuration.MinWidth);
        Assert.Equal(MiniPlayerSize.Max, configuration.MaxWidth);
        Assert.Equal(MiniPlayerSize.Default, configuration.DefaultWidth);
    }

    [Fact]
    public void Panel_StaysOnTop()
    {
        Assert.True(MiniPlayerController.Configuration("x").IsAlwaysOnTop);
    }

    [Fact]
    public void Panel_ReceivesTheAutosaveName()
    {
        var controller = MakeController();
        controller.Show("Clip.wav", "OnlyCue.MiniPlayer.doc-1");
        Assert.Equal("OnlyCue.MiniPlayer.doc-1", _made[0].Configuration.AutosaveName);
    }

    [Fact]
    public void RestoredWidth_ClampsAStaleAutosave()
    {
        Assert.Equal(660, MiniPlayerController.RestoredWidth(620));
        Assert.Equal(800, MiniPlayerController.RestoredWidth(800));
        Assert.Equal(MiniPlayerSize.Default, MiniPlayerController.RestoredWidth(null));
    }

    private sealed class FakePanel(MiniPlayerPanelConfiguration configuration) : IMiniPlayerPanel
    {
        public MiniPlayerPanelConfiguration Configuration { get; } = configuration;

        public string Title { get; set; } = string.Empty;

        public bool IsVisible { get; private set; }

        public bool IsKeyWindow { get; set; }

        public bool IsClosed { get; private set; }

        public event EventHandler? UserClosed;

        public void Show() => IsVisible = true;

        public void Hide()
        {
            IsVisible = false;
            IsKeyWindow = false;
        }

        public void Close()
        {
            IsClosed = true;
            IsVisible = false;
        }

        public void SimulateUserClose()
        {
            IsVisible = false;
            UserClosed?.Invoke(this, EventArgs.Empty);
        }
    }
}
