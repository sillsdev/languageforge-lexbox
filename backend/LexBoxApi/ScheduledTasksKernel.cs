using System.Data.Common;
using AppAny.Quartz.EntityFrameworkCore.Migrations;
using AppAny.Quartz.EntityFrameworkCore.Migrations.PostgreSQL;
using CrystalQuartz.Application;
using CrystalQuartz.Application.Startup;
using CrystalQuartz.AspNetCore;
using LexBoxApi.Jobs;
using LexData;
using LexData.Configuration;
using Npgsql;
using Quartz;
using Quartz.AspNetCore;
using Quartz.Impl.AdoJobStore;

namespace LexBoxApi;

public static class ScheduledTasksKernel
{
    public static void AddScheduledTasks(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetSection(nameof(DbConfig))
            .GetValue<string>(nameof(DbConfig.LexBoxConnectionString));
        ArgumentNullException.ThrowIfNull(connectionString);
        const string tablePrefix = "quartz." + AdoConstants.DefaultTablePrefix;
        //own data source so the scheduler's constant polling of its tables stays out of our telemetry
        services.AddSingleton<DbDataSource>(_ => new NpgsqlDataSourceBuilder(connectionString)
            .ConfigureTracing(tracing => tracing.ConfigureCommandFilter(command => !command.CommandText.Contains(tablePrefix)))
            .Build());
        services.AddQuartz(q =>
        {
            q.AddDataSourceProvider();
            q.UsePersistentStore(options =>
            {
                options.UseProperties = true;
                options.UseSystemTextJsonSerializer();
                options.UsePostgres(dbOptions =>
                {
                    dbOptions.UseDataSourceConnectionProvider();
                    dbOptions.TablePrefix = tablePrefix;
                });
            });

            //Setup jobs
            q.AddJob<CleanupResetBackupJob>(CleanupResetBackupJob.Key);
            q.AddJob<DeleteTempDirectoryJob>(DeleteTempDirectoryJob.Key, j => j.StoreDurably());
            q.AddJob<UpdateProjectMetadataJob>(UpdateProjectMetadataJob.Key, j => j.StoreDurably());
            q.AddJob<RetryEmailJob>(RetryEmailJob.Key, j => j.StoreDurably());
            // RequestRecovery: rerun a creation that was interrupted by LexBox stopping, rather than leave the
            // project marked as being initialised forever. The job is written to be safe to rerun.
            q.AddJob<InitFwDataProjectJob>(InitFwDataProjectJob.Key, j => j.StoreDurably().RequestRecovery());
            q.AddTrigger(opts => opts.ForJob(CleanupResetBackupJob.Key)
                .WithIdentity("WeeklyCleanupTrigger")
                //every sunday at 2am
                .WithCronSchedule("0 0 2 ? * 1", builder => builder.WithMisfireHandlingInstructionFireAndProceed()));
        });
        services.AddQuartzServer();
    }

    public static IEndpointConventionBuilder MapQuartzUI(this IEndpointRouteBuilder endpoints, string path)
    {
        var options = new CrystalQuartzOptions().ToRuntimeOptions(SchedulerEngineProviders.SchedulerEngineResolvers,
            ".NET Standard 2.1");
        //using this instead of the default UseCrystalQuartz so that we can apply auth to it.
        return endpoints.Map(path,
            async context =>
            {
                await new CrystalQuartzPanelMiddleware(null,
                    new SchedulerProvider(context.RequestServices.GetRequiredService<ISchedulerFactory>()),
                    options
                ).Invoke(context);
            });
    }
}
