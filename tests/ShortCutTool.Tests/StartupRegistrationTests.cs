using ShortCutTool;
using Xunit;

namespace ShortCutTool.Tests;

public class StartupRegistrationTests
{
    private const string Installed = @"""C:\Users\me\AppData\Local\Programs\ShortCutTool\ShortCutTool.exe""";
    private const string DevBuild = @"""C:\src\ShortCutTool\bin\Release\net10.0-windows\ShortCutTool.exe""";

    [Fact]
    public void SameCommand_IsLeftAlone()
    {
        Assert.False(StartupRegistration.ShouldRepoint(Installed, Installed, _ => false));
    }

    [Fact]
    public void AnotherCopyThatStillExists_IsLeftAlone()
    {
        // Regression: running a dev build used to take over the installed app's startup entry.
        Assert.False(StartupRegistration.ShouldRepoint(Installed, DevBuild, _ => true));
    }

    [Fact]
    public void MissingTarget_IsRepointed()
    {
        Assert.True(StartupRegistration.ShouldRepoint(Installed, DevBuild, _ => false));
    }

    [Fact]
    public void ChecksTheUnquotedPath()
    {
        string? checkedPath = null;
        StartupRegistration.ShouldRepoint(Installed, DevBuild, path => { checkedPath = path; return true; });

        Assert.Equal(@"C:\Users\me\AppData\Local\Programs\ShortCutTool\ShortCutTool.exe", checkedPath);
    }

    [Fact]
    public void EmptyEntry_IsRepointed()
    {
        Assert.True(StartupRegistration.ShouldRepoint("", DevBuild, _ => true));
    }
}
