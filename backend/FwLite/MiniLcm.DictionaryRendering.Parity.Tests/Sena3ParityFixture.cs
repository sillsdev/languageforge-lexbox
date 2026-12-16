using FwDataMiniLcmBridge;
using FwDataMiniLcmBridge.Api;
using FwDataMiniLcmBridge.Tests.Fixtures;
using FwLiteProjectSync.Tests.Fixtures;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SIL.IO;

namespace MiniLcm.DictionaryRendering.Parity.Tests;

/// <summary>
/// A fresh copy of Sena 3, opened once with liblcm. FLEx's generator reads its <see cref="FwDataMiniLcmApi.Cache"/>
/// and MiniLcm's renderer reads the <see cref="Api"/> on top of it, so both see the same data.
/// </summary>
public class Sena3ParityFixture : IAsyncLifetime
{
    private ServiceProvider _services = null!;
    private FwDataProject _project = null!;
    public FwDataMiniLcmApi Api { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        _services = new ServiceCollection().AddTestFwDataBridge(mockProjectLoader: false).BuildServiceProvider();
        var projectsFolder = _services.GetRequiredService<IOptions<FwDataBridgeConfig>>().Value.ProjectsFolder;
        _project = new FwDataProject("sena-3-parity-" + Guid.NewGuid().ToString("N"), projectsFolder);
        DirectoryHelper.Copy(await Sena3Fixture.DownloadSena3(), _project.ProjectFolder);
        File.Move(Path.Combine(_project.ProjectFolder, "sena-3.fwdata"), _project.FilePath);
        Api = _services.GetRequiredService<FwDataFactory>().GetFwDataMiniLcmApi(_project, saveOnDispose: false);
    }

    public async Task DisposeAsync()
    {
        Api.Dispose();
        await _services.DisposeAsync();
        Directory.Delete(_project.ProjectFolder, true);
    }
}
