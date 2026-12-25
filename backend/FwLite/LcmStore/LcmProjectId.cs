using SIL.LCModel;

namespace LcmStore;

/// <summary>Names an LCM project in a CRDT database to liblcm.</summary>
/// <param name="projectFolder">Where liblcm keeps the files that aren't in the database, such as writing systems and pictures.</param>
internal sealed class LcmProjectId(string name, string dbPath, string projectFolder) : IProjectIdentifier
{
    public string Name => name;
    public string UiName => name;
    public string ProjectFolder => projectFolder;
    public string Handle => dbPath;
    public string PipeHandle => dbPath;
    public BackendProviderType Type => BackendProviderType.kExternalStore;

    public string Path
    {
        get => dbPath;
        // liblcm takes this as a rename that failed, and goes on with the old name.
        set
        {
            if (value != dbPath) throw new IOException("A project in a CRDT database can't be renamed by liblcm");
        }
    }
}
