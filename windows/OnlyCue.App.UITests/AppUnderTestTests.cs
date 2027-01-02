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

    /// <summary>A copy beside the tests would lack OnlyCue.dll and not start.</summary>
    [Fact]
    public void TheAppIsNotCopiedBesideTheTests()
    {
        Assert.False(File.Exists(Path.Combine(AppContext.BaseDirectory, "OnlyCue.exe")));
    }

    [Fact]
    public void AMissingAppIsNamedWithTheSettingThatChoseIt()
    {
        var missing = Path.Combine(Path.GetTempPath(), "onlycue-not-here", "OnlyCue.exe");

        var error = Assert.Throws<FileNotFoundException>(() => AppSession.LocateExe(missing));

        Assert.Contains(missing, error.Message);
        Assert.Contains("ONLYCUE_EXE", error.Message);
    }
}
