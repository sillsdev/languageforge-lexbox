using FwDataMiniLcmBridge;
using FwDataMiniLcmBridge.LcmUtils;
using FwLiteProjectSync.Tests.Fixtures;
using LcmCrdt;
using Microsoft.Extensions.DependencyInjection;
using MiniLcm;
using SIL.Harmony;
using SIL.LCModel;

namespace LcmStore.Tests;

/// <summary>A computer with its own copy of the project, which can be opened with liblcm and with FW Lite.</summary>
public sealed class Device : IAsyncDisposable
{
    private readonly ServiceProvider _services;
    public string Folder { get; }
    private CrdtProject? _project;
    public CrdtProject Project => _project ?? throw new InvalidOperationException("The device has no project yet");
    public string LcmFolder => Path.Combine(Folder, "lcm");
    public LcmProjectService LcmProjects => _services.GetRequiredService<LcmProjectService>();

    public Device(string folder)
    {
        Folder = Path.GetFullPath(folder);
        Directory.CreateDirectory(Path.Combine(Folder, "crdt"));
        Directory.CreateDirectory(Path.Combine(Folder, "fwdata"));
        Directory.CreateDirectory(LcmFolder);
        _services = new ServiceCollection()
            .AddSyncServices(Folder, mockFwProjectLoader: false)
            .AddLcmStore()
            .Configure<FwDataBridgeConfig>(c =>
            {
                c.ProjectsFolder = Path.Combine(Folder, "fwdata");
                c.AutoMigrateLcmData = true;
            })
            .Configure<LcmCrdtConfig>(c => c.ProjectPath = Path.Combine(Folder, "crdt"))
            .BuildServiceProvider();
    }

    public FwDataFactory FwDataFactory => _services.GetRequiredService<FwDataFactory>();

    /// <summary>A new .fwdata project to import, with "en" for both kinds of writing systems.</summary>
    public FwDataProject NewFwData(string name = "store-test")
    {
        var project = new FwDataProject(name, Path.Combine(Folder, "fwdata"));
        _services.GetRequiredService<IProjectLoader>().NewProject(project, "en", "en").Dispose();
        return project;
    }

    public async Task Import(FwDataProject source)
    {
        _project = await LcmProjects.Import(source, LcmFolder);
        await FwDataFactory.CloseProjectAsync(source);
    }

    /// <summary>Takes the project that is in the folder already.</summary>
    public async Task UseExisting()
    {
        _project = _services.GetRequiredService<CrdtProjectsService>().ListProjects().Single();
        await FromFwLite(_ => Task.FromResult(true));
    }

    public async Task<CrdtProject> CreateEmptyProject()
    {
        return _project = await _services.GetRequiredService<CrdtProjectsService>().CreateProject(new("empty", "empty"));
    }

    public Task<LcmProject> OpenWithLcm() => LcmProjects.Open(Project, LcmFolder);

    public async Task InFwLite(Func<IMiniLcmApi, Task> use)
    {
        await using var scope = _services.CreateAsyncScope();
        await use(await scope.ServiceProvider.OpenCrdtProject(Project));
    }

    public async Task<T> FromFwLite<T>(Func<IMiniLcmApi, Task<T>> use)
    {
        await using var scope = _services.CreateAsyncScope();
        return await use(await scope.ServiceProvider.OpenCrdtProject(Project));
    }

    public async Task<T> WithScope<T>(Func<IServiceProvider, Task<T>> use)
    {
        await using var scope = _services.CreateAsyncScope();
        await scope.ServiceProvider.OpenCrdtProject(Project);
        return await use(scope.ServiceProvider);
    }

    /// <summary>Syncs both ways, as two devices do through the server. A device without the project gets it.</summary>
    public async Task SyncWith(Device other)
    {
        if (_project is null)
        {
            var data = other.Project.Data!;
            _project = await _services.GetRequiredService<CrdtProjectsService>()
                .CreateProject(new(data.Name, data.Code, data.Id, FwProjectId: data.FwProjectId));
        }
        await using var scope = _services.CreateAsyncScope();
        await scope.ServiceProvider.OpenCrdtProject(Project);
        await using var otherScope = other._services.CreateAsyncScope();
        await otherScope.ServiceProvider.OpenCrdtProject(other.Project);
        await scope.ServiceProvider.GetRequiredService<DataModel>().SyncWith(otherScope.ServiceProvider.GetRequiredService<DataModel>());
    }

    /// <summary>
    /// The project as liblcm would save it in a .fwdata file. It writes every object anew, because one that isn't loaded yet
    /// stays as it was in the file it came from, which can have the same data in an older notation.
    /// </summary>
    public string Export(LcmCache cache, string name)
    {
        foreach (var _ in cache.ServiceLocator.ObjectRepository.AllInstances())
        {
        }
        var folder = Path.Combine(Folder, "export");
        Directory.CreateDirectory(Path.Combine(folder, name));
        var path = Path.Combine(folder, name, name + ".fwdata");
        File.Delete(path);
        var progress = new LcmThreadedProgress();
        LcmCache.CreateCacheCopy(new XmlProjectId(path), null, new LfLcmUi(progress.SynchronizeInvoke),
            new LcmDirectories(folder, Path.GetFullPath("Templates")), new LcmSettings(), cache).Dispose();
        return path;
    }

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
    }

    private sealed class XmlProjectId(string path) : IProjectIdentifier
    {
        public string Path { get; set; } = path;
        public string Name => System.IO.Path.GetFileNameWithoutExtension(Path);
        public string UiName => Name;
        public string Handle => Name;
        public string PipeHandle => Name;
        public string ProjectFolder => System.IO.Path.GetDirectoryName(Path)!;
        public BackendProviderType Type => BackendProviderType.kXML;
    }
}
