using OnlyCue.Core.AppModel.Keyboard;
using OnlyCue.Core.Midi;
using OnlyCue.Core.Settings;

namespace OnlyCue.Core.Tests.ShowControl.Midi;

/// <summary>
/// Pins the dispatch half of Swift <c>MIDIInputHost</c> (a SwiftUI modifier with no
/// XCTest of its own): learn interception, press-edge gating for discrete actions,
/// per-control frame-cadence coalescing with a trailing re-fire for continuous ones,
/// and the monitor tail the hardware edge feeds.
/// </summary>
public sealed class MidiInputRouterTests
{
    private sealed class FakeScheduler
    {
        public sealed class Entry(double delay, Action work) : IDisposable
        {
            public double Delay { get; } = delay;

            public Action Work { get; } = work;

            public bool Cancelled { get; private set; }

            public void Dispose() => Cancelled = true;
        }

        public List<Entry> Pending { get; } = [];

        public IDisposable Schedule(TimeSpan delay, Action work)
        {
            var entry = new Entry(delay.TotalSeconds, work);
            Pending.Add(entry);
            return entry;
        }

        public void RunLive()
        {
            var due = Pending.ToList();
            Pending.Clear();
            foreach (var entry in due)
            {
                if (!entry.Cancelled)
                {
                    entry.Work();
                }
            }
        }
    }

    private readonly InMemorySettingsStore _defaults = new();
    private readonly MidiMapStore _store;
    private readonly MidiLearnSession _learn = new();
    private readonly FakeScheduler _scheduler = new();
    private readonly List<MidiEffect> _effects = [];
    private double _now = 1000;
    private readonly MidiInputRouter _router;

    private static readonly MidiControlId Cc45 = new(1, MidiControlKind.Cc, 45);
    private static readonly MidiControlId Cc46 = new(1, MidiControlKind.Cc, 46);

    public MidiInputRouterTests()
    {
        _store = new MidiMapStore(_defaults);
        _router = new MidiInputRouter(
            _store,
            _learn,
            snapshot: () => new MidiEngineSnapshot(CurrentTime: 0, Duration: 127, RateLower: 0.5f, RateUpper: 2f),
            apply: _effects.Add,
            now: () => _now,
            schedule: _scheduler.Schedule);
    }

    [Fact]
    public void UnboundMessage_DoesNothing()
    {
        _router.Receive(MidiMessage.ControlChange(1, 45, 127));
        Assert.Empty(_effects);
    }

    [Fact]
    public void Discrete_FiresOnPress_NotOnRelease()
    {
        _store.Learn(Cc45, MidiAction.Discrete(KeymapAction.PlayPause));

        _router.Receive(MidiMessage.ControlChange(1, 45, 127));
        _router.Receive(MidiMessage.ControlChange(1, 45, 0));
        _router.Receive(MidiMessage.ControlChange(1, 45, 127));

        Assert.Equal(
            [new MidiEffect.Keymap(KeymapAction.PlayPause), new MidiEffect.Keymap(KeymapAction.PlayPause)],
            _effects);
    }

    [Fact]
    public void Discrete_CcStayingHigh_DoesNotRefire()
    {
        _store.Learn(Cc45, MidiAction.Discrete(KeymapAction.Go));
        _router.Receive(MidiMessage.ControlChange(1, 45, 127));
        _router.Receive(MidiMessage.ControlChange(1, 45, 100));
        Assert.Single(_effects);
    }

    [Fact]
    public void Learn_InterceptsAndBinds_WithoutFiringThePreviousBinding()
    {
        _store.Learn(Cc45, MidiAction.Discrete(KeymapAction.PlayPause));
        _learn.Begin(MidiAction.Discrete(KeymapAction.Stop));

        _router.Receive(MidiMessage.ControlChange(1, 45, 127));

        Assert.Empty(_effects);
        Assert.False(_learn.IsActive);
        Assert.Equal(MidiAction.Discrete(KeymapAction.Stop), _store.Map.ActionFor(Cc45));
        // The learn press was remembered, so a still-high follow-up is not a new press.
        _router.Receive(MidiMessage.ControlChange(1, 45, 120));
        Assert.Empty(_effects);
    }

