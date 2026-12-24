namespace OnlyCue.App.ViewModels.Document;

/// <summary>Lyric-mode tap-along: the hidden T shortcut stamps the next queued
/// line at the playhead (macOS <c>DocumentView.stampLyricAtPlayhead</c>).</summary>
public sealed partial class DocumentViewModel
{
    public void StampLyricAtPlayhead()
    {
        if (!EditorMode.LyricsEditable() || !HasActiveItem)
        {
            return;
        }

        Lyrics.StampAt(Engine.CurrentTime);
    }
}
