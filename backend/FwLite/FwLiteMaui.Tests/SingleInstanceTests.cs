#if WINDOWS
using FwLiteMaui.WinUI;

namespace FwLiteMaui.Tests;

public class SingleInstanceTests
{
    private readonly string _dataDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());

    [Fact]
    public void HandsOffEveryLaunchAfterTheFirst()
    {
        SingleInstance.HandOffToRunningApp([], _dataDir).Should().BeFalse();
        SingleInstance.HandOffToRunningApp([], _dataDir).Should().BeTrue();
        SingleInstance.HandOffToRunningApp(["--start-url", "/a b\n"], _dataDir).Should().BeTrue();
    }

    [Fact]
    public void AppsWithDifferentDataFoldersRunSideBySide()
    {
        SingleInstance.HandOffToRunningApp([], _dataDir).Should().BeFalse();
        SingleInstance.HandOffToRunningApp([], _dataDir + "-other").Should().BeFalse();
    }

    [Fact]
    public async Task LaunchesAtTheSameTimeLeaveOneApp()
    {
        var launches = Enumerable.Range(0, 5)
            .Select(_ => Task.Run(() => SingleInstance.HandOffToRunningApp([], _dataDir)));

        var handedOff = await Task.WhenAll(launches);

        handedOff.Count(h => !h).Should().Be(1);
    }

    [Fact]
    public void PipeName_IsTheSameForEverySpellingOfAFolder()
    {
        SingleInstance.PipeName(@"C:\Data\FwLite").Should().Be(SingleInstance.PipeName(@"c:\data\other\..\fwlite\"));
    }
}
#endif
