using OnlyCue.Core.Ltc;
using OnlyCue.Core.Settings;

namespace OnlyCue.Core.Tests.Ltc;

/// <summary>Ported from <c>OnlyCueTests/LTCRoutingSettingsTests.swift</c>.</summary>
public sealed class LtcRoutingSettingsTests
{
    private static LtcRoutingSettings Make(ChannelRole[] roles, string? uid = null, bool enabled = false) =>
        new(enabled, uid, roles);

    [Fact]
    public void Default_IsEmptyAndFollowsSystemOutput()
    {
        var settings = LtcRoutingSettings.Default;
        Assert.Null(settings.DeviceUid);
        Assert.Empty(settings.ChannelRoles);
        Assert.Empty(settings.LtcChannels);
        Assert.False(settings.IsComplete);
    }

    [Fact]
    public void RoleForChannel_OutOfRange_IsSilent()
    {
        var settings = Make([ChannelRole.Ltc, ChannelRole.TrackLeft]);
        Assert.Equal(ChannelRole.Ltc, settings.RoleForChannel(0));
        Assert.Equal(ChannelRole.TrackLeft, settings.RoleForChannel(1));
        Assert.Equal(ChannelRole.Silent, settings.RoleForChannel(2));
        Assert.Equal(ChannelRole.Silent, settings.RoleForChannel(-1));
    }

    [Fact]
    public void DefaultRoles_Layout()
    {
        Assert.Equal([ChannelRole.Ltc, ChannelRole.TrackLeft, ChannelRole.TrackRight, ChannelRole.Silent], LtcRoutingSettings.DefaultRoles(4));
        Assert.Equal([ChannelRole.Ltc, ChannelRole.TrackLeft], LtcRoutingSettings.DefaultRoles(2));
        Assert.Equal([ChannelRole.Ltc], LtcRoutingSettings.DefaultRoles(1));
        Assert.Empty(LtcRoutingSettings.DefaultRoles(0));
        Assert.Empty(LtcRoutingSettings.DefaultRoles(-3));
    }

    [Fact]
    public void Assigning_SameRole_ToSecondChannel_KeepsBoth()
    {
        var fanned = Make([ChannelRole.Ltc, ChannelRole.TrackLeft, ChannelRole.TrackRight, ChannelRole.Silent]).Assigning(ChannelRole.Ltc, 3);
        Assert.Equal([ChannelRole.Ltc, ChannelRole.TrackLeft, ChannelRole.TrackRight, ChannelRole.Ltc], fanned.ChannelRoles);
        Assert.Equal([0, 3], fanned.LtcChannels);
    }

    [Fact]
    public void Assigning_Silent_DoesNotClearOtherSilents() =>
        Assert.Equal(
            [ChannelRole.Silent, ChannelRole.Silent, ChannelRole.Silent],
            Make([ChannelRole.Silent, ChannelRole.Silent, ChannelRole.Ltc]).Assigning(ChannelRole.Silent, 2).ChannelRoles);

    [Fact]
    public void Assigning_OutOfRangeChannel_IsNoOp()
    {
        var settings = Make([ChannelRole.Ltc]);
        Assert.Equal(settings, settings.Assigning(ChannelRole.TrackLeft, 5));
    }

    [Fact]
    public void Resized_PadsWithSilentAndTruncates()
    {
        var settings = Make([ChannelRole.Ltc, ChannelRole.TrackLeft], "uid");
        Assert.Equal([ChannelRole.Ltc, ChannelRole.TrackLeft, ChannelRole.Silent, ChannelRole.Silent], settings.Resized(4).ChannelRoles);
        Assert.Equal([ChannelRole.Ltc], settings.Resized(1).ChannelRoles);
        Assert.Empty(settings.Resized(0).ChannelRoles);
        Assert.Empty(settings.Resized(-2).ChannelRoles);
        Assert.Equal("uid", settings.Resized(2).DeviceUid);
    }

