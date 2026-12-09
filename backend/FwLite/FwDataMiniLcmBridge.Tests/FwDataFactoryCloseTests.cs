using FwDataMiniLcmBridge.LcmUtils;
using FwDataMiniLcmBridge.Tests.Fixtures;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MiniLcm.Models;

namespace FwDataMiniLcmBridge.Tests;

public class FwDataFactoryCloseTests : IDisposable
{
    private readonly ServiceProvider _serviceProvider;
    private readonly FwDataFactory _factory;
    private readonly FwDataProject _project;

    public FwDataFactoryCloseTests()
    {
        // The real loader: a closed project must load again from disk.
        _serviceProvider = new ServiceCollection()
            .AddTestFwDataBridge(mockProjectLoader: false)
            .BuildServiceProvider();
        var config = _serviceProvider.GetRequiredService<IOptions<FwDataBridgeConfig>>();
        Directory.CreateDirectory(config.Value.ProjectsFolder);
        _project = new FwDataProject($"factory-close-test_{Guid.NewGuid()}", config.Value.ProjectsFolder);
        _serviceProvider.GetRequiredService<IProjectLoader>().NewProject(_project, "en", "en").Dispose();
        _factory = _serviceProvider.GetRequiredService<FwDataFactory>();
    }

    public void Dispose()
    {
        _serviceProvider.Dispose();
        if (Directory.Exists(_project.ProjectFolder))
            Directory.Delete(_project.ProjectFolder, true);
    }

    [Fact]
    public async Task CloseProjectIfUnused_ClosesOnceEveryApiIsDisposed()
    {
        var api = _factory.GetFwDataMiniLcmApi(_project, false);
        var lcmCache = api.Cache;
        api.Dispose();

        (await _factory.CloseProjectIfUnusedAsync(_project, TimeSpan.Zero)).Should().BeTrue();

        lcmCache.IsDisposed.Should().BeTrue();
    }

    [Fact]
    public async Task CloseProjectIfUnused_LeavesTheProjectOpenWhileAnotherApiUsesIt()
    {
        var closing = _factory.GetFwDataMiniLcmApi(_project, false);
        using var stillOpen = _factory.GetFwDataMiniLcmApi(_project, false);
        var lcmCache = stillOpen.Cache;
        closing.Dispose();

        (await _factory.CloseProjectIfUnusedAsync(_project, TimeSpan.Zero)).Should().BeFalse();

        lcmCache.IsDisposed.Should().BeFalse();
        (await stillOpen.GetWritingSystems()).Vernacular.Should().NotBeEmpty();
    }

    [Fact]
    public async Task CloseProjectIfUnused_CountsAnApiThatHasNotLoadedTheProjectYet()
    {
        var loaded = _factory.GetFwDataMiniLcmApi(_project, false);
        var lcmCache = loaded.Cache;
        loaded.Dispose();
        // Opened (e.g. by a sync that is starting) but not used yet: it would load the cache we are about to close.
        using var notYetLoaded = _factory.GetFwDataMiniLcmApi(_project, false);

        (await _factory.CloseProjectIfUnusedAsync(_project, TimeSpan.Zero)).Should().BeFalse();

        lcmCache.IsDisposed.Should().BeFalse();
        notYetLoaded.Cache.Should().BeSameAs(lcmCache);
    }

    [Fact]
    public async Task ReopeningAClosedProject_LoadsItAgain()
    {
        var first = _factory.GetFwDataMiniLcmApi(_project, false);
        var firstCache = first.Cache;
        first.Dispose();
        await _factory.CloseProjectIfUnusedAsync(_project, TimeSpan.Zero);

        using var reopened = _factory.GetFwDataMiniLcmApi(_project, false);

        reopened.Cache.Should().NotBeSameAs(firstCache);
        reopened.Cache.IsDisposed.Should().BeFalse();
        (await reopened.GetWritingSystems()).Vernacular.Should().NotBeEmpty();
    }

    [Fact]
    public async Task ClosingAProject_KeepsEditsMadeBeforeTheClose()
    {
        // Like the viewer: an api that saves on dispose, edited, then closed with no explicit Save
        var api = _factory.GetFwDataMiniLcmApi(_project, saveOnDispose: true);
        var entry = await api.CreateEntry(new Entry { LexemeForm = { { "en", "before" } } });
        await api.UpdateEntry(entry.Id, new UpdateObjectInput<Entry>().Set(e => e.LexemeForm["en"], "after"));
        api.Dispose();
        (await _factory.CloseProjectIfUnusedAsync(_project, TimeSpan.Zero)).Should().BeTrue();

        using var reopened = _factory.GetFwDataMiniLcmApi(_project, false);

        var reloaded = await reopened.GetEntry(entry.Id);
        reloaded.Should().NotBeNull();
        reloaded.LexemeForm["en"].Should().Be("after");
    }

    [Fact]
    public void CloseProjectIfUnused_LeavesTheProjectOpenWhileAWriteIsInProgress()
    {
        // e.g. an edit still running on the viewer's api when the user closed the project
        var api = _factory.GetFwDataMiniLcmApi(_project, false);
        var lcmCache = api.Cache;
        api.Dispose();
        lcmCache.ActionHandlerAccessor.BeginUndoTask("undo", "redo");
        try
        {
            // Blocking on purpose: the undo task's lock must be released on the thread that took it
#pragma warning disable xUnit1031
            _factory.CloseProjectIfUnusedAsync(_project, TimeSpan.Zero).GetAwaiter().GetResult().Should().BeFalse();
#pragma warning restore xUnit1031
            lcmCache.IsDisposed.Should().BeFalse();
        }
        finally
        {
            lcmCache.ActionHandlerAccessor.EndUndoTask();
        }
    }

    [Fact]
    public async Task CloseProjectIfUnused_KeepsTheProjectWhenItIsReopenedDuringTheDelay()
    {
        var api = _factory.GetFwDataMiniLcmApi(_project, false);
        var lcmCache = api.Cache;
        api.Dispose();

        var close = _factory.CloseProjectIfUnusedAsync(_project, TimeSpan.FromSeconds(1));
        using var reopened = _factory.GetFwDataMiniLcmApi(_project, false);

        (await close).Should().BeFalse();
        reopened.Cache.Should().BeSameAs(lcmCache);
        lcmCache.IsDisposed.Should().BeFalse();
    }

    [Fact]
    public async Task DisposingAnApiTwice_CountsItOnce()
    {
        var api = _factory.GetFwDataMiniLcmApi(_project, false);
        using var other = _factory.GetFwDataMiniLcmApi(_project, false);
        var lcmCache = other.Cache;
        api.Dispose();
        api.Dispose();

        (await _factory.CloseProjectIfUnusedAsync(_project, TimeSpan.Zero)).Should().BeFalse();
        lcmCache.IsDisposed.Should().BeFalse();
    }
}
