using FwLiteShared.Services;
using LcmCrdt;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MiniLcm;
using MiniLcm.Models;
using MiniLcm.Project;

namespace FwLiteShared.Tests.Services;

public class ProjectServicesProviderTests : IDisposable
{
    private readonly string _projectPath = Directory.CreateTempSubdirectory("fwlite-open-project-").FullName;
    private readonly ServiceProvider _services;
    private readonly ProjectServicesProvider _provider;

    public ProjectServicesProviderTests()
    {
        _services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<IConfiguration>(new ConfigurationRoot([]))
            .AddLcmCrdtClient()
            .Configure<LcmCrdtConfig>(config => config.ProjectPath = _projectPath)
            .BuildServiceProvider();
        var crdtProjects = _services.GetRequiredService<CrdtProjectsService>();
        _provider = new ProjectServicesProvider(crdtProjects, _services, lexboxProjectService: null!,
            [new NoFwDataProjects()], analytics: null!,
            new StartupProjectWarmup(_services, crdtProjects, NullLogger<StartupProjectWarmup>.Instance));
    }

    public void Dispose()
    {
        _services.Dispose();
        Directory.Delete(_projectPath, recursive: true);
    }

    [Fact]
    public async Task OpeningAMissingCrdtProject_ReturnsNull()
    {
        (await _provider.OpenCrdtProject("deleted-project")).Should().BeNull();
    }

    [Fact]
    public async Task OpeningAMissingFwDataProject_ReturnsNull()
    {
        (await _provider.OpenFwDataProject("deleted-project")).Should().BeNull();
    }

    private class NoFwDataProjects : IProjectProvider
    {
        public ProjectDataFormat DataFormat => ProjectDataFormat.FwData;
        public IEnumerable<IProjectIdentifier> ListProjects() => [];
        public IProjectIdentifier? GetProject(string name) => null;
        public ValueTask<IMiniLcmApi> OpenProject(IProjectIdentifier project, IServiceProvider serviceProvider, bool saveChangesOnDispose = true) =>
            throw new NotSupportedException();
        public ValueTask CloseProjectIfUnused(IProjectIdentifier project) => throw new NotSupportedException();
    }
}
