using MiniLcm.Models;

namespace MiniLcm.Project;

public interface IProjectProvider
{
    ProjectDataFormat DataFormat { get; }
    IEnumerable<IProjectIdentifier> ListProjects();
    IProjectIdentifier? GetProject(string name);
    ValueTask<IMiniLcmApi> OpenProject(IProjectIdentifier project, IServiceProvider serviceProvider, bool saveChangesOnDispose = true);

    /// <summary>
    /// Called when a user closes the project. Frees what is held in memory for it (possibly later, in the background),
    /// unless something else still has it open.
    /// </summary>
    ValueTask CloseProjectIfUnused(IProjectIdentifier project);
}
