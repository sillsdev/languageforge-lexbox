using AppAny.Quartz.EntityFrameworkCore.Migrations;
using AppAny.Quartz.EntityFrameworkCore.Migrations.PostgreSQL;
using LexBoxApi.Auth;
using LexBoxApi.Auth.Attributes;
using LexBoxApi.Jobs;
using LexData;
using LexData.Configuration;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Quartz;
using Quartz.Impl.AdoJobStore;

namespace LexBoxApi;

public static class ScheduledTasksKernel
{
    public static void AddScheduledTasks(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddQuartz(q =>
        {
            q.UsePersistentStore(options =>
            {
                options.ConfigureStore(store =>
                {
                    store.StoreJobDataAsStrings = true;
                    store.TablePrefix = "quartz." + AdoConstants.DefaultTablePrefix;
                });
                options.UseSystemTextJsonSerializer();
                var connectionString = configuration.GetSection(nameof(DbConfig))
                    .GetValue<string>(nameof(DbConfig.LexBoxConnectionString));
                ArgumentNullException.ThrowIfNull(connectionString);
                options.UsePostgres(dbOptions =>
                {
                    dbOptions.ConnectionString = connectionString;
                });
            });

            //Setup jobs
            q.AddJob<CleanupResetBackupJob>(j => j.WithIdentity(CleanupResetBackupJob.Key));
            q.AddJob<DeleteTempDirectoryJob>(j => j.WithIdentity(DeleteTempDirectoryJob.Key).StoreDurably());
            q.AddJob<UpdateProjectMetadataJob>(j => j.WithIdentity(UpdateProjectMetadataJob.Key).StoreDurably());
            q.AddJob<RetryEmailJob>(j => j.WithIdentity(RetryEmailJob.Key).StoreDurably());
            // RequestRecovery: rerun a creation that was interrupted by LexBox stopping, rather than leave the
            // project marked as being initialised forever. The job is written to be safe to rerun.
            q.AddJob<InitFwDataProjectJob>(j => j.WithIdentity(InitFwDataProjectJob.Key).StoreDurably().RequestRecovery());
            q.AddTrigger(opts => opts.ForJob(CleanupResetBackupJob.Key)
                .WithIdentity("WeeklyCleanupTrigger")
                //every sunday at 2am
                .WithCronSchedule("0 0 2 ? * 1", builder => builder.WithMisfireInstruction(CronTriggerMisfireInstruction.FireAndProceed)));
        });
        services.AddQuartzHostedService();
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<CircuitHandler, DashboardCircuitExpiryHandler>();
        services.AddQuartzDashboard(options =>
        {
            // Also covers the Blazor circuit and hub, which RequireAuthorization on the mapping may not reach
            options.AuthorizationPolicy = AdminRequiredAttribute.PolicyName;
            options.IsJobTypeAllowed = typeName => typeName.StartsWith(typeof(LexJob).Namespace + ".", StringComparison.Ordinal);
        });
    }

    public static IEndpointConventionBuilder MapQuartzUI(this IEndpointRouteBuilder endpoints, string path)
    {
        return endpoints.MapQuartzDashboard(path).RequireAuthorization(new AdminRequiredAttribute());
    }
}
