using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using OnlyCue.App.ViewModels.Infrastructure;
using OnlyCue.App.ViewModels.Localization;
using Windows.Storage.Pickers;

namespace OnlyCue.App.Infrastructure;

public sealed class WinUiDispatcher(DispatcherQueue queue) : IUiDispatcher
{
    public void Post(Action action)
    {
        if (queue.HasThreadAccess)
        {
            action();
        }
        else
        {
            queue.TryEnqueue(() => action());
        }
    }
}

public sealed class WinUiTimerFactory(DispatcherQueue queue) : IUiTimerFactory
{
    public IUiTimer Create(TimeSpan interval) => new WinUiTimer(queue.CreateTimer(), interval);

    private sealed class WinUiTimer : IUiTimer
    {
        private readonly DispatcherQueueTimer _timer;

        public WinUiTimer(DispatcherQueueTimer timer, TimeSpan interval)
        {
            _timer = timer;
            _timer.Interval = interval;
            _timer.IsRepeating = true;
            _timer.Tick += (_, _) => Tick?.Invoke(this, EventArgs.Empty);
        }

        public event EventHandler? Tick;

        public void Start() => _timer.Start();

        public void Stop() => _timer.Stop();

        public void Dispose() => _timer.Stop();
    }
}

/// <summary>Windows pickers and <c>ContentDialog</c>s, parented to one window.
/// Unpackaged WinUI pickers need the owner HWND (<c>InitializeWithWindow</c>).</summary>
public sealed class WinUiDialogService(Window window) : IDialogService
{
    private nint Hwnd => WinRT.Interop.WindowNative.GetWindowHandle(window);

    private XamlRoot? Root => window.Content?.XamlRoot;

    public async Task<string?> PickOpenFileAsync(string title, IReadOnlyList<FileTypeFilter> filters)
    {
        var picker = new FileOpenPicker { ViewMode = PickerViewMode.List, CommitButtonText = title };
        AddFilters(picker.FileTypeFilter, filters);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, Hwnd);
        var file = await picker.PickSingleFileAsync();
        return file?.Path;
    }

    public async Task<IReadOnlyList<string>> PickOpenFilesAsync(string title, IReadOnlyList<FileTypeFilter> filters)
    {
        var picker = new FileOpenPicker { ViewMode = PickerViewMode.List, CommitButtonText = title };
        AddFilters(picker.FileTypeFilter, filters);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, Hwnd);
        var files = await picker.PickMultipleFilesAsync();
        return files is null ? [] : files.Select(file => file.Path).ToList();
    }

    public async Task<string?> PickSaveFileAsync(string title, string suggestedFileName, IReadOnlyList<FileTypeFilter> filters)
    {
        var picker = new FileSavePicker
        {
            SuggestedFileName = Path.GetFileNameWithoutExtension(suggestedFileName),
            CommitButtonText = title
        };
        foreach (var filter in filters)
        {
            picker.FileTypeChoices.Add(filter.Label, filter.Extensions.ToList());
        }

        WinRT.Interop.InitializeWithWindow.Initialize(picker, Hwnd);
        var file = await picker.PickSaveFileAsync();
        return file?.Path;
    }

    public async Task<string?> PickFolderAsync(string title)
    {
        var picker = new FolderPicker { CommitButtonText = title };
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, Hwnd);
        var folder = await picker.PickSingleFolderAsync();
        return folder?.Path;
    }

    public async Task AlertAsync(string title, string message)
    {
        var dialog = MakeDialog(title, message);
        dialog.CloseButtonText = L.T("OK");
        await ShowAsync(dialog);
    }

    public async Task<bool> ConfirmAsync(string title, string message, string primaryButton, string closeButton)
    {
        var dialog = MakeDialog(title, message);
        dialog.PrimaryButtonText = primaryButton;
        dialog.CloseButtonText = closeButton;
        dialog.DefaultButton = ContentDialogButton.Primary;
        return await ShowAsync(dialog) == ContentDialogResult.Primary;
    }

    public async Task<SaveChangesChoice> AskSaveChangesAsync(string documentName)
    {
        var dialog = MakeDialog(
            string.Format(L.T("Do you want to save the changes made to “{0}”?"), documentName),
            L.T("Your changes will be lost if you don’t save them."));
        dialog.PrimaryButtonText = L.T("Save");
        dialog.SecondaryButtonText = L.T("Don’t Save");
        dialog.CloseButtonText = L.T("Cancel");
        dialog.DefaultButton = ContentDialogButton.Primary;
        return await ShowAsync(dialog) switch
        {
            ContentDialogResult.Primary => SaveChangesChoice.Save,
            ContentDialogResult.Secondary => SaveChangesChoice.DontSave,
            _ => SaveChangesChoice.Cancel
        };
    }

    public async Task<DialogChoice> ChooseAsync(string title, string message, string primaryButton, string secondaryButton, string closeButton)
    {
        var dialog = MakeDialog(title, message);
        dialog.PrimaryButtonText = primaryButton;
        dialog.SecondaryButtonText = secondaryButton;
        dialog.CloseButtonText = closeButton;
        dialog.DefaultButton = ContentDialogButton.Primary;
        return await ShowAsync(dialog) switch
        {
            ContentDialogResult.Primary => DialogChoice.Primary,
            ContentDialogResult.Secondary => DialogChoice.Secondary,
            _ => DialogChoice.Cancel
        };
    }

    /// <summary>Shows a dialog, waiting for any dialog already open — WinUI
    /// allows only one <c>ContentDialog</c> per thread at a time. Every dialog
    /// in the app goes through here (one gate for all windows on the UI thread).
    /// Never call it from inside an open dialog's handler: it would wait for
    /// that dialog to close.</summary>
    public async Task<ContentDialogResult> ShowAsync(ContentDialog dialog)
    {
        dialog.XamlRoot ??= Root;
        await DialogGate.WaitAsync();
        try
        {
            return await dialog.ShowAsync();
        }
        finally
        {
            DialogGate.Release();
        }
    }

    private static readonly SemaphoreSlim DialogGate = new(1, 1);

    /// <summary>Whether any ContentDialog is showing (or queued behind one).</summary>
    public static bool IsDialogOpen => DialogGate.CurrentCount == 0;

    private ContentDialog MakeDialog(string title, string message) => new()
    {
        Title = title,
        Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
        XamlRoot = Root,
        RequestedTheme = ElementTheme.Dark
    };

    private static void AddFilters(IList<string> target, IReadOnlyList<FileTypeFilter> filters)
    {
        var extensions = filters.SelectMany(filter => filter.Extensions).Distinct().ToList();
        if (extensions.Count == 0)
        {
            target.Add("*");
            return;
        }

        foreach (var extension in extensions)
        {
            target.Add(extension);
        }
    }
}
