using System.Diagnostics;
using OnlyCue.Core;
using OnlyCue.Core.Midi;
using OnlyCue.Core.Midi.Ports;
using OnlyCue.Platform.Windows.Midi;

namespace OnlyCue.Platform.Windows.Tests.Midi;

/// <summary>winmm short-message packing — the bytes ↔ <c>DWORD</c> step every
/// quarter-frame and every received note / CC goes through.</summary>
public sealed class MidiShortMessageTests
{
    [Fact]
    public void Pack_PutsStatusInTheLowByte()
    {
        Assert.Equal(0x0000_23F1, MidiShortMessage.Pack([0xF1, 0x23]));
        Assert.Equal(0x0064_3C90, MidiShortMessage.Pack([0x90, 0x3C, 0x64]));
    }

    [Fact]
    public void Unpack_UsesTheStatusByteToKnowTheLength()
    {
        Assert.Equal([0x90, 0x3C, 0x64], MidiShortMessage.Unpack(0x0064_3C90));
        Assert.Equal([0xC0, 0x05], MidiShortMessage.Unpack(0x0000_05C0));
        Assert.Equal([0xF1, 0x23], MidiShortMessage.Unpack(0x0000_23F1));
        Assert.Equal([0xF8], MidiShortMessage.Unpack(0x0000_00F8));
        Assert.Equal([0xB1, 0x2D, 0x7F], MidiShortMessage.Unpack(0x007F_2DB1));
    }

    [Fact]
    public void IsSysEx_RecognisesAFullFrame()
    {
        var fullFrame = MtcFrame.FullFrameBytes(Timecode.Create(1, 0, 0, 0, SmpteFramerate.Fps25)!.Value);
        Assert.True(MidiShortMessage.IsSysEx(fullFrame));
        Assert.False(MidiShortMessage.IsSysEx([0xF1, 0x00]));
    }

    [Fact]
    public void Pack_RejectsLongMessages() =>
        Assert.Throws<ArgumentException>(() => MidiShortMessage.Pack([0xF0, 0x7F, 0x7F, 0x01]));
}

/// <summary>The timed dispatcher that stands in for CoreMIDI's scheduler: winmm sends
/// immediately, so future-stamped quarter-frames wait on a high-resolution thread.</summary>
public sealed class ScheduledMidiDispatcherTests
{
    [Fact]
    public void ImmediateMessages_AreDeliveredOnTheCallersThread()
    {
        var delivered = new List<byte[]>();
        using var dispatcher = new ScheduledMidiDispatcher(delivered.Add, TimeProvider.System);

        dispatcher.Enqueue([0xF1, 0x00], 0);

        Assert.Single(delivered);
    }

    [Fact]
    public void FutureMessages_ArriveInOrder_NoEarlierThanDue()
    {
        var arrivals = new List<(long At, byte Piece)>();
        var done = new ManualResetEventSlim();
        using var dispatcher = new ScheduledMidiDispatcher(
            bytes =>
            {
                lock (arrivals)
                {
                    arrivals.Add((Stopwatch.GetTimestamp(), bytes[1]));
                    if (arrivals.Count == 5)
                    {
                        done.Set();
                    }
                }
            },
            TimeProvider.System);
        var now = (ulong)Stopwatch.GetTimestamp();
        var step = (ulong)(Stopwatch.Frequency / 100); // 10 ms

        for (byte piece = 4; piece >= 1; piece--)
        {
            dispatcher.Enqueue([0xF1, piece], now + (step * piece));
        }

        dispatcher.Enqueue([0xF1, 5], now + (step * 5));

        Assert.True(done.Wait(TimeSpan.FromSeconds(2)));
        Assert.Equal([1, 2, 3, 4, 5], arrivals.Select(a => a.Piece));
        for (var i = 0; i < arrivals.Count; i++)
        {
            Assert.True((ulong)arrivals[i].At >= now + (step * (ulong)(i + 1)) - (ulong)(Stopwatch.Frequency / 1000));
        }
    }

    [Fact]
    public void Flush_DropsWhatIsStillPending()
    {
        var delivered = 0;
        using var dispatcher = new ScheduledMidiDispatcher(_ => Interlocked.Increment(ref delivered), TimeProvider.System);
        var later = (ulong)Stopwatch.GetTimestamp() + (ulong)(Stopwatch.Frequency / 5);

        dispatcher.Enqueue([0xF1, 0x00], later);
        dispatcher.Flush();
        Thread.Sleep(300);

        Assert.Equal(0, delivered);
    }
}

/// <summary>The winmm catalog — shape only without hardware; opening a real port is
/// gated on a device being present.</summary>
public sealed class WinmmMidiPortCatalogTests
{
    private readonly WinmmMidiPortCatalog _catalog = new(pollInterval: null);

    [Fact]
    public void Endpoints_HaveUniqueIdsAndNames()
    {
        foreach (var list in new[] { _catalog.Destinations(), _catalog.Sources() })
        {
            Assert.All(list, e => Assert.False(string.IsNullOrEmpty(e.Name)));
            Assert.Equal(list.Count, list.Select(e => e.Uid).Distinct().Count());
        }
    }

    [Fact]
    public void Uids_AreNameAndOrdinal() =>
        Assert.Equal(["A#0", "B#0", "A#1"], WinmmMidiPortCatalog.MakeUids(["A", "B", "A"]));

    [Fact]
    public void Open_UnknownUid_IsNull()
    {
        Assert.Null(_catalog.OpenOutput("nope#9"));
        Assert.Null(_catalog.OpenInput("nope#9"));
    }

    [MidiOutputFact]
    public void Open_FirstDestination_SendsAFullFrame()
    {
        var endpoint = _catalog.Destinations()[0];
        using var port = _catalog.OpenOutput(endpoint.Uid);

        Assert.NotNull(port);
        port.Send(MtcFrame.FullFrameBytes(Timecode.Create(1, 0, 0, 0, SmpteFramerate.Fps25)!.Value), 0);
        port.Send([0xF1, 0x00], 0);
        port.FlushScheduled();
    }

    [MidiInputFact]
    public void Open_FirstSource_Starts()
    {
        using var port = _catalog.OpenInput(_catalog.Sources()[0].Uid);

        Assert.NotNull(port);
        port.Start();
    }

    [Fact]
    public void MtcOutput_OverTheWinmmCatalog_ReportsAMissingDestination()
    {
        using var output = new MtcOutput(_catalog);

        output.Start(Timecode.Create(1, 0, 0, 0, SmpteFramerate.Fps25)!.Value, "nope#9");

        Assert.False(output.IsRunning);
        Assert.Equal("The selected MIDI destination is unavailable.", output.LastError);
    }
}