    [Fact]
    public void WithDefaultRoles_ReplacesLayout_KeepsDevice()
    {
        var defaulted = Make([ChannelRole.Silent, ChannelRole.Silent], "uid").WithDefaultRoles(3);
        Assert.Equal([ChannelRole.Ltc, ChannelRole.TrackLeft, ChannelRole.TrackRight], defaulted.ChannelRoles);
        Assert.Equal("uid", defaulted.DeviceUid);
    }

    [Fact]
    public void SelectingDevice_KeepsChannelRoles()
    {
        var updated = Make([ChannelRole.Ltc, ChannelRole.TrackLeft]).SelectingDevice("abc");
        Assert.Equal("abc", updated.DeviceUid);
        Assert.Equal([ChannelRole.Ltc, ChannelRole.TrackLeft], updated.ChannelRoles);
    }

    [Fact]
    public void Default_IsDisabled() => Assert.False(LtcRoutingSettings.Default.IsEnabled);

    [Fact]
    public void IsComplete_RequiresEnabledAndLtcChannel()
    {
        Assert.False(Make([ChannelRole.Ltc, ChannelRole.TrackLeft], enabled: false).IsComplete);
        Assert.False(Make([ChannelRole.Silent, ChannelRole.TrackLeft], enabled: true).IsComplete);
        Assert.True(Make([ChannelRole.Ltc, ChannelRole.TrackLeft], enabled: true).IsComplete);
    }

    [Fact]
    public void SettingEnabled_TogglesOutput_KeepsRouting()
    {
        var enabled = Make([ChannelRole.Ltc, ChannelRole.TrackLeft], "uid").SettingEnabled(true);
        Assert.True(enabled.IsEnabled);
        Assert.Equal("uid", enabled.DeviceUid);
        Assert.Equal([ChannelRole.Ltc, ChannelRole.TrackLeft], enabled.ChannelRoles);
        Assert.False(enabled.SettingEnabled(false).IsEnabled);
    }

    [Fact]
    public void TrackChannels()
    {
        var none = Make([ChannelRole.Ltc, ChannelRole.Silent]);
        Assert.Empty(none.TrackLeftChannels);
        Assert.Empty(none.TrackRightChannels);
        Assert.False(none.HasTrackChannels);

        var both = Make([ChannelRole.Ltc, ChannelRole.TrackLeft, ChannelRole.TrackRight]);
        Assert.Equal([1], both.TrackLeftChannels);
        Assert.Equal([2], both.TrackRightChannels);
        Assert.True(both.HasTrackChannels);

        var onlyRight = Make([ChannelRole.Ltc, ChannelRole.Silent, ChannelRole.TrackRight]);
        Assert.Empty(onlyRight.TrackLeftChannels);
        Assert.Equal([2], onlyRight.TrackRightChannels);
        Assert.True(onlyRight.HasTrackChannels);
    }

    [Fact]
    public void MultipleChannels_PerRole()
    {
        var settings = Make([ChannelRole.Ltc, ChannelRole.TrackLeft, ChannelRole.Ltc, ChannelRole.TrackLeft]);
        Assert.Equal([0, 2], settings.LtcChannels);
        Assert.Equal([1, 3], settings.TrackLeftChannels);
        Assert.Empty(settings.ChannelsFor(ChannelRole.TrackRight));
    }

    [Fact]
    public void Transforms_CarryIsEnabled()
    {
        var settings = Make([ChannelRole.Ltc, ChannelRole.TrackLeft, ChannelRole.Silent], "uid", enabled: true);
        Assert.True(settings.Assigning(ChannelRole.TrackRight, 2).IsEnabled);
        Assert.True(settings.SelectingDevice("other").IsEnabled);
        Assert.True(settings.Resized(5).IsEnabled);
        Assert.True(settings.WithDefaultRoles(3).IsEnabled);
    }

