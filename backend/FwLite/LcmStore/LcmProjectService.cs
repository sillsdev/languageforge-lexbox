using FwDataMiniLcmBridge;
using FwDataMiniLcmBridge.Api;
using FwDataMiniLcmBridge.LcmUtils;
using FwDataMiniLcmBridge.Media;
using FwLiteProjectSync;
using LcmCrdt;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MiniLcm;
using MiniLcm.Models.Lcm;
using SIL.LCModel;
using SIL.LCModel.Infrastructure;

namespace LcmStore;

public static class LcmStoreKernel
{
    /// <summary>Needs AddLcmCrdtClient, AddFwDataBridge and AddFwLiteProjectSync too.</summary>
    public static IServiceCollection AddLcmStore(this IServiceCollection services)
    {
        services.AddSingleton<LcmProjectService>();
        return services;
    }
}

/// <summary>
/// Opens projects with liblcm that are kept in an FW Lite (CRDT) database, so both can work on the same project and sync.
/// See README.md.
/// </summary>
public class LcmProjectService(
    IServiceProvider services,
    FwDataFactory fwDataFactory,
    ILogger<LcmProjectService> logger,
    ILogger<FwDataMiniLcmApi> miniLcmLogger,
    IMediaAdapter mediaAdapter,
    IOptions<FwDataBridgeConfig> config)
{
    private static readonly string[] ProjectFileFolders = ["WritingSystemStore", "SharedSettings", "LinkedFiles", "ConfigurationSettings"];

    /// <summary>Makes a CRDT project from a .fwdata project, which stays as it is.</summary>
    /// <param name="lcmFolder">
    /// Where liblcm keeps the project's files that aren't in the database. They go in a folder with the project's name.
    /// </param>
    public async Task<CrdtProject> Import(FwDataProject source, string lcmFolder)
    {
        CrdtProject project;
        await using (var scope = services.CreateAsyncScope())
        {
            project = (CrdtProject)await scope.ServiceProvider.GetRequiredService<MiniLcmImport>().Import(source);
        }
        var lcmProject = LcmFiles(project, lcmFolder);
        var isNewFolder = !Directory.Exists(lcmProject.ProjectFolder);
        try
        {
            await ImportLcmData(source, project, lcmProject);
        }
        catch
        {
            // Without the LCM data it can't be opened here, and it would be in the way of another try
            await services.GetRequiredService<CrdtProjectsService>().DeleteProject(project.Name);
            if (isNewFolder && Directory.Exists(lcmProject.ProjectFolder)) Directory.Delete(lcmProject.ProjectFolder, true);
            throw;
        }
        logger.LogInformation("Stored all of {Project} in CRDT", project.Name);
        return project;
    }

    private async Task ImportLcmData(FwDataProject source, CrdtProject project, FwDataProject lcmProject)
    {
        foreach (var folder in ProjectFileFolders) CopyFolder(Path.Combine(source.ProjectFolder, folder), Path.Combine(lcmProject.ProjectFolder, folder));

        await using (var scope = services.CreateAsyncScope())
        {
            await scope.ServiceProvider.OpenCrdtProject(project);
            using var sourceApi = fwDataFactory.GetFwDataMiniLcmApi(source, false);
            var sourceCache = sourceApi.Cache;
            // Loads each object, so liblcm writes it as it would now. Otherwise it stays in the notation of the file, and
            // the first edit would also change its other fields, which could undo someone else's change to those.
            foreach (var _ in sourceCache.ServiceLocator.ObjectRepository.AllInstances())
            {
            }
            using var store = new CrdtObjectStore(scope.ServiceProvider, project);
            await Task.Run(() => LcmCache.CreateCacheCopy(ProjectId(project, lcmProject), null, new LfLcmUi(new LcmThreadedProgress().SynchronizeInvoke),
                Directories(lcmProject), Settings(store), sourceCache).Dispose());
        }
    }

    /// <summary>Whether liblcm can open the project. False for one that only came from FW Lite.</summary>
    public async Task<bool> HasLcmData(CrdtProject project)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.OpenCrdtProject(project);
        await using var db = await scope.ServiceProvider.GetRequiredService<IDbContextFactory<LcmCrdtDbContext>>().CreateDbContextAsync();
        return await db.LcmProjectInfo.AnyAsync(info => info.Id == LcmProjectInfo.ProjectInfoId);
    }

    /// <summary>Opens the project, and applies what was changed in FW Lite since the last time.</summary>
    /// <param name="lcmFolder">The same folder every time. For a project that came from sync, liblcm makes the missing files.</param>
    /// <exception cref="LcmFileLockedException">It is already open.</exception>
    public async Task<LcmProject> Open(CrdtProject project, string lcmFolder)
    {
        var lcmProject = LcmFiles(project, lcmFolder);
        var scope = services.CreateAsyncScope();
        LcmCache? cache = null;
        CrdtObjectStore? store = null;
        try
        {
            var crdt = await scope.ServiceProvider.OpenCrdtProject(project);
            ProjectLoader.Init();
            Directory.CreateDirectory(lcmProject.ProjectFolder);
            store = new CrdtObjectStore(scope.ServiceProvider, project);
            var progress = new LcmThreadedProgress();
            cache = await Task.Run(() => LcmCache.CreateCacheFromExistingData(ProjectId(project, lcmProject), null,
                new LfLcmUi(progress.SynchronizeInvoke), Directories(lcmProject), Settings(store), progress));

            var openCache = cache;
            var media = await FwLiteMediaAdapter.Create(scope.ServiceProvider, mediaAdapter, cache.LangProject.LinkedFilesRootDir);
            var miniLcm = new FwDataMiniLcmApi(new Lazy<LcmCache>(() => openCache), false, miniLcmLogger, lcmProject, media, config)
            {
                PredictableIds = true,
            };
            var bridge = new MiniLcmBridge(miniLcm, crdt, scope.ServiceProvider.GetRequiredService<IDbContextFactory<LcmCrdtDbContext>>());
            // First to liblcm and then back, because someone else's change must not be undone by liblcm not knowing it yet
            var (changes, writeOnlyInLcm) = store.HasUnseenCommits || store.DeletedElsewhere.Count > 0
                ? await bridge.ApplyToLcm(store.State?.LastCommitRow, store.DeletedElsewhere)
                : (0, null);
            store.MiniLcmWriter = bridge;
            cache.ActionHandlerAccessor.Commit();
            store.FinishOpening(writeOnlyInLcm);
            logger.LogInformation("Opened {Project} with {Count} changes from others", project.Name, changes);
            return new LcmProject(scope, store, cache, miniLcm, changes);
        }
        catch
        {
            cache?.Dispose();
            store?.Dispose();
            await scope.DisposeAsync();
            throw;
        }
    }

    // The database can be anywhere, but the MiniLcm API takes the project's folder from this.
    private static FwDataProject LcmFiles(CrdtProject project, string lcmFolder) => new(project.Name, lcmFolder);

    private static LcmProjectId ProjectId(CrdtProject project, FwDataProject files) => new(project.Name, project.DbPath, files.ProjectFolder);

    private LcmDirectories Directories(FwDataProject files) => new(files.ProjectsPath, config.Value.TemplatesFolder);

    private LcmSettings Settings(CrdtObjectStore store) => new()
    {
        DisableDataMigration = !config.Value.AutoMigrateLcmData,
        ObjectStoreFactory = new StoreFactory(store),
    };

    private static void CopyFolder(string source, string destination)
    {
        if (!Directory.Exists(source)) return;
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source)) File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), true);
        foreach (var folder in Directory.EnumerateDirectories(source)) CopyFolder(folder, Path.Combine(destination, Path.GetFileName(folder)));
    }

    private sealed class StoreFactory(IObjectStore store) : IObjectStoreFactory
    {
        public IObjectStore Create(IProjectIdentifier projectId) => store;
    }
}
