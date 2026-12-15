using Shouldly;

namespace Ignis.Plugin.RecentProjects.Tests;

public class ProjectPathsTests
{
    [Theory]
    [InlineData("file://wsl%24/Ubuntu/home/me")]
    [InlineData("file://wsl$/Ubuntu/home/me")]
    [InlineData("file://wsl.localhost/Ubuntu/home/me")]
    [InlineData("file://server/share/x")]
    [InlineData("file:////server/share/x")]
    [InlineData(@"\\server\share")]
    [InlineData(@"\\wsl$\Ubuntu\home\me")]
    [InlineData(@"\\wsl.localhost\Ubuntu\home\me")]
    [InlineData("//wsl$/Ubuntu/home/me")]
    [InlineData("vscode-remote://wsl%2BUbuntu/home/me")]
    public void NetworkAndWslPathsAreRefusedBeforeAnyCheck(string text)
    {
        ProjectPaths.FromUriOrPath(text).ShouldBeNull();
        ProjectPaths.FromPath(text).ShouldBeNull();
    }

    [Fact]
    public void ALocalPathIsStillAccepted()
    {
        ProjectPaths.FromUriOrPath("file:///c%3A/code/x").ShouldBe(@"C:\code\x");
        ProjectPaths.FromPath("C:/code/x/").ShouldBe(@"C:\code\x");
    }
}