    [Fact]
    public void Codable_MissingIsEnabledKey_DecodesAsDisabled()
    {
        var decoded = LtcRoutingSettings.FromJson("""{"channelRoles":["ltc","trackLeft"]}""");
        Assert.False(decoded.IsEnabled);
        Assert.Equal([ChannelRole.Ltc, ChannelRole.TrackLeft], decoded.ChannelRoles);
        Assert.Null(decoded.DeviceUid);
    }

    [Fact]
    public void CodableRoundTrip()
    {
        var original = Make([ChannelRole.Ltc, ChannelRole.TrackLeft, ChannelRole.TrackRight, ChannelRole.Silent], "Built-in Output", enabled: true);
        Assert.Equal(original, LtcRoutingSettings.FromJson(original.ToJson()));
    }

    /// <summary>The JSON keys and role spellings are the Swift ones.</summary>
    [Fact]
    public void Json_UsesTheSwiftKeys()
    {
        var json = Make([ChannelRole.Ltc, ChannelRole.TrackRight], "uid-1", enabled: true).ToJson();
        Assert.Contains("\"isEnabled\":true", json, StringComparison.Ordinal);
        Assert.Contains("\"deviceUID\":\"uid-1\"", json, StringComparison.Ordinal);
        Assert.Contains("\"channelRoles\":[\"ltc\",\"trackRight\"]", json, StringComparison.Ordinal);
        Assert.Contains("\"amplitude\":0.9", json, StringComparison.Ordinal);
    }

    [Fact]
    public void ChannelRole_DisplayNames()
    {
        Assert.Equal("Silent", ChannelRole.Silent.DisplayName());
        Assert.Equal("LTC", ChannelRole.Ltc.DisplayName());
        Assert.Equal("Track L", ChannelRole.TrackLeft.DisplayName());
        Assert.Equal("Track R", ChannelRole.TrackRight.DisplayName());
    }
}

/// <summary>Ported from <c>OnlyCueTests/LTCRoutingSettingsAmplitudeTests.swift</c>.</summary>
public sealed class LtcRoutingSettingsAmplitudeTests
{
    private static LtcRoutingSettings Base() => new(false, null, []);

    [Fact]
    public void DefaultAmplitude_IsPointNine() => Assert.Equal(0.9f, LtcRoutingSettings.DefaultAmplitude);

    [Fact]
    public void SettingAmplitude_ClampsBelowZero() => Assert.Equal(0f, Base().SettingAmplitude(-0.5f).Amplitude);

    [Fact]
    public void SettingAmplitude_ClampsAboveOne() => Assert.Equal(1f, Base().SettingAmplitude(1.5f).Amplitude);

    [Fact]
    public void SettingAmplitude_InRangePassesThrough() => Assert.Equal(0.6f, Base().SettingAmplitude(0.6f).Amplitude, 1e-6f);

    [Fact]
    public void Codable_RoundTripsAmplitude() =>
        Assert.Equal(0.55f, LtcRoutingSettings.FromJson(Base().SettingAmplitude(0.55f).ToJson()).Amplitude, 1e-6f);

    [Fact]
    public void Decode_MissingAmplitude_UsesDefault() =>
        Assert.Equal(LtcRoutingSettings.DefaultAmplitude, LtcRoutingSettings.FromJson("""{"isEnabled":true,"channelRoles":["ltc"]}""").Amplitude);

    [Fact]
    public void Decode_OutOfRangeAmplitude_Clamps() =>
        Assert.Equal(1f, LtcRoutingSettings.FromJson("""{"isEnabled":true,"channelRoles":["ltc"],"amplitude":2.0}""").Amplitude);
}

/// <summary>Ported from <c>OnlyCueTests/LTCRoutingStoreTests.swift</c>, against the
/// in-memory settings store.</summary>
public sealed class LtcRoutingStoreTests
{
    private readonly InMemorySettingsStore _defaults = new();

