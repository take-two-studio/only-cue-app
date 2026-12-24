using OnlyCue.Core.Settings;

namespace OnlyCue.Core.Tests.Settings;

/// <summary>Pins the <c>UserDefaults</c>-shaped contract every ported store is
/// written against.</summary>
public sealed class InMemorySettingsStoreTests
{
    [Fact]
    public void MissingKeys_ReadAsNull()
    {
        var store = new InMemorySettingsStore();

        Assert.Null(store.GetString("missing"));
        Assert.Null(store.GetBool("missing"));
        Assert.Null(store.GetDouble("missing"));
        Assert.Null(store.GetInt("missing"));
        Assert.Null(store.GetData("missing"));
        Assert.False(store.Contains("missing"));
    }

    [Fact]
    public void Values_RoundTripByType()
    {
        var store = new InMemorySettingsStore();

        store.SetString("s", "hello");
        store.SetBool("b", true);
        store.SetDouble("d", 1.25);
        store.SetInt("i", 42);
        store.SetData("x", [1, 2]);

        Assert.Equal("hello", store.GetString("s"));
        Assert.True(store.GetBool("b"));
        Assert.Equal(1.25, store.GetDouble("d"));
        Assert.Equal(42, store.GetInt("i"));
        Assert.Equal([1, 2], store.GetData("x"));
        Assert.True(store.Contains("s"));
    }

    [Fact]
    public void Remove_DeletesTheKey()
    {
        var store = new InMemorySettingsStore();
        store.SetString("s", "hello");

        store.Remove("s");

        Assert.Null(store.GetString("s"));
    }

    [Fact]
    public void WrongTypedRead_ReturnsNull()
    {
        var store = new InMemorySettingsStore();
        store.SetString("s", "not a number");

        Assert.Null(store.GetDouble("s"));
        Assert.Null(store.GetBool("s"));
    }

    [Fact]
    public void Json_RoundTripsARecord()
    {
        var store = new InMemorySettingsStore();

        store.SetJson("r", new Sample("a", 3));

        Assert.Equal(new Sample("a", 3), store.GetJson<Sample>("r"));
        Assert.Null(store.GetJson<Sample>("missing"));
    }

    [Fact]
    public void CorruptJson_ReadsAsNull()
    {
        var store = new InMemorySettingsStore();
        store.SetString("r", "{not json");

        Assert.Null(store.GetJson<Sample>("r"));
    }

    public sealed record Sample(string Name, int Count);
}
