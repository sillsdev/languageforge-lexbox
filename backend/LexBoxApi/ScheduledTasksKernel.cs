using System.Data.Common;
using AppAny.Quartz.EntityFrameworkCore.Migrations;
using AppAny.Quartz.EntityFrameworkCore.Migrations.PostgreSQL;
using LexBoxApi.Auth;
using LexBoxApi.Auth.Attributes;
using LexBoxApi.Jobs;
using LexData;
using LexData.Configuration;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Quartz;
using Quartz.Impl.AdoJobStore;

namespace LexBoxApi;

public static class ScheduledTasksKernel
{
    private const string QuartzDataSourceKey = "quartz";

    public static void AddScheduledTasks(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetSection(nameof(DbConfig))
            .GetValue<string>(nameof(DbConfig.LexBoxConnectionString));
        ArgumentNullException.ThrowIfNull(connectionString);
        const string tablePrefix = "quartz." + AdoConstants.DefaultTablePrefix;
        //own data source so the scheduler's constant polling of its tables stays out of our telemetry
        services.AddKeyedSingleton<DbDataSource>(QuartzDataSourceKey, (_, _) => new NpgsqlDataSourceBuilder(connectionString)
            .ConfigureTracing(tracing => tracing.ConfigureCommandFilter(command => !command.CommandText.Contains(tablePrefix)))
            .Build());
        services.AddQuartz(q =>
        {
            q.UsePersistentStore(options =>
            {
                options.ConfigureStore(store =>
                {
                    store.StoreJobDataAsStrings = true;
                    store.TablePrefix = tablePrefix;
                });
                options.UseSystemTextJsonSerializer();
                options.UsePostgres(dbOptions =>
                {
                    dbOptions.DataSourceServiceKey = QuartzDataSourceKey;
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
        services.AddHealthChecks().AddQuartz();
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<CircuitHandler, DashboardCircuitExpiryHandler>();
        services.AddQuartzDashboard(options =>
        {
            // Applies the admin policy to the dashboard's Blazor circuit and static assets as well as its pages
            options.AuthorizationPolicy = AdminRequiredAttribute.PolicyName;
            options.IsJobTypeAllowed = typeName => typeName.StartsWith(typeof(LexJob).Namespace + ".", StringComparison.Ordinal);
        });
    }
}