    [Fact]
    public void StorageKey_IsTheSwiftOne() => Assert.Equal("ltcRouting.v1", LtcRoutingStore.StorageKey);

    [Fact]
    public void FreshStore_WithNoStoredData_IsDefault() =>
        Assert.Equal(LtcRoutingSettings.Default, new LtcRoutingStore(_defaults).Settings);

    [Fact]
    public void Update_PersistsAndSurvivesReload()
    {
        var store = new LtcRoutingStore(_defaults);
        var updated = new LtcRoutingSettings(false, "uid-1", [ChannelRole.Ltc, ChannelRole.TrackLeft, ChannelRole.TrackRight, ChannelRole.Silent]);
        store.Update(updated);

        Assert.Equal(updated, new LtcRoutingStore(_defaults).Settings);
        store.Reload();
        Assert.Equal(updated, store.Settings);
    }

    [Fact]
    public void Update_ToEqualValue_IsNoOp()
    {
        var store = new LtcRoutingStore(_defaults);
        var changes = 0;
        store.SettingsChanged += (_, _) => changes++;

        store.Update(LtcRoutingSettings.Default);

        Assert.False(_defaults.Contains(LtcRoutingStore.StorageKey));
        Assert.Equal(0, changes);
    }

    [Fact]
    public void Update_RaisesSettingsChanged()
    {
        var store = new LtcRoutingStore(_defaults);
        LtcRoutingSettings? seen = null;
        store.SettingsChanged += (_, settings) => seen = settings;

        store.Update(LtcRoutingSettings.Default.SettingEnabled(true));

        Assert.True(seen?.IsEnabled);
    }

    [Fact]
    public void ResetToDefault_Persists()
    {
        var store = new LtcRoutingStore(_defaults);
        store.Update(new LtcRoutingSettings(false, "uid", [ChannelRole.Ltc]));
        store.ResetToDefault();
        Assert.Equal(LtcRoutingSettings.Default, new LtcRoutingStore(_defaults).Settings);
    }

    [Fact]
    public void CorruptStoredData_IsReadAsDefault()
    {
        _defaults.SetString(LtcRoutingStore.StorageKey, "garbage");
        Assert.Equal(LtcRoutingSettings.Default, new LtcRoutingStore(_defaults).Settings);
    }

    [Fact]
    public void UiTestSuppression_DoesNotLeakToOtherStores()
    {
        var uiTestStore = new LtcRoutingStore(_defaults);
        uiTestStore.ApplyEphemeralForUiTests(new LtcRoutingSettings(false, "ephemeral", [ChannelRole.Ltc]));

        var realStore = new LtcRoutingStore(_defaults);
        var updated = new LtcRoutingSettings(false, "uid-1", [ChannelRole.Ltc, ChannelRole.TrackLeft]);
        realStore.Update(updated);

        Assert.Equal(updated, new LtcRoutingStore(_defaults).Settings);
    }
}

/// <summary>Ported from <c>OnlyCueTests/MusicOnlyMixerTests.swift</c>.</summary>
public sealed class MusicOnlyMixerTests
{
    [Fact]
    public void Stereo_BothChannelsBecomeMusic_AndLtcIsGone()
    {
        float[] music = [0.1f, 0.2f, -0.3f, 0.4f];
        float[] ltc = [0.9f, -0.9f, 0.9f, -0.9f];

        var output = MusicOnlyMixer.Centered([music, ltc], 1);

        Assert.Equal(2, output.Length);
        Assert.Equal(music, output[0]);
        Assert.Equal(music, output[1]);
        Assert.NotEqual(ltc, output[1]);
    }