    [Fact]
    public void Continuous_FirstMoveAppliesImmediately()
    {
        _store.Learn(Cc45, MidiAction.Continuous(ContinuousTarget.Scrub));
        _router.Receive(MidiMessage.ControlChange(1, 45, 64));
        Assert.Equal([new MidiEffect.Seek(64)], _effects);
    }

    [Fact]
    public void Continuous_SweepIsCoalesced_AndTheRestingValueLands()
    {
        _store.Learn(Cc45, MidiAction.Continuous(ContinuousTarget.Scrub));

        _router.Receive(MidiMessage.ControlChange(1, 45, 10));
        _now += 0.002;
        _router.Receive(MidiMessage.ControlChange(1, 45, 20));
        _now += 0.002;
        _router.Receive(MidiMessage.ControlChange(1, 45, 30));

        Assert.Equal([new MidiEffect.Seek(10)], _effects);
        // Only the newest trailing fire is live; it waits out the rest of the frame.
        var live = _scheduler.Pending.Where(entry => !entry.Cancelled).ToList();
        Assert.Single(live);
        Assert.Equal(MidiDispatchGate.ContinuousInterval - 0.004, live[0].Delay, 6);

        _now += 0.02;
        _scheduler.RunLive();
        Assert.Equal([new MidiEffect.Seek(10), new MidiEffect.Seek(30)], _effects);
    }

    [Fact]
    public void Continuous_TrailingFireStampsTheClock()
    {
        _store.Learn(Cc45, MidiAction.Continuous(ContinuousTarget.Scrub));
        _router.Receive(MidiMessage.ControlChange(1, 45, 10));
        _now += 0.002;
        _router.Receive(MidiMessage.ControlChange(1, 45, 20));
        _now += 0.02;
        _scheduler.RunLive();      // trailing fire at _now

        _now += 0.002;              // well inside the trailing fire's frame
        _router.Receive(MidiMessage.ControlChange(1, 45, 30));
        Assert.Equal(2, _effects.Count);
    }

    [Fact]
    public void Continuous_TwoFadersDoNotCancelEachOther()
    {
        _store.Learn(Cc45, MidiAction.Continuous(ContinuousTarget.Scrub));
        _store.Learn(Cc46, MidiAction.Continuous(ContinuousTarget.LtcLevel));

        _router.Receive(MidiMessage.ControlChange(1, 45, 10));
        _router.Receive(MidiMessage.ControlChange(1, 46, 127));
        _now += 0.002;
        _router.Receive(MidiMessage.ControlChange(1, 45, 20));
        _router.Receive(MidiMessage.ControlChange(1, 46, 0));

        Assert.Equal(2, _scheduler.Pending.Count(entry => !entry.Cancelled));
        _now += 0.02;
        _scheduler.RunLive();
        Assert.Contains(new MidiEffect.Seek(20), _effects);
        Assert.Contains(new MidiEffect.SetLtcLevel(0), _effects);
    }

    [Fact]
    public void RawBytes_AreParsed_LoggedToTheMonitor_AndDispatched()
    {
        _store.Learn(Cc45, MidiAction.Discrete(KeymapAction.Go));

        _router.Receive([0xB0, 45, 127]);
        _router.Receive([0xE0, 0, 64]);    // pitch bend: ignored, not logged

        Assert.Equal([new MidiEffect.Keymap(KeymapAction.Go)], _effects);
        Assert.Equal(["CC    ch1  #45  127"], _router.Monitor.RecentMessages);
    }

    [Fact]
    public void Stop_CancelsPendingTrailingFires()
    {
        _store.Learn(Cc45, MidiAction.Continuous(ContinuousTarget.Scrub));
        _router.Receive(MidiMessage.ControlChange(1, 45, 10));
        _now += 0.002;
        _router.Receive(MidiMessage.ControlChange(1, 45, 20));

        _router.Stop();
        _scheduler.RunLive();

        Assert.Single(_effects);
    }
}
