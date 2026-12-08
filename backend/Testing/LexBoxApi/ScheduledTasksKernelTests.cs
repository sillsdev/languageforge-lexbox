using FluentAssertions;
using LexBoxApi;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace Testing.LexBoxApi;

public class ScheduledTasksKernelTests
{
    [Fact]
    public void SchedulerHealthCheckIsPartOfTheAliveProbe()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["DbConfig:LexBoxConnectionString"] = "Host=localhost;Database=unused" })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScheduledTasks(configuration);
        using var provider = services.BuildServiceProvider();

        var registrations = provider.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations;

        // /api/alive runs every check that isn't tagged "hg"
        registrations.Should().Contain(r => r.Name.StartsWith("quartz-scheduler") && !r.Tags.Contains("hg"));
    }
}
