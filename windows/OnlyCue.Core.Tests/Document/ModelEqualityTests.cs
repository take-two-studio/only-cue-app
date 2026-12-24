using OnlyCue.Core.Document;
using static OnlyCue.Core.Tests.Document.ModelFixtures;

namespace OnlyCue.Core.Tests.Document;

/// <summary>
/// Pins <see cref="ModelEquality"/> — the C# stand-in for the synthesised
/// <c>Equatable</c> every Swift model struct has, which the commands' "no-op
/// when unchanged" guards and the ported tests' <c>XCTAssertEqual</c> rely on.
/// </summary>
public sealed class ModelEqualityTests
{
    [Fact]
    public void DeepClone_IsValueEqual_ButNotTheSameObject()
    {
        var item = Item(cues: [Cue(1, number: 1, fade: new FadeTime { FadeIn = 1, FadeOut = 2 })]);
        item.Lyrics = new Lyrics { Lines = [LyricsExtensions.MakeLine(1, "a")], OffsetSeconds = 2 };
        item.Ma2PushTarget = new Ma2PushTarget { SequenceSlot = 1, TimecodeSlot = 2, IncludedTypeIds = [Guid.NewGuid()] };
        item.RememberedLtc = new StripedTimecodeTrack { LtcChannel = 1, ValidFrom = 2 };
        var model = Model([Type("A")], [item], item.Id);

        var clone = model.DeepClone();

        Assert.NotSame(model, clone);
        Assert.True(clone.ValueEquals(model));
    }

    [Fact]
    public void AnyFieldDifference_IsNotEqual()
    {
        var cue = Cue(1, number: 1);
        var other = cue.DeepClone();
        other.Notes = "changed";

        Assert.False(cue.ValueEquals(other));
    }

    [Fact]
    public void BookmarkData_ComparesByContent()
    {
        var a = new MediaReference { DisplayName = "a", BookmarkData = [1, 2] };
        var b = new MediaReference { DisplayName = "a", BookmarkData = [1, 2] };
        var c = new MediaReference { DisplayName = "a", BookmarkData = [1, 3] };

        Assert.True(a.ValueEquals(b));
        Assert.False(a.ValueEquals(c));
    }

    [Fact]
    public void Ma2PushTarget_IncludedTypeIds_AreASet()
    {
        // A Swift `Set<UUID>`: order is meaningless.
        Guid x = Guid.NewGuid(), y = Guid.NewGuid();
        var a = new Ma2PushTarget { SequenceSlot = 1, TimecodeSlot = 1, IncludedTypeIds = [x, y] };
        var b = new Ma2PushTarget { SequenceSlot = 1, TimecodeSlot = 1, IncludedTypeIds = [y, x] };

        Assert.True(a.ValueEquals(b));
    }

    [Fact]
    public void Nulls_CompareAsSwiftOptionals()
    {
        Ma2PushTarget? none = null;
        Assert.True(none.ValueEquals(null));
        Assert.False(none.ValueEquals(new Ma2PushTarget()));
    }
}