    [Fact]
    public void ThreeChannels_LtcInMiddle_EveryChannelIsMeanOfTheTwoMusicChannels()
    {
        float[] musicA = [0.2f, 0.4f, 0.6f, 0.8f];
        float[] ltc = [0.9f, -0.9f, 0.9f, -0.9f];
        float[] musicB = [0.4f, 0.8f, 1.0f, 0.0f];
        var expected = musicA.Zip(musicB, (a, b) => (a + b) / 2).ToArray();

        var output = MusicOnlyMixer.Centered([musicA, ltc, musicB], 1);

        Assert.Equal(3, output.Length);
        Assert.All(output, channel => Assert.Equal(expected, channel));
    }

    [Fact]
    public void Mono_IsPassedThroughUnchanged()
    {
        float[] mono = [0.1f, -0.2f, 0.3f];
        Assert.Equal([mono], MusicOnlyMixer.Centered([mono], 0));
    }

    [Fact]
    public void LtcChannelNegative_IsPassedThroughUnchanged()
    {
        float[] left = [0.1f, 0.2f];
        float[] right = [0.3f, 0.4f];
        Assert.Equal([left, right], MusicOnlyMixer.Centered([left, right], -1));
    }

    [Fact]
    public void LtcChannelOutOfRangeHigh_IsPassedThroughUnchanged()
    {
        float[] left = [0.1f, 0.2f];
        float[] right = [0.3f, 0.4f];
        Assert.Equal([left, right], MusicOnlyMixer.Centered([left, right], 2));
    }
}

/// <summary>Ported from <c>OnlyCueTests/MusicOnlyMixerBufferTests.swift</c>: the
/// in-place transform the Windows sample-provider chain runs on interleaved
/// blocks, plus the planar variant.</summary>
public sealed class MusicOnlyMixerBufferTests
{
    private static float[] Interleave(float[][] channels)
    {
        var frames = channels[0].Length;
        var output = new float[frames * channels.Length];
        for (var frame = 0; frame < frames; frame++)
        {
            for (var channel = 0; channel < channels.Length; channel++)
            {
                output[(frame * channels.Length) + channel] = channels[channel][frame];
            }
        }

        return output;
    }

    private static float[] Channel(float[] interleaved, int channel, int count) =>
        Enumerable.Range(0, interleaved.Length / count).Select(f => interleaved[(f * count) + channel]).ToArray();

    private static void AssertChannel(float[] expected, float[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i], actual[i], 1e-6f);
        }
    }

    [Fact]
    public void InterleavedStereo_BothChannelsBecomeMusic_LtcGone()
    {
        float[] music = [0.1f, 0.2f, -0.3f, 0.4f];
        float[] ltc = [0.9f, -0.9f, 0.9f, -0.9f];
        var buffer = Interleave([music, ltc]);

        MusicOnlyMixer.ApplyInPlace(buffer, 0, buffer.Length, 2, 1);

        AssertChannel(music, Channel(buffer, 0, 2));
        AssertChannel(music, Channel(buffer, 1, 2));
    }

    [Fact]
    public void InterleavedBlock_RespectsOffsetAndCount()
    {
        float[] buffer = [9, 9, 0.2f, 0.8f, 0.4f, 0.6f, 9, 9];

        MusicOnlyMixer.ApplyInPlace(buffer, 2, 4, 2, 1);

        Assert.Equal([9, 9, 0.2f, 0.2f, 0.4f, 0.4f, 9, 9], buffer);
    }

    [Fact]
    public void Planar3ch_LtcInMiddle_AllChannelsAreMeanOfMusic()
    {
        float[] musicL = [0.2f, 0.6f, -0.4f, 1.0f];
        float[] ltc = [0.9f, -0.9f, 0.9f, -0.9f];
        float[] musicR = [0.4f, 0.2f, 0.0f, -0.2f];
        float[][] planar = [[.. musicL], [.. ltc], [.. musicR]];

        MusicOnlyMixer.ApplyInPlace(planar, 1);

        var expected = musicL.Zip(musicR, (a, b) => (a + b) / 2).ToArray();
        Assert.All(planar, channel => AssertChannel(expected, channel));
    }

    [Fact]
    public void SingleChannel_IsUnchanged()
    {
        float[] mono = [0.1f, -0.2f, 0.3f, -0.4f];
        var buffer = (float[])mono.Clone();

        MusicOnlyMixer.ApplyInPlace(buffer, 0, buffer.Length, 1, 0);

        Assert.Equal(mono, buffer);
    }

    [Fact]
    public void OutOfRangeLtcChannel_IsUnchanged()
    {
        float[] left = [0.1f, 0.2f, 0.3f, 0.4f];
        float[] right = [-0.1f, -0.2f, -0.3f, -0.4f];
        var buffer = Interleave([left, right]);

        MusicOnlyMixer.ApplyInPlace(buffer, 0, buffer.Length, 2, 5);

        AssertChannel(left, Channel(buffer, 0, 2));
        AssertChannel(right, Channel(buffer, 1, 2));
    }
}

