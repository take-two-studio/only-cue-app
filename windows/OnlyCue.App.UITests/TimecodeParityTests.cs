using FlaUI.Core.AutomationElements;
using FlaUI.Core.WindowsAPI;
using OnlyCue.Core;
using OnlyCue.Core.Document;
using OnlyCue.Core.Ltc;

namespace OnlyCue.App.UITests;

/// <summary>
/// macOS 0.32.0 timecode behaviour against the real app (spec P2–P8, P12):
/// a clip with LTC striped on its right channel is detected, tagged and
/// remembered; the FILE readout follows it; Edit Media shows the LTC section.
/// </summary>
[Collection("ui")]
public sealed class TimecodeParityTests
{
    /// <summary>A 30 s stereo WAV: a swelling tone on the left, LTC from
    /// 01:00:00:00 at 30 fps on the right — and a document pointing at it.</summary>
    private static string MakeStripedDocument(string workDir)
    {
        const int rate = 48000;
        const double seconds = 30;
        var count = (int)(rate * seconds);
        var ltc = new LtcFrameStream(Timecode.FromFrameCount(30 * 3600, SmpteFramerate.Fps30), rate).Samples((int)(seconds * 30) + 1);
        var wav = Path.Combine(workDir, "striped.wav");
        using (var writer = new BinaryWriter(File.Create(wav)))
        {
            var data = count * 4;
            writer.Write("RIFF"u8); writer.Write(36 + data); writer.Write("WAVE"u8); writer.Write("fmt "u8); writer.Write(16);
            writer.Write((short)1); writer.Write((short)2); writer.Write(rate); writer.Write(rate * 4); writer.Write((short)4); writer.Write((short)16);
            writer.Write("data"u8); writer.Write(data);
            for (var i = 0; i < count; i++)
            {
                var t = i / (double)rate;
                writer.Write((short)(0.6 * (0.5 + 0.5 * Math.Sin(2 * Math.PI * t / 10)) * Math.Sin(2 * Math.PI * 220 * t) * 32000));
                writer.Write((short)(ltc[i] * 32000));
            }
        }

        var document = CueListDocument.CreateNew();
        var item = new MediaItem
        {
            Id = Guid.NewGuid(),
            Media = new MediaReference { DisplayName = "striped.wav", Kind = MediaKind.Audio, Duration = seconds, BookmarkData = WindowsMediaPath.Encode(wav) }
        };
        item.Cues.Add(new Cue { Id = Guid.NewGuid(), TypeId = document.Model.CuePointTypes[0].Id, CueNumber = 1, Time = 5, FadeTime = FadeTime.Symmetric(2) });
        document.Model.Items.Add(item);
        document.Model.Items.Add(new MediaItem { Id = Guid.NewGuid(), Media = new MediaReference { DisplayName = "next.wav", Duration = 10 } });
        document.Model.ActiveItemId = item.Id;
        var path = Path.Combine(workDir, "Striped.cuelist");
        File.WriteAllBytes(path, CueListDocument.EncodeModel(document.Model));
        return path;
    }

    private static string WorkDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "onlycue-ui-ltc-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        return dir;
    }

    [UiFact]
    public void StripedClip_IsDetectedTaggedAndRemembered()
    {
        var path = MakeStripedDocument(WorkDir());
        using var app = AppSession.Launch(path);

        Assert.True(app.WaitUntil(() => app.TryFind("ltcDetectedBadge", TimeSpan.FromSeconds(1)) is not null, TimeSpan.FromSeconds(20)));
        Assert.NotNull(app.Find("itemRowLTC"));

        // Remembered in the document: saving writes the track (#754).
        app.Find("audioWaveform").Click();
        app.Press(VirtualKeyShort.KEY_M);
        app.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_S);
        Assert.True(app.WaitUntil(() =>
        {
            var model = CueListDocument.DecodeModel(File.ReadAllBytes(path));
            return model.Items[0].RememberedLtc?.LtcChannel == 1;
        }));
    }

    [UiFact]
    public void FileReadout_ShowsTheStripedTimecode()
    {
        using var app = AppSession.Launch(MakeStripedDocument(WorkDir()));
        Assert.True(app.WaitUntil(() => app.TryFind("ltcDetectedBadge", TimeSpan.FromSeconds(1)) is not null, TimeSpan.FromSeconds(20)));

        app.Find("audioWaveform").Click(); // seeks to the middle of the clip

        // The striped timecode is the playback position plus one hour.
        Assert.True(app.WaitUntil(() =>
        {
            var file = app.Find("smpteTimecode").Name;
            var position = app.Find("currentTimeReadout").Name;
            return file.StartsWith("01:", StringComparison.Ordinal) && file[3..8] == position[3..8];
        }));
    }

    [UiFact]
    public void Transport_HasSongButtons_AndEditMediaHasTheLtcSection()
    {
        using var app = AppSession.Launch(MakeStripedDocument(WorkDir()));
        Assert.True(app.WaitUntil(() => app.TryFind("ltcDetectedBadge", TimeSpan.FromSeconds(1)) is not null, TimeSpan.FromSeconds(20)));

        Assert.True(app.Find("stepNextSongButton").IsEnabled);
        Assert.False(app.Find("stepPrevSongButton").IsEnabled);

        var row = app.FindAllByIdPrefix("mediaRow-")[0];
        var bounds = row.BoundingRectangle;
        FlaUI.Core.Input.Mouse.DoubleClick(new System.Drawing.Point(bounds.Left + 40, bounds.Top + bounds.Height / 2));
        Assert.NotNull(app.FindAnywhere("mediaEditLTCChannelPicker"));
        Assert.Contains("01:00:00", app.FindAnywhere("mediaEditLTCStatus").Name);
        Assert.NotNull(app.FindAnywhere("mediaEditLTCRedetect"));
        app.Press(VirtualKeyShort.ESCAPE);
    }
}
