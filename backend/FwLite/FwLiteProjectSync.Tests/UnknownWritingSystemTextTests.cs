using FwDataMiniLcmBridge;
using FwDataMiniLcmBridge.LcmUtils;
using FwLiteProjectSync.Tests.Fixtures;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MiniLcm.Models;
using SIL.LCModel.DomainServices;
using SIL.LCModel.Infrastructure;

namespace FwLiteProjectSync.Tests;

/// <summary>
/// Text in a writing system the project doesn't have, written to a real project on disk and read back after reopening it.
/// </summary>
public class UnknownWritingSystemTextTests : IAsyncLifetime
{
    private const string ProjectFolder = nameof(UnknownWritingSystemTextTests);
    private readonly ServiceProvider _rootServiceProvider;
    private readonly AsyncServiceScope _scope;
    private IServiceProvider Services => _scope.ServiceProvider;

    public UnknownWritingSystemTextTests()
    {
        _rootServiceProvider = new ServiceCollection()
            .AddSyncServices(ProjectFolder, mockFwProjectLoader: false)
            .BuildServiceProvider();
        _scope = _rootServiceProvider.CreateAsyncScope();
    }

    public Task InitializeAsync()
    {
        if (Directory.Exists(ProjectFolder)) Directory.Delete(ProjectFolder, true);
        var config = Services.GetRequiredService<IOptions<FwDataBridgeConfig>>().Value;
        Directory.CreateDirectory(config.ProjectsFolder);
        config.TemplatesFolder = Path.Combine(AppContext.BaseDirectory, "Templates");
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _scope.DisposeAsync();
        await _rootServiceProvider.DisposeAsync();
    }

    [Fact]
    public async Task TextInADeletedWritingSystem_IsStoredAndReadBackAfterReopening()
    {
        var factory = Services.GetRequiredService<FwDataFactory>();
        var project = new FwDataProject("unknown-ws", Services.GetRequiredService<IOptions<FwDataBridgeConfig>>().Value.ProjectsFolder);
        Services.GetRequiredService<IProjectLoader>().NewProject(project, ["en"], ["fr", "ru"], uiWs: "en").Dispose();

        using (var api = factory.GetFwDataMiniLcmApi(project, false))
        {
            var cache = api.Cache;
            var ru = cache.ServiceLocator.WritingSystems.VernacularWritingSystems.Single(ws => ws.Id == "ru");
            NonUndoableUnitOfWorkHelper.Do(cache.ActionHandlerAccessor, () => WritingSystemServices.DeleteWritingSystem(cache, ru));
            api.Save();
        }
        await factory.CloseProjectAsync(project);

        var entryId = Guid.NewGuid();
        var sentence = new RichString([new RichSpan { Text = "fresh ", Ws = "en" }, new RichSpan { Text = "khleb", Ws = "ru" }]);
        var reference = new RichString("ref", "ru");
        using (var api = factory.GetFwDataMiniLcmApi(project, false))
        {
            api.Cache.ServiceLocator.WritingSystemManager.TryGet("ru", out _).Should().BeFalse();
            await api.CreateEntry(new Entry
            {
                Id = entryId,
                LexemeForm = { ["fr"] = "pain", ["ru"] = "khleb" },
                Senses = [new Sense { ExampleSentences = [new ExampleSentence { Sentence = { ["en"] = sentence }, Reference = reference }] }]
            });
            api.Save();
        }
        await factory.CloseProjectAsync(project);

        using (var api = factory.GetFwDataMiniLcmApi(project, false))
        {
            (await api.GetWritingSystem("ru", WritingSystemType.Vernacular)).Should().BeNull();
            var entry = await api.GetEntry(entryId);
            entry.Should().NotBeNull();
            entry.LexemeForm["ru"].Should().Be("khleb");
            var example = entry.Senses.Single().ExampleSentences.Single();
            example.Sentence["en"].Should().Be(sentence);
            example.Reference.Should().Be(reference);
        }
    }
}