/// <summary>Ported from <c>OnlyCueTests/ProgramAudioRingBufferTests.swift</c>.</summary>
public sealed class ProgramAudioRingBufferTests
{
    [Fact]
    public void PushThenDrain_ReturnsFramesInOrder()
    {
        var ring = new ProgramAudioRingBuffer(8);
        ring.Push([1, 10, 2, 20, 3, 30]);
        Assert.Equal([1, 10, 2, 20, 3, 30], ring.Drain(3));
    }

    [Fact]
    public void Drain_MoreThanAvailable_ZeroFillsTail()
    {
        var ring = new ProgramAudioRingBuffer(8);
        ring.Push([1, 1, 2, 2]);
        Assert.Equal([1, 1, 2, 2, 0, 0, 0, 0], ring.Drain(4));
    }

    [Fact]
    public void Drain_EmptyBuffer_IsAllZeros() => Assert.Equal(new float[6], new ProgramAudioRingBuffer(4).Drain(3));

    [Fact]
    public void Drain_ZeroFrames_IsEmpty()
    {
        var ring = new ProgramAudioRingBuffer(4);
        ring.Push([1, 1]);
        Assert.Empty(ring.Drain(0));
    }

    [Fact]
    public void WrapAround_PreservesOrder()
    {
        var ring = new ProgramAudioRingBuffer(4);
        ring.Push([1, 1, 2, 2, 3, 3]);
        ring.Drain(2);
        ring.Push([4, 4, 5, 5]);
        Assert.Equal([3, 3, 4, 4, 5, 5], ring.Drain(3));
    }

    [Fact]
    public void Push_OverCapacity_DropsOldestFrames()
    {
        var ring = new ProgramAudioRingBuffer(3);
        ring.Push([1, 1, 2, 2, 3, 3]);
        ring.Push([4, 4, 5, 5]);
        Assert.Equal([3, 3, 4, 4, 5, 5], ring.Drain(3));
    }

    [Fact]
    public void Push_LargerThanCapacity_KeepsNewestFrames()
    {
        var ring = new ProgramAudioRingBuffer(2);
        ring.Push([1, 1, 2, 2, 3, 3, 4, 4]);
        Assert.Equal([3, 3, 4, 4], ring.Drain(2));
    }

    [Fact]
    public void Flush_DiscardsEverything()
    {
        var ring = new ProgramAudioRingBuffer(4);
        ring.Push([1, 1, 2, 2]);
        ring.Flush();
        Assert.Equal([0, 0, 0, 0], ring.Drain(2));
    }

    [Fact]
    public void OddSampleCount_IsIgnored()
    {
        var ring = new ProgramAudioRingBuffer(4);
        ring.Push([1, 1, 2]);
        Assert.Equal([0, 0], ring.Drain(1));
    }

    [Fact]
    public void EmptyPush_IsNoOp()
    {
        var ring = new ProgramAudioRingBuffer(4);
        ring.Push([]);
        Assert.Equal([0, 0], ring.Drain(1));
    }
}
