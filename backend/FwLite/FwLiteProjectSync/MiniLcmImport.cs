using System.Diagnostics;
using FwDataMiniLcmBridge;
using FwLiteProjectSync.Import;
using Humanizer;
using LcmCrdt;
using LcmCrdt.FieldWorks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MiniLcm;
using MiniLcm.Import;
using MiniLcm.Models;
using MiniLcm.Project;
using MiniLcm.Validators;

namespace FwLiteProjectSync;

public class MiniLcmImport(
    ILogger<MiniLcmImport> logger,
    FwDataFactory fwDataFactory,
    CrdtProjectsService crdtProjectsService,
    ProjectImporter projectImporter,
    MiniLcmApiValidationWrapperFactory validationWrapperFactory,
    IOptions<LcmCrdtConfig> crdtConfig
    ) : IProjectImport
{
    public async Task<IProjectIdentifier> Import(IProjectIdentifier project)
    {
        if (project is not FwDataProject fwDataProject) throw new ArgumentException("Project is not a fwdata project");
        var startTime = Stopwatch.GetTimestamp();
        try
        {
            using var fwDataApi = fwDataFactory.GetFwDataMiniLcmApi(fwDataProject, false);
            var harmonyProject = await crdtProjectsService.CreateProject(new(fwDataProject.Name,
                CrdtProjectsService.SanitizeProjectCode(fwDataProject.Name),
                FwProjectId: fwDataApi.ProjectId,
                AfterCreate: async (provider, _) =>
                {
                    var crdtApi = validationWrapperFactory.Create(provider.GetRequiredService<IMiniLcmApi>());
                    // Read first, because the FLEx project can be closed while the import runs.
                    var fieldWorksData = crdtConfig.Value.StoreFieldWorksData ? await FieldWorksDataService.ReadFrom(fwDataApi) : null;
                    await ImportProject(crdtApi, fwDataApi, fwDataApi.EntryCount);
                    if (fieldWorksData is null) return;
                    var changes = await provider.GetRequiredService<FieldWorksDataService>().Store(fieldWorksData);
                    logger.LogInformation("Imported the FieldWorks data with {Count} changes", changes);
                }));
            var timeSpent = Stopwatch.GetElapsedTime(startTime);
            logger.LogInformation("Import of {ProjectName} complete, took {TimeSpend}",
                fwDataProject.Name,
                timeSpent.Humanize(2));
            return harmonyProject;
        }
        catch
        {
            logger.LogError("Import of {ProjectName} failed, deleting project", fwDataProject.Name);
            throw;
        }
    }

    public async Task ImportProject(IMiniLcmApi importTo, IMiniLcmReadApi importFrom, int entryCount)
    {
        using var activity = FwLiteProjectSyncActivitySource.Value.StartActivity();
        logger.LogInformation("Importing {Count} entries", entryCount);
        // ResumableImportApi dedupes creates by object Id so a crashed import can be re-run; it wraps the
        // destination, so every write ProjectImporter makes goes through it.
        var resumableImportTo = new ResumableImportApi(importTo);
        await projectImporter.ImportProject(resumableImportTo, await importFrom.TakeProjectSnapshot());

        activity?.SetTag("app.import.entries", entryCount);
        logger.LogInformation("Imported {Count} entries", entryCount);
    }
}
