#if WINDOWS
using System.IO.Pipes;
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
            //own threads, because blocking the thread pool also blocks the listener, which real launches can't do
            .Select(_ => Task.Factory.StartNew(() => SingleInstance.HandOffToRunningApp([], _dataDir),
                CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default));

        var handedOff = await Task.WhenAll(launches);

        handedOff.Count(h => !h).Should().Be(1);
    }

    [Fact]
    public async Task ALaunchThatGaveUpBeforeTheAppListenedDoesNotBlockLaterOnes()
    {
        var name = SingleInstance.PipeName(_dataDir);
        await using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await using (var gaveUp = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.CurrentUserOnly))
            await gaveUp.ConnectAsync(1000);

        _ = Task.Run(() => SingleInstance.ListenForLaunches(pipe));

        SingleInstance.HandOffToRunningApp([], _dataDir).Should().BeTrue();
    }

    [Fact]
    public void PipeName_IsTheSameForEverySpellingOfAFolder()
    {
        SingleInstance.PipeName(@"C:\Data\FwLite").Should().Be(SingleInstance.PipeName(@"c:\data\other\..\fwlite\"));
    }
}
#endif
