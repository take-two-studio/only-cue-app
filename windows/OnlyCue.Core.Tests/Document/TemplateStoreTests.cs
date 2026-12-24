using OnlyCue.Core.Document;
using OnlyCue.Core.Settings;
using static OnlyCue.Core.Tests.Document.ModelFixtures;

namespace OnlyCue.Core.Tests.Document;

/// <summary>
/// Mirrors <c>OnlyCueTests/TemplateStoreTests.swift</c>: the template format and
/// the append-merge contract. File tests use a per-test temp directory. The
/// settings-backed library (spec W4) gets its own tests below.
/// </summary>
public sealed class TemplateStoreTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"TemplateStoreTests-{Guid.NewGuid()}");

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void RoundTrip_PreservesAllFields()
    {
        var template = new CueListTemplate
        {
            Name = "Concert",
            CuePointTypes = [Type("Lighting", "#FF0000"), Type("Sound", "#00FF00")]
        };
        var path = Path.Combine(_tempDir, $"Concert.{TemplateStore.FileExtension}");

        TemplateStore.SaveFile(template, path);
        var decoded = TemplateStore.LoadFile(path);

        Assert.True(decoded.ValueEquals(template));
    }

    [Fact]
    public void Save_CreatesParentDirectoryOnFirstUse()
    {
        var template = new CueListTemplate { Name = "Theatre", CuePointTypes = [] };
        var nested = Path.Combine(_tempDir, "nested", $"Theatre.{TemplateStore.FileExtension}");

        TemplateStore.SaveFile(template, nested);

        Assert.True(File.Exists(nested));
    }

    [Fact]
    public void AppendMerge_AssignsFreshIdsAndAppends()
    {
        var existingType = Type("Existing", "#000000");
        var pinnedId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var templateType = Type("Lighting", "#FF0000", id: pinnedId);
        var template = new CueListTemplate { Name = "Concert", CuePointTypes = [templateType] };

        var merged = TemplateStore.AppendMerge(template, [existingType]);

        Assert.Equal(2, merged.Count);
        Assert.Equal(existingType.Id, merged[0].Id);
        Assert.Equal("Lighting", merged[1].Name);
        Assert.NotEqual(templateType.Id, merged[1].Id);
    }

    [Fact]
    public void AppendMerge_LoadingSameTemplateTwice_YieldsTwoDistinctCopies()
    {
        var template = new CueListTemplate { Name = "Concert", CuePointTypes = [Type("Lighting", "#FF0000")] };

        var firstLoad = TemplateStore.AppendMerge(template, []);
        var secondLoad = TemplateStore.AppendMerge(template, firstLoad);

        Assert.Equal(2, secondLoad.Count);
        Assert.NotEqual(secondLoad[0].Id, secondLoad[1].Id);
    }

    [Fact]
    public void AppendMerge_DoesNotAliasTheTemplatesTypes()
    {
        // Swift's value types copy for free; here a merged type must not be the
        // template's own object, or editing it would edit the template.
        var template = new CueListTemplate { Name = "Concert", CuePointTypes = [Type("Lighting")] };

        var merged = TemplateStore.AppendMerge(template, []);
        merged[0].Name = "Changed";

        Assert.Equal("Lighting", template.CuePointTypes[0].Name);
    }

    [Fact]
    public void ListFiles_ReturnsEmptyWhenDirectoryMissing()
    {
        var missing = Path.Combine(_tempDir, "definitely-not-there");
        Assert.False(Directory.Exists(missing));

        Assert.Empty(TemplateStore.ListFiles(missing));
    }

    [Fact]
    public void ListFiles_ReturnsOnlyTemplates_SortedByFileName()
    {
        Directory.CreateDirectory(_tempDir);
        TemplateStore.SaveFile(new CueListTemplate { Name = "b", CuePointTypes = [] }, Path.Combine(_tempDir, "b.cuelist-template"));
        TemplateStore.SaveFile(new CueListTemplate { Name = "a", CuePointTypes = [] }, Path.Combine(_tempDir, "a.cuelist-template"));
        File.WriteAllText(Path.Combine(_tempDir, "notes.txt"), "x");

        var names = TemplateStore.ListFiles(_tempDir).Select(Path.GetFileName);

        Assert.Equal(["a.cuelist-template", "b.cuelist-template"], names);
    }

    [Fact]
    public void SchemaVersion_IsPinnedToOne()
    {
        Assert.Equal(1, CueListTemplate.CurrentSchemaVersion);
        Assert.Equal(1, new CueListTemplate { Name = "x", CuePointTypes = [] }.SchemaVersion);
    }

    [Fact]
    public void Encode_UsesSwiftKeys_SoMacTemplatesInterchange()
    {
        var json = System.Text.Encoding.UTF8.GetString(
            TemplateStore.Encode(new CueListTemplate { Name = "Rig", CuePointTypes = [Type("Wash", "#FF0000")] }));

        Assert.Contains("\"schemaVersion\"", json, StringComparison.Ordinal);
        Assert.Contains("\"cuePointTypes\"", json, StringComparison.Ordinal);
        Assert.Contains("\"colorHex\"", json, StringComparison.Ordinal);
        Assert.True(
            json.IndexOf("\"cuePointTypes\"", StringComparison.Ordinal) < json.IndexOf("\"name\"", StringComparison.Ordinal),
            "sorted keys, as Swift's encoder writes them");
    }

    [Fact]
    public void Decode_ReadsAMacTemplate()
    {
        const string json = """
            {
              "cuePointTypes" : [
                {
                  "colorHex" : "#FF6B6B",
                  "defaultFadeTime" : 2.5,
                  "defaultNamePattern" : "Wash",
                  "hotkey" : 1,
                  "id" : "AAAA1111-AAAA-1111-AAAA-1111AAAA1111",
                  "isExportEnabled" : true,
                  "isVisible" : false,
                  "name" : "Lighting"
                }
              ],
              "name" : "Touring",
              "schemaVersion" : 1
            }
            """;

        var template = TemplateStore.Decode(System.Text.Encoding.UTF8.GetBytes(json));

        Assert.Equal("Touring", template.Name);
        var type = Assert.Single(template.CuePointTypes);
        Assert.Equal(Guid.Parse("AAAA1111-AAAA-1111-AAAA-1111AAAA1111"), type.Id);
        Assert.Equal(1, type.Hotkey);
        Assert.False(type.IsVisible);
        Assert.Equal(2.5, type.DefaultFadeTime);
    }

    [Fact]
    public void Decode_GarbageThrows()
    {
        Assert.ThrowsAny<Exception>(() => TemplateStore.Decode("not json"u8.ToArray()));
    }

    // MARK: - Settings-backed library (spec W4)

    [Fact]
    public void Library_SaveThenList_ReturnsTheTemplate()
    {
        var store = new TemplateStore(new InMemorySettingsStore());
        var template = new CueListTemplate { Name = "Concert", CuePointTypes = [Type("Lighting")] };

        store.Save(template);

        var listed = Assert.Single(store.List());
        Assert.True(listed.ValueEquals(template));
    }

    [Fact]
    public void Library_ListIsSortedByName()
    {
        var store = new TemplateStore(new InMemorySettingsStore());
        store.Save(new CueListTemplate { Name = "Theatre", CuePointTypes = [] });
        store.Save(new CueListTemplate { Name = "Concert", CuePointTypes = [] });

        Assert.Equal(["Concert", "Theatre"], store.List().Select(template => template.Name));
    }

    [Fact]
    public void Library_SavingAnExistingName_Replaces()
    {
        var store = new TemplateStore(new InMemorySettingsStore());
        store.Save(new CueListTemplate { Name = "Concert", CuePointTypes = [] });
        store.Save(new CueListTemplate { Name = "Concert", CuePointTypes = [Type("Lighting")] });

        var listed = Assert.Single(store.List());
        Assert.Single(listed.CuePointTypes);
    }

    [Fact]
    public void Library_LoadAndDelete()
    {
        var store = new TemplateStore(new InMemorySettingsStore());
        store.Save(new CueListTemplate { Name = "Concert", CuePointTypes = [Type("Lighting")] });

        Assert.Equal("Lighting", store.Load("Concert")?.CuePointTypes[0].Name);
        Assert.Null(store.Load("Missing"));
        Assert.True(store.Delete("Concert"));
        Assert.False(store.Delete("Concert"));
        Assert.Empty(store.List());
    }

    [Fact]
    public void Library_PersistsUnderItsKey_AndSurvivesANewInstance()
    {
        var settings = new InMemorySettingsStore();
        new TemplateStore(settings).Save(new CueListTemplate { Name = "Concert", CuePointTypes = [] });

        Assert.True(settings.Contains(TemplateStore.StorageKey));
        Assert.Single(new TemplateStore(settings).List());
    }

    [Fact]
    public void Library_CorruptStoredValue_ReadsAsEmpty()
    {
        var settings = new InMemorySettingsStore();
        settings.SetString(TemplateStore.StorageKey, "{not json");

        Assert.Empty(new TemplateStore(settings).List());
    }
}
