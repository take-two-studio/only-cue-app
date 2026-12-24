using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using OnlyCue.App.ViewModels.Localization;
using OnlyCue.App.ViewModels.Settings;

namespace OnlyCue.App.Views;

/// <summary>The Start page (<c>StartView</c>): shown at launch when no document
/// is opened, and when the last document window closes.</summary>
public sealed class StartWindow : Window
{
    private readonly AppShell _shell;
    private readonly StartViewModel _viewModel;
    private readonly StackPanel _recents = new() { Spacing = 2 };

    public StartWindow(AppShell shell, StartViewModel viewModel)
    {
        _shell = shell;
        _viewModel = viewModel;
        Title = "OnlyCue";
        ExtendsContentIntoTitleBar = true;
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "OnlyCue.ico"));
        Infrastructure.WindowSizing.ResizeDips(this, 820, 520);
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsMaximizable = false;
        }

        Content = Build();
        _viewModel.Recents.CollectionChanged += (_, _) => RebuildRecents();
        Closed += (_, _) => _viewModel.Dispose();
        RebuildRecents();
    }

    private static Style Style(string key) => (Style)Application.Current.Resources[key];

    private static Brush Brush(string key) => (Brush)Application.Current.Resources[key];

    private UIElement Build()
    {
        var root = new Controls.GroupGrid { Background = Brush("DSSurface") };
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        AutomationProperties.SetAutomationId(root, "startView");

        var left = new StackPanel { Spacing = 12, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(40, 40, 32, 40) };
        left.Children.Add(new Image { Source = new BitmapImage(new Uri("ms-appx:///Assets/AppIcon.png")), Width = 72, Height = 72, HorizontalAlignment = HorizontalAlignment.Left });
        left.Children.Add(new TextBlock { Text = "OnlyCue", Style = Style("DSTitle"), FontSize = 26 });
        left.Children.Add(new TextBlock { Text = L.T("Plan and run lighting cues against your media."), Style = Style("DSSecondary"), TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.None });
        left.Children.Add(ActionButton("New Project", "", () => _shell.NewDocument(), "startNewProject", primary: true));
        left.Children.Add(ActionButton("New from Template…", "", () => _ = _shell.NewFromTemplateAsync(), "startNewFromTemplate"));
        left.Children.Add(ActionButton("Open Other…", "", () => _ = _shell.OpenAsync(), "startOpenOther"));
        root.Children.Add(left);

        var right = new Grid { Background = Brush("DSPanel"), Padding = new Thickness(24, 48, 24, 24) };
        right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        right.Children.Add(new TextBlock { Text = L.T("Recent Projects").ToUpperInvariant(), Style = Style("DSSectionHeader"), Margin = new Thickness(0, 0, 0, 8) });
        var scroller = new ScrollViewer { Content = _recents };
        Grid.SetRow(scroller, 1);
        right.Children.Add(scroller);
        Grid.SetColumn(right, 1);
        root.Children.Add(right);
        return root;
    }

    private static Button ActionButton(string title, string glyph, Action action, string id, bool primary = false)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        content.Children.Add(new FontIcon { Glyph = glyph, FontSize = 14 });
        content.Children.Add(new TextBlock { Text = L.T(title) });
        var button = new Button
        {
            Content = content,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(14, 8, 14, 8)
        };
        if (primary)
        {
            button.Style = Style("DSPrimaryButton");
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
        }

        button.Click += (_, _) => action();
        AutomationProperties.SetAutomationId(button, id);
        return button;
    }

    private void RebuildRecents()
    {
        _recents.Children.Clear();
        if (_viewModel.Recents.Count == 0)
        {
            _recents.Children.Add(new TextBlock { Text = L.T("No recent projects"), Style = Style("DSSecondary") });
            return;
        }

        foreach (var recent in _viewModel.Recents)
        {
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = recent.Name, Style = Style("DSBody") });
            text.Children.Add(new TextBlock { Text = recent.Folder, Style = Style("DSSmall"), TextTrimming = TextTrimming.CharacterEllipsis });
            var button = new Button
            {
                Content = text,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Background = Brush("DSTransparent"),
                BorderThickness = new Thickness(0)
            };
            var path = recent.Path;
            button.Click += (_, _) => _ = _shell.OpenPathAsync(path);
            var forget = new MenuFlyoutItem { Text = L.T("Remove from Recents") };
            forget.Click += (_, _) => _viewModel.Forget(path);
            button.ContextFlyout = new MenuFlyout { Items = { forget } };
            AutomationProperties.SetAutomationId(button, "recentProject-" + recent.Name);
            _recents.Children.Add(button);
        }
    }
}
