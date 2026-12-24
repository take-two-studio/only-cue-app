using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using OnlyCue.App.ViewModels.Localization;
using OnlyCue.Core.Commands;
using OnlyCue.Core.Document;
using OnlyCue.Core.Export;
using OnlyCue.Core.Presentation;

namespace OnlyCue.App.ViewModels.Document;

/// <summary>A lyric line row in the Lyrics inspector.</summary>
public sealed record LyricLineRow(Guid Id, string Text, double? Time, string TimeText, bool IsCursor);

/// <summary>The Lyrics inspector (<c>LyricsInspectorPane</c>) shown in Lyric
/// mode: paste, the unplaced queue with its cursor, the placed list, and the
/// offset.</summary>
public sealed partial class LyricsViewModel : ObservableObject
{
    private readonly DocumentViewModel _owner;

    public LyricsViewModel(DocumentViewModel owner)
    {
        _owner = owner;
    }

    public LyricsAuthoringCursor Cursor { get; } = new();

    public ObservableCollection<LyricLineRow> Unplaced { get; } = [];

    public ObservableCollection<LyricLineRow> Placed { get; } = [];

    [ObservableProperty]
    private string _lineCountText = string.Empty;

    [ObservableProperty]
    private double _offsetSeconds;

    public bool HasItem => _owner.ActiveItem is not null;

    public void Refresh()
    {
        var item = _owner.ActiveItem;
        Unplaced.Clear();
        Placed.Clear();
        if (item is null)
        {
            LineCountText = string.Empty;
            OffsetSeconds = 0;
            OnPropertyChanged(nameof(HasItem));
            return;
        }

        var unplaced = item.Lyrics.UnplacedLines();
        var cursor = Cursor.ResolvedCursorId(unplaced);
        foreach (var line in unplaced)
        {
            Unplaced.Add(new LyricLineRow(line.Id, line.Text, null, string.Empty, line.Id == cursor));
        }

        foreach (var line in item.Lyrics.PlacedLines().OrderBy(line => line.Time))
        {
            Placed.Add(new LyricLineRow(line.Id, line.Text, line.Time, LyricsTimeFormat.ClockString(line.Time ?? 0), false));
        }

        LineCountText = L.T(LyricsInspectorHeader.LineCountText(item.Lyrics.Lines.Count));
        OffsetSeconds = item.Lyrics.OffsetSeconds;
        OnPropertyChanged(nameof(HasItem));
    }

    public void Paste(string text)
    {
        if (_owner.ActiveItem is { } item && !string.IsNullOrWhiteSpace(text))
        {
            CueCommands.PasteLyrics(text, item.Id, _owner.Document, _owner.Undo);
        }
    }

    /// <summary>Places the cursor line at <paramref name="mediaTime"/> and
    /// advances the cursor to the next unplaced line.</summary>
    public void StampAt(double mediaTime)
    {
        if (_owner.ActiveItem is not { } item)
        {
            return;
        }

        var target = Cursor.ResolvedCursorId(item.Lyrics.UnplacedLines());
        if (target is not { } id)
        {
            return;
        }

        CueCommands.PlaceLyricLine(id, mediaTime, item.Id, _owner.Document, _owner.Undo);
        Cursor.Advance(id, _owner.ActiveItem?.Lyrics.UnplacedLines() ?? []);
        Refresh();
    }

    public void SelectCursor(Guid id)
    {
        Cursor.Select(id);
        Refresh();
    }

    public void Unplace(Guid id)
    {
        if (_owner.ActiveItem is { } item)
        {
            CueCommands.UnplaceLyricLine(id, item.Id, _owner.Document, _owner.Undo);
        }
    }

    public void Delete(Guid id)
    {
        if (_owner.ActiveItem is { } item)
        {
            CueCommands.DeleteLyricLine(id, item.Id, _owner.Document, _owner.Undo);
        }
    }

    public void CommitText(Guid id, string text)
    {
        if (_owner.ActiveItem is not { } item)
        {
            return;
        }

        var lines = item.Lyrics.Lines.Select(line => line.Id == id
            ? new LyricLine { Id = line.Id, Time = line.Time, Text = text }
            : new LyricLine { Id = line.Id, Time = line.Time, Text = line.Text }).ToList();
        if (lines.Zip(item.Lyrics.Lines).All(pair => pair.First.Text == pair.Second.Text))
        {
            return;
        }

        CueCommands.SetLyricLines(lines, item.Id, _owner.Document, _owner.Undo);
    }

    public void SetOffset(double seconds)
    {
        if (_owner.ActiveItem is { } item)
        {
            CueCommands.SetLyricsOffset(seconds, item.Id, _owner.Document, _owner.Undo);
        }
    }

    /// <summary>Moves a placed line from a lane drag (Lyric mode).</summary>
    public void Retime(Guid id, double mediaTime)
    {
        if (_owner.ActiveItem is { } item)
        {
            CueCommands.PlaceLyricLine(id, mediaTime, item.Id, _owner.Document, _owner.Undo);
        }
    }
}
