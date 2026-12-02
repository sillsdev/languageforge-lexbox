using AppAny.Quartz.EntityFrameworkCore.Migrations;
using AppAny.Quartz.EntityFrameworkCore.Migrations.PostgreSQL;
using CrystalQuartz.Application;
using CrystalQuartz.Application.Startup;
using CrystalQuartz.AspNetCore;
using LexBoxApi.Jobs;
using LexData;
using LexData.Configuration;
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
