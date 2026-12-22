namespace FwLiteMaui.Tests;

public class ShortcutsTests
{
    [Fact]
    public void GetIdFromJumpListArgs_FindsTheAction()
    {
        //"aG9tZQ==" is "home"
        Shortcuts.GetIdFromJumpListArgs(["XE_APP_ACTIONS-aG9tZQ=="]).Should().Be(Shortcuts.Home);
    }

    [Theory]
    [InlineData("--start-url")]
    [InlineData("XE_APP_ACTIONS-")]
    [InlineData("XE_APP_ACTIONS-not base64")]
    public void GetIdFromJumpListArgs_IgnoresOtherArgs(string arg)
    {
        Shortcuts.GetIdFromJumpListArgs([arg]).Should().BeNull();
    }
}
