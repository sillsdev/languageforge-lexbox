using FwDataMiniLcmBridge.LcmUtils;
using Microsoft.Extensions.Options;
using MiniLcm;
using MiniLcm.Models;
using MiniLcm.Project;

namespace FwDataMiniLcmBridge;

public class FieldWorksProjectList(IOptions<FwDataBridgeConfig> config, FwDataFactory fwDataFactory) : IProjectProvider
{
    public ProjectDataFormat DataFormat => ProjectDataFormat.FwData;
    protected readonly IOptions<FwDataBridgeConfig> _config = config;
    IEnumerable<IProjectIdentifier> IProjectProvider.ListProjects()
    {
        return EnumerateProjects();
    }

    IProjectIdentifier? IProjectProvider.GetProject(string name)
    {
        return GetProject(name);
    }

    public virtual IEnumerable<IProjectIdentifier> EnumerateProjects()
    {
        if (!Directory.Exists(_config.Value.ProjectsFolder)) Directory.CreateDirectory(_config.Value.ProjectsFolder);
        foreach (var directory in Directory.EnumerateDirectories(_config.Value.ProjectsFolder))
        {
            var projectName = Path.GetFileName(directory);
            if (string.IsNullOrEmpty(projectName)) continue;
            if (!File.Exists(Path.Combine(directory, projectName + ".fwdata"))) continue;
            yield return new FwDataProject(projectName, _config.Value.ProjectsFolder);
        }
    }

    public virtual FwDataProject? GetProject(string name)
    {
        return EnumerateProjects().OfType<FwDataProject>().FirstOrDefault(p => p.Name == name);
    }

    ValueTask<IMiniLcmApi> IProjectProvider.OpenProject(IProjectIdentifier project, IServiceProvider serviceProvider, bool saveChangesOnDispose)
    {
        return ValueTask.FromResult(OpenProject(project, saveChangesOnDispose));
    }

    public IMiniLcmApi OpenProject(IProjectIdentifier project, bool saveOnDispose = true)
    {
        if (project is not FwDataProject fwDataProject) throw new ArgumentException("Project is not a fwdata project");
        return fwDataFactory.GetFwDataMiniLcmApi(fwDataProject, saveOnDispose);
    }

    // Long enough for a write that was still running when the user closed the project to finish,
    // and for a quick close-and-reopen to keep the loaded project.
    public static readonly TimeSpan CloseUnusedProjectDelay = TimeSpan.FromSeconds(30);

    ValueTask IProjectProvider.CloseProjectIfUnused(IProjectIdentifier project)
    {
        if (project is not FwDataProject fwDataProject) throw new ArgumentException("Project is not a fwdata project");
        // In the background: the caller shouldn't wait out the delay. It never throws.
        _ = fwDataFactory.CloseProjectIfUnusedAsync(fwDataProject, CloseUnusedProjectDelay);
        return ValueTask.CompletedTask;
    }

    public IMiniLcmApi OpenProject(string name, bool saveOnDispose = true)
    {
        return OpenProject(GetProject(name) ?? throw new ArgumentException("Project not found"), saveOnDispose);
    }
}
