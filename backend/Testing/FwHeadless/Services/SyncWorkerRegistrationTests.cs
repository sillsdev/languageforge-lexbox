using FwHeadless;
using FwHeadless.Services;
using LexData;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using WebServiceDefaults;

namespace Testing.FwHeadless.Services;

public class SyncWorkerRegistrationTests
{
    /// <summary>
    /// <see cref="SyncHostedService"/> makes the worker before it opens a project, so none of its services may need one.
    /// <see cref="SyncWorkerTestHarness"/> can't tell, because it mocks most of them.
    /// </summary>
    [Fact]
    public async Task SyncWorkerCanBeMadeBeforeAProjectIsOpen()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.AddServiceDefaults("test");
        builder.Services.AddFwHeadless().Configure<FwHeadlessConfig>(config =>
        {
            config.LexboxUrl = "http://localhost/";
            config.LexboxUsername = "admin";
            config.LexboxPassword = "pass";
            config.ProjectStorageRoot = Path.GetFullPath("not-used");
            config.MediaFileAuthority = "localhost";
        });
        builder.Services.AddDbContext<LexBoxDbContext>(options => options.UseNpgsql("Host=not-used"));
        await using var services = builder.Services.BuildServiceProvider();
        await using var scope = services.CreateAsyncScope();

        var make = () => ActivatorUtilities.CreateInstance<SyncWorker>(scope.ServiceProvider, Guid.NewGuid());

        make.Should().NotThrow();
    }
}
