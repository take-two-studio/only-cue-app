namespace OnlyCue.App.UITests;

/// <summary>The app that the UI tests drive (#972). Needs no screen, so these
/// also run in CI.</summary>
public class AppUnderTestTests
{
    [Fact]
    public void BuildingTheUiTestsBuildsTheApp()
    {
        Assert.True(File.Exists(AppSession.BuiltExe), $"Not built: '{AppSession.BuiltExe}'");
    }

    [Fact]
    public void TheAppComesFromTheSameConfigurationAsTheTests()
    {
#if DEBUG
        const string configuration = "Debug";
#else
        const string configuration = "Release";
#endif
        Assert.Contains($"{Path.DirectorySeparatorChar}{configuration}{Path.DirectorySeparatorChar}", AppSession.BuiltExe);
    }
}
