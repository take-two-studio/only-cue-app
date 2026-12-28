using OnlyCue.Platform.Windows.Shell;

namespace OnlyCue.Platform.Windows.Tests.Shell;

public sealed class LaunchOptionsTests
{
    [Fact]
    public void ANormalLaunch_SharesOneInstance()
    {
        var options = LaunchOptions.Parse([@"C:\Shows\Act I.cuelist"]);

        Assert.False(options.IsUiTest);
        Assert.Equal("main", options.InstanceKey);
        Assert.Equal([@"C:\Shows\Act I.cuelist"], options.Paths);
    }

    [Fact]
    public void AUiTest_StaysSeparate()
    {
        var options = LaunchOptions.Parse(["--uitest"]);

        Assert.True(options.IsUiTest);
        Assert.Null(options.InstanceKey);
        Assert.Empty(options.Paths);
    }

    [Fact]
    public void AUiTest_CanNameItsOwnInstance() =>
        Assert.Equal("abc", LaunchOptions.Parse(["--uitest", "--instance=abc"]).InstanceKey);

    [Fact]
    public void RelativePaths_BecomeAbsolute()
    {
        // The running copy has another working directory.
        var options = LaunchOptions.Parse(["Show.cuelist", ""]);

        Assert.Equal([Path.Combine(Environment.CurrentDirectory, "Show.cuelist")], options.Paths);
    }
}
