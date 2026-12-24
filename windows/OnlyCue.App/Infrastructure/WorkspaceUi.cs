using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using OnlyCue.App.Controls;
using OnlyCue.App.ViewModels.Localization;
using OnlyCue.App.ViewModels.Workspace;
using OnlyCue.App.Views;

namespace OnlyCue.App.Infrastructure;

/// <summary>
/// View ▸ Workspace (macOS <c>AppCommands+Workspace.swift</c>) and its two
/// sheets, <c>WorkspaceNameSheet</c> and <c>ManageWorkspacesSheet</c>. Every
/// command acts on the window that owns the menu — layout is per window.
/// </summary>
public static class WorkspaceUi
{
    /// <summary>The submenu; <paramref name="refreshers"/> rebuilds it whenever
    /// the menu bar refreshes (presets or selection changed).</summary>
    public static MenuFlyoutSubItem BuildMenu(DocumentWindow window, List<Action> refreshers)
    {
        var menu = new MenuFlyoutSubItem { Text = L.T("Workspace") };
        AutomationProperties.SetAutomationId(menu, "workspaceMenu");
        void Fill() => FillMenu(menu, window, Fill);
        refreshers.Add(Fill);
        return menu;
    }

    private static void FillMenu(MenuFlyoutSubItem menu, DocumentWindow window, Action refill)
    {
        var workspace = window.Workspace;
        menu.Items.Clear();
        foreach (var name in workspace.PresetNames)
        {
            var preset = new ToggleMenuFlyoutItem { Text = name, IsChecked = workspace.SelectedName == name };
            AutomationProperties.SetAutomationId(preset, "workspacePreset." + name);
            preset.Click += (_, _) =>
            {
                workspace.Apply(name);
                refill(); // re-clicking the checked preset unchecks it locally
            };
            menu.Items.Add(preset);
        }

        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Item("Save Current Layout As…", "workspaceSaveAsMenuItem", () => _ = SaveAsAsync(window)));
        var overwrite = Item(workspace.OverwriteTitle, "workspaceOverwriteMenuItem", workspace.Overwrite, localize: false);
        overwrite.IsEnabled = workspace.CanOverwrite;
        menu.Items.Add(overwrite);
        menu.Items.Add(Item("Manage Workspaces…", "manageWorkspacesMenuItem", () => _ = ManageAsync(window)));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Item("Reset to Default", "workspaceResetMenuItem", workspace.ResetToDefault));
    }

    private static MenuFlyoutItem Item(string title, string id, Action invoke, bool localize = true)
    {
        var item = new MenuFlyoutItem { Text = localize ? L.T(title) : title };
        AutomationProperties.SetAutomationId(item, id);
        item.Click += (_, _) => invoke();
        return item;
    }

    // MARK: - Save Current Layout As… (WorkspaceNameSheet)

    public static async Task SaveAsAsync(DocumentWindow window)
    {
        var workspace = window.Workspace;
        var field = new TextBox { PlaceholderText = L.T("Workspace name"), MinWidth = 320 };
        AutomationProperties.SetAutomationId(field, "workspaceNameField");
        var problem = ProblemText();
        var dialog = new ContentDialog
        {
            Title = L.T("Save Workspace"),
            Content = new StackPanel { Spacing = 8, Children = { field, problem } },
            PrimaryButtonText = L.T("Save"),
            CloseButtonText = L.T("Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
            RequestedTheme = ElementTheme.Dark
        };
        AutomationProperties.SetAutomationId(dialog, "workspaceNameSheet");
        field.TextChanged += (_, _) =>
        {
            var message = workspace.ValidateSaveAsName(field.Text);
            problem.Text = message ?? string.Empty;
            dialog.IsPrimaryButtonEnabled = message is null;
        };

        if (await window.Dialogs.ShowAsync(dialog) == ContentDialogResult.Primary)
        {
            workspace.SaveAs(field.Text);
        }
    }

    // MARK: - Manage Workspaces… (ManageWorkspacesSheet)

    public static async Task ManageAsync(DocumentWindow window)
    {
        var workspace = window.Workspace;
        var list = new StackPanel { Spacing = 2, MinWidth = 420 };

        void Rebuild()
        {
            list.Children.Clear();
            foreach (var name in workspace.PresetNames)
            {
                list.Children.Add(Row(workspace, name));
            }
        }

        void OnChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(WorkspaceViewModel.PresetNames) or nameof(WorkspaceViewModel.SelectedName))
            {
                Rebuild();
            }
        }

        Rebuild();
        var dialog = new ContentDialog
        {
            Title = L.T("Manage Workspaces"),
            Content = new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    new ScrollViewer { Content = list, MaxHeight = 360, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
                    Note(L.T("The built-in Default workspace can't be renamed or deleted."))
                }
            },
            CloseButtonText = L.T("Done"),
            DefaultButton = ContentDialogButton.Close,
            RequestedTheme = ElementTheme.Dark
        };
        AutomationProperties.SetAutomationId(dialog, "manageWorkspacesSheet");
        workspace.PropertyChanged += OnChanged;
        try
        {
            await window.Dialogs.ShowAsync(dialog);
        }
        finally
        {
            workspace.PropertyChanged -= OnChanged;
        }
    }

    private static GroupGrid Row(WorkspaceViewModel workspace, string name)
    {
        var row = new GroupGrid { ColumnSpacing = 8, Padding = new Thickness(4, 4, 4, 4) };
        AutomationProperties.SetAutomationId(row, "workspaceRow." + name);
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var check = new FontIcon { Glyph = "\uE73E", FontSize = 12, Opacity = workspace.SelectedName == name ? 1 : 0 };
        var title = new TextBlock { Text = name, Style = Resource<Style>("DSBody"), VerticalAlignment = VerticalAlignment.Center };
        var rename = new Button { Content = L.T("Rename"), IsEnabled = workspace.CanModify(name) };
        AutomationProperties.SetAutomationId(rename, "workspaceRename." + name);
        var delete = new Button { Content = L.T("Delete"), IsEnabled = workspace.CanModify(name) };
        AutomationProperties.SetAutomationId(delete, "workspaceDelete." + name);

        // Rename and confirm in flyouts, not ContentDialogs: this sheet is itself
        // a ContentDialog and WinUI shows one at a time.
        rename.Click += (_, _) => RenameFlyout(workspace, name).ShowAt(rename);
        delete.Click += (_, _) => DeleteFlyout(workspace, name).ShowAt(delete);

        Grid.SetColumn(title, 1);
        Grid.SetColumn(rename, 2);
        Grid.SetColumn(delete, 3);
        row.Children.Add(check);
        row.Children.Add(title);
        row.Children.Add(rename);
        row.Children.Add(delete);
        return row;
    }

    private static Flyout RenameFlyout(WorkspaceViewModel workspace, string name)
    {
        var field = new TextBox { Text = name, MinWidth = 240 };
        AutomationProperties.SetAutomationId(field, "workspaceNameField");
        var problem = ProblemText();
        var commit = new Button { Content = L.T("Rename"), Style = Resource<Style>("DSPrimaryButton") };
        AutomationProperties.SetAutomationId(commit, "workspaceNameCommitButton");
        var flyout = new Flyout
        {
            Content = new StackPanel
            {
                Spacing = 8,
                MaxWidth = 300,
                Children = { new TextBlock { Text = L.T("Rename Workspace"), Style = Resource<Style>("DSHeading") }, field, problem, commit }
            }
        };
        field.TextChanged += (_, _) =>
        {
            var message = workspace.ValidateRenameName(name, field.Text);
            problem.Text = message ?? string.Empty;
            commit.IsEnabled = message is null;
        };
        commit.Click += (_, _) =>
        {
            if (workspace.Rename(name, field.Text) is { } message)
            {
                problem.Text = message;
                return;
            }

            flyout.Hide();
        };
        return flyout;
    }

    private static Flyout DeleteFlyout(WorkspaceViewModel workspace, string name)
    {
        var confirm = new Button { Content = L.T("Delete"), Style = Resource<Style>("DSPrimaryButton") };
        AutomationProperties.SetAutomationId(confirm, "workspaceDeleteConfirm");
        var flyout = new Flyout
        {
            Content = new StackPanel
            {
                Spacing = 8,
                MaxWidth = 300,
                Children =
                {
                    new TextBlock { Text = L.F("Delete \"%@\"?", name), Style = Resource<Style>("DSHeading") },
                    Note(L.T("The workspace is removed. Windows keep their current arrangement.")),
                    confirm
                }
            }
        };
        confirm.Click += (_, _) =>
        {
            flyout.Hide();
            workspace.Delete(name);
        };
        return flyout;
    }

    private static TextBlock ProblemText()
    {
        var text = new TextBlock
        {
            Style = Resource<Style>("DSSmall"),
            Foreground = Resource<Brush>("DSDanger"),
            TextWrapping = TextWrapping.Wrap
        };
        AutomationProperties.SetAutomationId(text, "workspaceNameProblem");
        return text;
    }

    private static TextBlock Note(string text) => new()
    {
        Text = text,
        Style = Resource<Style>("DSSmall"),
        TextWrapping = TextWrapping.Wrap
    };

    private static T Resource<T>(string key) => (T)Application.Current.Resources[key];
}
