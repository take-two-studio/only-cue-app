using System.Text.Json;
using OnlyCue.Core.Settings;
using OnlyCue.Services.Settings;

namespace OnlyCue.Services.Tests.Settings;

/// <summary>
/// The file-backed <see cref="ISettingsStore"/> (spec W4). No Swift test exists —
/// <c>UserDefaults</c> is the platform's — so these pin the Windows contract:
/// one JSON object per file, atomic replace, a corrupt or missing file starts
/// empty, and concurrent writers never lose a key.
/// </summary>
public sealed class JsonFileSettingsStoreTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "onlycue-settings-" + Guid.NewGuid());

    private string FilePath => Path.Combine(_folder, "settings.json");

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact]
    public void MissingFile_StartsEmpty()
    {
        var store = new JsonFileSettingsStore(FilePath);
        Assert.Null(store.GetString("anything"));
        Assert.False(store.Contains("anything"));
        Assert.False(File.Exists(FilePath), "reading must not create the file");
    }

    [Fact]
    public void Set_PersistsAcrossInstances_AndCreatesTheFolder()
    {
        new JsonFileSettingsStore(FilePath).SetString("keymap.v1", "{\"a\":1}");

        var reopened = new JsonFileSettingsStore(FilePath);

        Assert.Equal("{\"a\":1}", reopened.GetString("keymap.v1"));
        Assert.True(reopened.Contains("keymap.v1"));
    }

    [Fact]
    public void File_IsOneJsonObjectOfStrings()
    {
        var store = new JsonFileSettingsStore(FilePath);
        store.SetString("OnlyCueLanguageChoice", "english");
        store.SetBool("flag", true);

        using var json = JsonDocument.Parse(File.ReadAllText(FilePath));
        Assert.Equal(JsonValueKind.Object, json.RootElement.ValueKind);
        Assert.Equal("english", json.RootElement.GetProperty("OnlyCueLanguageChoice").GetString());
        Assert.Equal("true", json.RootElement.GetProperty("flag").GetString());
    }

    [Fact]
    public void Remove_Persists()
    {
        var store = new JsonFileSettingsStore(FilePath);
        store.SetString("a", "1");
        store.SetString("b", "2");
        store.Remove("a");

        var reopened = new JsonFileSettingsStore(FilePath);
        Assert.False(reopened.Contains("a"));
        Assert.Equal("2", reopened.GetString("b"));
    }

    [Fact]
    public void CorruptFile_StartsEmpty_AndTheNextWriteReplacesIt()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(FilePath, "{ this is not json");

        var store = new JsonFileSettingsStore(FilePath);
        Assert.Null(store.GetString("a"));

        store.SetString("a", "1");
        Assert.Equal("1", new JsonFileSettingsStore(FilePath).GetString("a"));
    }

    [Fact]
    public void NonObjectRoot_StartsEmpty()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(FilePath, "[1, 2, 3]");
        Assert.False(new JsonFileSettingsStore(FilePath).Contains("0"));
    }

    [Fact]
    public void NonStringValues_ReadAsTheirRawJson()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(FilePath, """{ "n": 42, "b": true, "o": {"x": 1} }""");

        var store = new JsonFileSettingsStore(FilePath);

        Assert.Equal(42, store.GetInt("n"));
        Assert.Equal(true, store.GetBool("b"));
        Assert.Equal("""{"x": 1}""", store.GetString("o"));
    }

    [Fact]
    public void Writes_LeaveNoTemporaryFilesBehind()
    {
        var store = new JsonFileSettingsStore(FilePath);
        for (var index = 0; index < 5; index++)
        {
            store.SetString("k", index.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        Assert.Equal([FilePath], Directory.GetFiles(_folder));
    }

    [Fact]
    public void ConcurrentWriters_NeverLoseAKey()
    {
        var store = new JsonFileSettingsStore(FilePath);

        Parallel.For(0, 64, index => store.SetString($"key{index}", $"value{index}"));

        var reopened = new JsonFileSettingsStore(FilePath);
        for (var index = 0; index < 64; index++)
        {
            Assert.Equal($"value{index}", reopened.GetString($"key{index}"));
        }
    }

    [Fact]
    public void DefaultPath_IsAppDataOnlyCueSettingsJson()
    {
        var expected = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OnlyCue", "settings.json");
        Assert.Equal(expected, JsonFileSettingsStore.DefaultPath);
    }

    [Fact]
    public void TypedExtensions_WorkOverTheFileStore()
    {
        var store = new JsonFileSettingsStore(FilePath);
        store.SetDouble("d", 0.25);
        store.SetData("x", [1, 2, 3]);

        var reopened = new JsonFileSettingsStore(FilePath);
        Assert.Equal(0.25, reopened.GetDouble("d"));
        Assert.Equal([1, 2, 3], reopened.GetData("x"));
    }
}
