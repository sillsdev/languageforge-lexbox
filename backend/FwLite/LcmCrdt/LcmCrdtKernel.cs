using MiniLcm.Models.FieldWorks;
using MiniLcm.Models.Lcm;
using LcmCrdt.FieldWorks;
using System.Globalization;
using LcmCrdt.LocalSync;
using System.Linq.Expressions;
using System.Text.Encodings.Web;
using System.Text.Json;
using MiniLcm.Media;
using SIL.Harmony;
using SIL.Harmony.Config;
using SIL.Harmony.Linq2db;
using SIL.Harmony.Core;
using SIL.Harmony.Changes;
using SIL.Harmony.Db;
using LcmCrdt.Changes;
using LcmCrdt.Changes.CustomJsonPatches;
using LcmCrdt.Changes.Comments;
using LcmCrdt.Changes.Entries;
using LcmCrdt.Changes.ExampleSentences;
using LcmCrdt.Data;
using LcmCrdt.Objects;
using LcmCrdt.RemoteSync;
using LinqToDB;
using LinqToDB.Data;
using LinqToDB.EntityFrameworkCore;
using LinqToDB.Extensions.Logging;
using LinqToDB.Mapping;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MiniLcm.Filtering;
using MiniLcm.Import;
using MiniLcm.Project;
using MiniLcm.Validators;
using Refit;
using MiniLcm.Culture;
using LcmCrdt.Culture;
using LcmCrdt.FullTextSearch;
using LcmCrdt.MediaServer;
using LcmCrdt.Project;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System.Text.Json.Serialization.Metadata;
using LcmCrdt.Harmony;
using LcmCrdt.MiniLcmImp;
using MiniLcm.Media;

namespace LcmCrdt;

public static class LcmCrdtKernel
{
    public static IServiceCollection AddLcmCrdtClient(this IServiceCollection services)
    {
        services.AddLcmCrdtClientCore();
        services.AddScoped<UpdateEntrySearchTableInterceptor>();
        // Also expose it as a Harmony projected-entity interceptor so CRDT projection writes (which use
        // raw SQL and bypass EF change tracking) keep the FTS search table in sync. Same scoped instance.
        services.AddScoped<IProjectedEntityInterceptor>(sp => sp.GetRequiredService<UpdateEntrySearchTableInterceptor>());
        services.AddScoped<EntrySearchServiceFactory>();
        return services;
    }

    public static IServiceCollection AddLcmCrdtClientCore(this IServiceCollection services)
    {
        AvoidTrimming();
        LinqToDBForEFTools.Initialize();


        services.AddMemoryCache();
        services.AddSingleton<IMiniLcmCultureProvider, LcmCrdtCultureProvider>();
        services.AddSingleton<IWritingSystemCollatorProvider, WritingSystemCollatorProvider>();
        services.AddSingleton<ProjectImporter>();
        services.AddScoped<SnapshotAtCommitService>();
        services.AddSingleton<SetupCollationInterceptor>();
        // Expose it as a Harmony projected-entity interceptor so CRDT writing-system changes (raw-SQL
        // projection, no EF change tracking) invalidate the cached writing-system lists used for collations.
        services.AddSingleton<IProjectedEntityInterceptor>(sp => sp.GetRequiredService<SetupCollationInterceptor>());
        services.AddScoped<ScopeTransaction>();
        services.AddDbContextFactory<LcmCrdtDbContext, LcmCrdtDbContextFactory>(ConfigureDbOptions, ServiceLifetime.Scoped);
        services.RemoveAll<LcmCrdtDbContext>();//we don't want to be able to inject these directly as they will leak.
        services.AddOptions<LcmCrdtConfig>().BindConfiguration("LcmCrdt");

        services.AddCrdtDataDbFactory<LcmCrdtDbContext>(
            config => ConfigureCrdt(config, false)//don't add remote resources because they are added in AddCrdtRemoteResources
        );
        services.AddCrdtRemoteResources<LcmFileMetadata>();
        services.AddOptions<HarmonyConfig>().PostConfigure((HarmonyConfig harmonyConfig, IOptions<LcmCrdtConfig> lcmConfig) =>
        {
            harmonyConfig.LocalResourceCachePath = lcmConfig.Value.LocalResourceCachePath();
            // iOS reassigns the app container path on every update or reinstall, so an absolute LocalPath goes stale
            // while the cached file moves with the app (#2693). Harmony resolves relative rows against the cache path.
            harmonyConfig.StoreLocalResourcePathsRelativeToCache = true;
        });
        services.AddScoped<IMiniLcmApi, CrdtMiniLcmApi>();
        services.AddScoped<HarmonyChangeWriter>();

        services.AddScoped<CrdtWritingSystemApi>();
        services.AddScoped<CrdtSemanticDomainsApi>();
        services.AddScoped<CrdtPublicationApi>();
        services.AddScoped<CrdtComplexFormComponentApi>();
        services.AddScoped<CrdtMorphTypeApi>();
        services.AddScoped<CrdtPartsOfSpeechApi>();
        services.AddScoped<CrdtComplexFormTypesApi>();
        services.AddScoped<CrdtEntryApi>();
        services.AddScoped<CrdtSenseApi>();
        services.AddScoped<CrdtExampleSentenceApi>();
        services.AddScoped<CrdtPictureApi>();
        services.AddScoped<CrdtMediaApi>();
        services.AddScoped<CrdtCustomViewApi>();
        services.AddScoped<CrdtCommentApi>();
        services.AddScoped<CrdtPluginApi>();
        services.AddScoped<FieldWorksDataService>();

        services.AddScoped<CommitMetadataInterceptor>();
        services.AddScoped<MiniLcmRepositoryFactory>();
        services.AddMiniLcmValidators();
        services.AddSingleton<ProjectDataCache>();
        services.AddScoped<CurrentProjectService>();
        services.AddScoped<HistoryService>();
        services.AddScoped<LocalCommentReadStatusService>();
        services.AddScoped<LcmMediaService>();
        services.AddScoped<SyncRepository>();
        services.AddScoped<ProjectIdentityService>();
        services.AddScoped<CurrentAuthorService>();
        services.TryAddSingleton<ILocalAuthorProvider, NoLocalAuthorProvider>();
        services.AddSingleton<CrdtProjectsService>();
        services.AddSingleton<IProjectProvider>(s => s.GetRequiredService<CrdtProjectsService>());

        services.AddHttpClient();
        services.AddSingleton(provider => new RefitSettings
        {
            ContentSerializer = new SystemTextJsonContentSerializer(
                provider.GetRequiredService<IOptions<HarmonyConfig>>().Value.MakeLcmCrdtSyncJsonOptions())
        });
        services.AddSingleton<CrdtHttpSyncService>();
        services.AddSingleton<IRefitHttpServiceFactory, RefitHttpServiceFactory>();
        return services;
    }

    // DynamicDependency prevents the trimmer from removing ClearAllPools (used by LinqToDB via reflection)
    // without actually calling it — ClearAllPools() clears ALL pools globally and breaks parallel tests.
    [System.Diagnostics.CodeAnalysis.DynamicDependency(nameof(SqliteConnection.ClearAllPools), typeof(SqliteConnection))]
    private static void AvoidTrimming()
    {
    }

    /// <summary>
    /// Pools are keyed by the exact connection string, so clearing a project's pool must use this string too:
    /// the builder quotes a path with a space, so a hand-built string would name a different (empty) pool.
    /// </summary>
    public static string DbConnectionString(string dbPath) =>
        new SqliteConnectionStringBuilder { DataSource = dbPath }.ConnectionString;

    public static void ConfigureDbOptions(IServiceProvider provider, DbContextOptionsBuilder builder)
    {
        var projectContext = provider.GetRequiredService<CurrentProjectService>();
        projectContext.ValidateProjectScope();
#if DEBUG
        builder.EnableSensitiveDataLogging();
#endif
        builder.EnableDetailedErrors();
        if (OperatingSystem.IsAndroid())
        {
            // Sometimes Android can throw a pending model changes warning, even though no changes are
            // detected on Windows/Desktop. Something to do with how it's compiled/what gets lost/trimmed when compiling.
            // When that happens it can be challenging to figure out what the reason is, but it can also be critical.
            // One strategy is to uncomment the lines below, so that the warning is reduced to a log
            // instead of a throw, so that the app will at least run.
            // Then exercise every aspect of the new model and look for root-cause exceptions.
            // E.g. property nullability might get lost/mishandeled.

            // Using a compiled model is potentially the correct long-term path to more explicitly prevent discrepencies like this. 🤷

            // builder.ConfigureWarnings(w =>
            //     w.Log(RelationalEventId.PendingModelChangesWarning));
        }
        builder.UseSqlite(DbConnectionString(projectContext.Project.DbPath))
            .UseLinqToDbCrdt(provider)
            .UseLinqToDB(optionsBuilder =>
            {
                // Extend the mapping schema UseLinqToDbCrdt (above) registered: it configures Harmony's
                // Commit.HybridDateTime.DateTime UTC conversion there, and a fresh schema would shadow it,
                // making linq2db read commit timestamps in local time (issue #2092). A null schema means
                // that invariant broke, so fail loudly rather than silently regressing.
                var mappingSchema = optionsBuilder.DbContextOptions.GetLinqToDBOptions()?.ConnectionOptions.MappingSchema
                    ?? throw new InvalidOperationException(
                        "linq2db mapping schema was not registered by UseLinqToDbCrdt; Harmony's Commit UTC conversion would be missing (issue #2092).");
                new FluentMappingBuilder(mappingSchema)
                    .HasAttribute(
                        ((Func<string?, string, TextComparison, CompareOptions, bool>)TextFilter.Matches).Method,
                        new Sql.ExpressionAttribute(CustomSqliteFunctionInterceptor.MatchesTextFunction + "({0}, {1}, {2}, {3})"))
                    .Entity<Sense>().Property(s => s.SemanticDomains).IsExpression(SenseSemanticDomainsExpression(), isColumn: false)
                    .Entity<Entry>().Property(e => e.PublishIn).IsExpression(EntryPublishInExpression(), isColumn: false)
                    .Entity<Entry>().Association(e => e.QueryMorphType(), e => e.MorphType, m => m!.Kind)
                    .Entity<Entry>().Association(e => EntryQueryHelpers.QueryCommentThreads(e), (e, ct) => e.Id == ct.SubjectId && ct.SubjectType == SubjectType.Entry)
                    .Entity<Entry>().Association(e => EntryQueryHelpers.QueryOpenCommentThreads(e), (e, ct) => e.Id == ct.SubjectId && ct.SubjectType == SubjectType.Entry && ct.Status == ThreadStatus.Open)
                    //QueryEntryUnreadComments is needed because otherwise we need to chain QueryCommentThreads and QueryThreadsUnreadComments, which doesn't work in Gridify
                    .Entity<Entry>().Association(e => EntryQueryHelpers.QueryEntryUnreadComments(e), (e, context) => context.GetTable<CommentThread>().Where(ct => ct.SubjectType == SubjectType.Entry && ct.SubjectId == e.Id)
                        .SelectMany(ct => EntryQueryHelpers.QueryThreadsUnreadComments(ct)))
                    .Entity<CommentThread>().Association(c => EntryQueryHelpers.QueryThreadsUnreadComments(c), c => c.Id, uc => uc.CommentThreadId)
                    .Entity<ComplexFormComponent>().Association(c => EntryQueryHelpers.QueryComponentEntry(c), c => c.ComponentEntryId, e => e!.Id)
                    .Entity<ComplexFormComponent>().Association(c => EntryQueryHelpers.QueryComponentSense(c), c => c.ComponentSenseId, s => s!.Id)
                    .Entity<ComplexFormComponent>().Association(c => EntryQueryHelpers.QueryComplexFormEntry(c), c => c.ComplexFormEntryId, e => e!.Id)
                    .Entity<ComplexFormComponent>().Property(c => c.ComponentHeadword).IsExpression(c => EntryQueryHelpers.QueryComponentEntry(c)!.QueryHeadwordWithTokens(EntryQueryHelpers.DefaultWritingSystem(WritingSystemType.Vernacular)), isColumn: true, alias: "componentHeadword")
                    .Entity<ComplexFormComponent>().Property(c => c.ComplexFormHeadword).IsExpression(c => EntryQueryHelpers.QueryComplexFormEntry(c)!.QueryHeadwordWithTokens(EntryQueryHelpers.DefaultWritingSystem(WritingSystemType.Vernacular)), isColumn: true, alias: "complexFormHeadword")
                    .Entity<RichString>().Member(r => r.GetPlainText()).IsExpression(r => Json.GetPlainText(r))
                    .Entity<Guid>().Member(g => g.ToString()).IsExpression(g => Json.ToString(g))
                    .Build();
                mappingSchema.SetConvertExpression((WritingSystemId id) =>
                    new DataParameter { Value = id.Code, DataType = DataType.Text });
                optionsBuilder.AddCustomOptions(options => options.UseSQLite());

                // Register read-relevant interceptors for LinqToDB
                var sqliteFunctionInterceptor = new CustomSqliteFunctionInterceptor();
                var collationInterceptor = provider.GetRequiredService<SetupCollationInterceptor>();
                optionsBuilder.AddInterceptor(sqliteFunctionInterceptor);
                optionsBuilder.AddInterceptor(collationInterceptor);

                var loggerFactory = provider.GetService<ILoggerFactory>();
                if (loggerFactory is not null)
                    optionsBuilder.AddCustomOptions(dataOptions => dataOptions.UseLoggerFactory(loggerFactory));
            });

        // Register interceptors for EF Core
        builder.AddInterceptors(new CustomSqliteFunctionInterceptor(), provider.GetRequiredService<SetupCollationInterceptor>());

        // UpdateEntrySearchTableInterceptor is write-only (updates FTS table), so only register with EF Core
        var updateSearchTableInterceptor = provider.GetService<UpdateEntrySearchTableInterceptor>();
        if (updateSearchTableInterceptor is not null)
            builder.AddInterceptors(updateSearchTableInterceptor);
    }

    private static Expression<Func<Sense, IQueryable<SemanticDomain>>> SenseSemanticDomainsExpression()
    {
        //using Sql.Property, otherwise if we used `s.SemanticDomains` again it would be recursively rewritten
        return s => Json.Query(Sql.Property<IList<SemanticDomain>>(s, nameof(Sense.SemanticDomains)));
    }

    private static Expression<Func<Entry, IQueryable<Publication>>> EntryPublishInExpression()
    {
        //using Sql.Property, otherwise if we used `e.PublishIn` again it would be recursively rewritten
        return e => Json.Query(Sql.Property<IList<Publication>>(e, nameof(Entry.PublishIn)));
    }

    /// <summary>For columns with XML in them, see <see cref="LcmTextsConverter"/>.</summary>
    private static readonly JsonSerializerOptions UnescapedJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static void ConfigureCrdt(HarmonyConfig config, bool addRemoteResourceEntity = true)
    {
        config.EnableProjectedTables = true;
        config.ObjectTypeListBuilder
            .CustomAdapter<IObjectWithId, MiniLcmCrdtAdapter>()
            .Add<Entry>(builder =>
            {
                builder.HasMany(e => e.Components)
                    .WithOne()
                    .HasPrincipalKey(entry => entry.Id)
                    .HasForeignKey(c => c.ComplexFormEntryId)
                    .OnDelete(DeleteBehavior.Cascade);
                builder.HasMany(e => e.ComplexForms)
                    .WithOne()
                    .HasPrincipalKey(entry => entry.Id)
                    .HasForeignKey(c => c.ComponentEntryId)
                    .OnDelete(DeleteBehavior.Cascade);
                builder
                    .Property(e => e.ComplexFormTypes)
                    .HasColumnType("jsonb")
                    .HasConversion(list => JsonSerializer.Serialize(list, (JsonSerializerOptions?)null),
                        json => JsonSerializer.Deserialize<List<ComplexFormType>>(json,
                            (JsonSerializerOptions?)null) ?? new());
                builder
                    .Property(e => e.PublishIn)
                    .HasColumnType("jsonb")
                    .HasConversion(list => JsonSerializer.Serialize(list, (JsonSerializerOptions?)null),
                        json => string.IsNullOrWhiteSpace(json) ? new() : JsonSerializer.Deserialize<List<Publication>>(json,
                                (JsonSerializerOptions?)null) ?? new());
                HasDetails(builder.Property(e => e.Details));
            })
            .Add<Sense>(builder =>
            {
                builder.HasMany<ComplexFormComponent>()
                    .WithOne()
                    .HasForeignKey(c => c.ComponentSenseId)
                    .OnDelete(DeleteBehavior.Cascade);
                builder.HasOne<Entry>()
                    .WithMany(e => e.Senses)
                    .HasForeignKey(sense => sense.EntryId);
                builder.HasOne<PartOfSpeech>(sense => sense.PartOfSpeech)
                    .WithMany()
                    .HasForeignKey(sense => sense.PartOfSpeechId)
                    .OnDelete(DeleteBehavior.SetNull);
                builder.Property(s => s.SemanticDomains)
                    .HasColumnType("jsonb")
                    .HasConversion(list => JsonSerializer.Serialize(list, (JsonSerializerOptions?)null),
                        json => JsonSerializer.Deserialize<List<SemanticDomain>>(json, (JsonSerializerOptions?)null) ?? new());
                builder.Property(s => s.Pictures)
                    .HasColumnType("jsonb")
                    .HasConversion(list => JsonSerializer.Serialize(list, (JsonSerializerOptions?)null),
                        json => string.IsNullOrEmpty(json) ? new() : JsonSerializer.Deserialize<List<Picture>>(json, (JsonSerializerOptions?)null) ?? new());
                HasDetails(builder.Property(s => s.Details));
            })
            .Add<GrammaticalInfo>(builder => ConfigureLcmEntity<GrammaticalInfo, GrammaticalInfoDetails>(builder))
            .Add<Allomorph>(builder => ConfigureLcmEntity<Allomorph, AllomorphDetails>(builder))
            .Add<EntryReference>(builder => ConfigureLcmEntity<EntryReference, EntryReferenceDetails>(builder))
            .Add<Etymology>(builder => ConfigureLcmEntity<Etymology, EtymologyDetails>(builder))
            .Add<Pronunciation>(builder => ConfigureLcmEntity<Pronunciation, PronunciationDetails>(builder))
            .Add<PronunciationMedia>(builder => ConfigureLcmEntity<PronunciationMedia, PronunciationMediaDetails>(builder))
            .Add<ExtendedNote>(builder => ConfigureLcmEntity<ExtendedNote, ExtendedNoteDetails>(builder))
            .Add<ExtendedNoteExample>(builder => ConfigureLcmEntity<ExtendedNoteExample, ExtendedNoteExampleDetails>(builder).HasIndex(e => e.ObjectId))
            .Add<ListItem>(builder => ConfigureLcmEntity<ListItem, ListItemDetails>(builder).HasIndex(e => e.ObjectId))
            .Add<ItemList>(builder => ConfigureLcmEntity<ItemList, ItemListDetails>(builder))
            .Add<LexicalRelation>(builder => ConfigureLcmEntity<LexicalRelation, LexicalRelationDetails>(builder))
            .Add<ReversalIndex>(builder => ConfigureLcmEntity<ReversalIndex, ReversalIndexDetails>(builder))
            .Add<ReversalEntry>(builder => ConfigureLcmEntity<ReversalEntry, ReversalEntryDetails>(builder))
            .Add<LinkedFile>(builder => ConfigureLcmEntity<LinkedFile, LinkedFileDetails>(builder))
            .Add<LinkedFileFolder>(builder => ConfigureLcmEntity<LinkedFileFolder, LinkedFileFolderDetails>(builder))
            .Add<NotebookRecord>(builder => ConfigureLcmEntity<NotebookRecord, NotebookRecordDetails>(builder))
            .Add<NotebookParticipants>(builder => ConfigureLcmEntity<NotebookParticipants, NotebookParticipantsDetails>(builder))
            .Add<ExampleSentence>(builder =>
            {
                builder.HasOne<Sense>()
                    .WithMany(s => s.ExampleSentences)
                    .HasForeignKey(e => e.SenseId);
                builder.Property(s => s.Translations)
                    .HasColumnType("jsonb")
                    .HasConversion(list => JsonSerializer.Serialize(list, (JsonSerializerOptions?)null),
                        json => DeserializeTranslations(json));
                HasDetails(builder.Property(e => e.Details));
            })
            .Add<WritingSystem>(builder =>
            {
                builder.HasIndex(ws => new { ws.WsId, ws.Type }).IsUnique();
                builder.Property(w => w.Exemplars)
                    .HasColumnType("jsonb")
                    .HasConversion(list => JsonSerializer.Serialize(list, (JsonSerializerOptions?)null),
                        json => JsonSerializer.Deserialize<string[]>(json, (JsonSerializerOptions?)null) ??
                                Array.Empty<string>());
            })
            .Add<PartOfSpeech>()
            .Add<Publication>()
            .Add<SemanticDomain>()
            .Add<ComplexFormType>()
            .Add<CustomView>(builder =>
            {
                builder.Property(v => v.EntryFields)
                    .HasColumnType("jsonb")
                    .HasConversion(
                        list => JsonSerializer.Serialize(list, (JsonSerializerOptions?)null),
                        json => JsonSerializer.Deserialize<ViewField[]>(json, (JsonSerializerOptions?)null) ?? Array.Empty<ViewField>());
                builder.Property(v => v.SenseFields)
                    .HasColumnType("jsonb")
                    .HasConversion(
                        list => JsonSerializer.Serialize(list, (JsonSerializerOptions?)null),
                        json => JsonSerializer.Deserialize<ViewField[]>(json, (JsonSerializerOptions?)null) ?? Array.Empty<ViewField>());
                builder.Property(v => v.ExampleFields)
                    .HasColumnType("jsonb")
                    .HasConversion(
                        list => JsonSerializer.Serialize(list, (JsonSerializerOptions?)null),
                        json => JsonSerializer.Deserialize<ViewField[]>(json, (JsonSerializerOptions?)null) ?? Array.Empty<ViewField>());

                var writingSystemArrayConverter = new Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<ViewWritingSystem[]?, string?>(
                    list => JsonSerializer.Serialize(list, (JsonSerializerOptions?)null),
                    json => json == null ? null : JsonSerializer.Deserialize<ViewWritingSystem[]>(json, (JsonSerializerOptions?)null));
                builder.Property(v => v.Vernacular)
                    .IsRequired(false) // required on Android
                    .HasColumnType("jsonb")
                    .HasConversion(writingSystemArrayConverter);
                builder.Property(v => v.Analysis)
                    .IsRequired(false) // required on Android
                    .HasColumnType("jsonb")
                    .HasConversion(writingSystemArrayConverter);
            })
            .Add<Plugin>(builder =>
            {
                builder.Property(p => p.MediaUri)
                    .HasConversion(uri => uri.ToString(), value => new MediaUri(value));
                var tokenArrayConverter = new Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<string[], string>(
                    list => JsonSerializer.Serialize(list, (JsonSerializerOptions?)null),
                    json => JsonSerializer.Deserialize<string[]>(json, (JsonSerializerOptions?)null) ?? Array.Empty<string>());
                builder.Property(p => p.Permissions).HasColumnType("jsonb").HasConversion(tokenArrayConverter);
                builder.Property(p => p.Contexts).HasColumnType("jsonb").HasConversion(tokenArrayConverter);
                builder.Property(p => p.Requires).HasColumnType("jsonb").HasConversion(tokenArrayConverter);
            })
            .Add<FieldWorksData>(builder =>
            {
                builder.Property(d => d.Type).HasConversion<string>();
                builder.HasIndex(d => d.Type);
                builder.Property(d => d.Data)
                    .HasColumnType("jsonb")
                    .HasConversion(
                        data => JsonSerializer.Serialize(data, (JsonSerializerOptions?)null),
                        json => JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json, (JsonSerializerOptions?)null) ?? new());
            })
            .Add<LcmObject>(builder =>
            {
                // Not unique: a wrong change from anywhere would then make every sync fail.
                builder.HasIndex(o => o.ObjectId);
                builder.HasIndex(o => o.OwnerId);
                builder.Ignore(o => o.Owner);
                builder.Property(o => o.OwnerKind).HasConversion<string>();
                builder.Property(o => o.Values).HasColumnType("jsonb").HasConversion(
                    values => JsonSerializer.Serialize(values, UnescapedJson),
                    json => JsonSerializer.Deserialize<Dictionary<string, string>>(json, (JsonSerializerOptions?)null) ?? new());
                builder.Property(o => o.Alternatives).HasColumnType("jsonb").HasConversion(
                    values => JsonSerializer.Serialize(values, UnescapedJson),
                    json => JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(json, (JsonSerializerOptions?)null) ?? new());
                builder.Property(o => o.References).HasColumnType("jsonb").HasConversion(
                    values => JsonSerializer.Serialize(values, (JsonSerializerOptions?)null),
                    json => JsonSerializer.Deserialize<Dictionary<string, LcmReferences>>(json, (JsonSerializerOptions?)null) ?? new());
            })
            .Add<LcmProjectInfo>(builder =>
            {
                builder.Property(i => i.CustomFields).HasColumnType("jsonb").HasConversion(
                    values => JsonSerializer.Serialize(values, (JsonSerializerOptions?)null),
                    json => JsonSerializer.Deserialize<Dictionary<string, LcmCustomField>>(json, (JsonSerializerOptions?)null) ?? new());
            })
            .Add<CommentThread>(builder =>
            {
                builder.HasIndex(t => new { t.SubjectType, t.SubjectId });
                builder.HasIndex(t => t.CreatedAt);
                builder.HasMany(t => t.Comments)
                    .WithOne()
                    .HasForeignKey(c => c.CommentThreadId)
                    .OnDelete(DeleteBehavior.Cascade);
            })
            .Add<UserComment>(builder =>
            {
                builder.HasIndex(c => c.CommentThreadId);
                builder.HasIndex(c => c.CreatedAt);
            })
            .Add<MorphType>()
            .Add<ComplexFormComponent>(builder =>
            {
                const string componentSenseId = "ComponentSenseId";
                builder.ToTable("ComplexFormComponents");
                builder.Property(c => c.ComponentSenseId).HasColumnName(componentSenseId);
                //these indexes are used to ensure that we don't create duplicate complex form components
                //we need the filter otherwise 2 components which are the same and have a null sense id can be created because 2 rows with the same null are not considered duplicates
                builder.HasIndex(component => new
                {
                    component.ComplexFormEntryId,
                    component.ComponentEntryId,
                    component.ComponentSenseId
                }).IsUnique().HasFilter($"{componentSenseId} IS NOT NULL");
                builder.HasIndex(component => new
                {
                    component.ComplexFormEntryId,
                    component.ComponentEntryId
                }).IsUnique().HasFilter($"{componentSenseId} IS NULL");
            });

        // A change type from a newer client is kept as an OpaqueChange and replayed after the upgrade
        // (see model versions below); the default Throw would stop every older client from syncing.
        config.UnknownChangeHandling = UnknownChangeHandling.Fallback;

        // Released model versions must never change: list a new or modified change type in a new version.
        // A new change type other than a Delete or JsonPatch change also needs an instance in UseChangesTests.GetAllChanges().
        config.ModelVersionBuilder
            .Add(0, "Before model versions", v => v
                .Change<JsonPatchChange<Entry>>()
                .Change<JsonPatchChange<Sense>>()
                .Change<JsonPatchChange<WritingSystem>>()
                .Change<JsonPatchChange<PartOfSpeech>>()
                .Change<JsonPatchChange<SemanticDomain>>()
                .Change<JsonPatchChange<ComplexFormType>>()
                .Change<JsonPatchChange<MorphType>>()
                .Change<JsonPatchChange<Publication>>()
                .Change<DeleteChange<Entry>>()
                .Change<DeleteChange<Sense>>()
                .Change<DeleteChange<WritingSystem>>()
                .Change<DeleteChange<PartOfSpeech>>()
                .Change<DeleteChange<SemanticDomain>>()
                .Change<DeleteChange<ComplexFormType>>()
                .Change<DeleteChange<ComplexFormComponent>>()
                .Change<DeleteChange<Publication>>()
                .Change<SetPartOfSpeechChange>()
                .Change<MoveSenseToEntryChange>()
                .Change<AddSemanticDomainChange>()
                .Change<RemoveSemanticDomainChange>()
                .Change<ReplaceSemanticDomainChange>()
                .Change<CreateEntryChange>()
                .Change<CreateSenseChange>()
                .Change<CreateExampleSentenceChange>()
                .Change<JsonPatchExampleSentenceChange>()
                .Change<Changes.SetOrderChange<ExampleSentence>>()
                .Change<MoveExampleSentenceToSenseChange>()
                .Change<DeleteChange<ExampleSentence>>()
                .Change<AddTranslationChange>()
                .Change<RemoveTranslationChange>()
                .Change<UpdateTranslationChange>()
                .Change<SetFirstTranslationIdChange>()
                .Change<CreateSensePictureChange>()
                .Change<UpdateSensePictureChange>()
                .Change<ReorderSensePictureChange>()
                .Change<RemoveSensePictureChange>()
                .Change<CreatePartOfSpeechChange>()
                .Change<CreateSemanticDomainChange>()
                .Change<CreateWritingSystemChange>()
                .Change<CreatePublicationChange>()
                .Change<SetMainPublicationChange>()
                .Change<AddComplexFormTypeChange>()
                .Change<AddEntryComponentChange>()
                .Change<RemoveComplexFormTypeChange>()
                .Change<AddPublicationChange>()
                .Change<RemovePublicationChange>()
                .Change<ReplacePublicationChange>()
                .Change<CreateComplexFormType>()
                .Change<CreateCustomViewChange>()
                .Change<EditCustomViewChange>()
                .Change<DeleteChange<CustomView>>()
                .Change<CreateCommentThreadChange>()
                .Change<CreateUserCommentChange>()
                .Change<EditUserCommentChange>()
                .Change<SetCommentThreadStatusChange>()
                .Change<DeleteChange<CommentThread>>()
                .Change<DeleteChange<UserComment>>()
                .Change<CreateMorphTypeChange>()
                .Change<Changes.SetOrderChange<Sense>>()
                .Change<Changes.SetOrderChange<ComplexFormComponent>>()
                .Change<Changes.SetOrderChange<WritingSystem>>()
                //registered by AddRemoteResourceEntity below, or AddCrdtRemoteResources in DI
                .RemoteResourceChanges<LcmFileMetadata>())
            .AddMajor(1, "Regenerate snapshots", v => v
                //legacy translation patches created the first translation with a random id
                .Change<JsonPatchExampleSentenceChange>(invalidateFrom: 0))
            .Add(2, "Plugins", v => v
                .Change<CreatePluginChange>()
                .Change<EditPluginChange>()
                .Change<DeleteChange<Plugin>>())
            .Add(3, "FieldWorks data", v => v
                .Change<CreateFieldWorksDataChange>()
                .Change<EditFieldWorksDataChange>()
                .Change<DeleteChange<FieldWorksData>>())
            .Add(4, "LCM objects", v => v
                .Change<SaveLcmObjectChange>()
                .Change<SaveLcmProjectInfoChange>())
            .Add(5, "Details of entries and entities for FLEx objects", v => v
                .Change<EditFieldsChange<Entry>>()
                .Change<EditFieldsChange<Sense>>()
                .Change<EditFieldsChange<ExampleSentence>>()
                .LcmEntityChanges<GrammaticalInfo>()
                .LcmEntityChanges<Allomorph>()
                .LcmEntityChanges<EntryReference>()
                .LcmEntityChanges<Etymology>()
                .LcmEntityChanges<Pronunciation>()
                .LcmEntityChanges<PronunciationMedia>()
                .LcmEntityChanges<ExtendedNote>()
                .LcmEntityChanges<ExtendedNoteExample>()
                .LcmEntityChanges<ListItem>()
                .LcmEntityChanges<ItemList>()
                .LcmEntityChanges<LexicalRelation>()
                .LcmEntityChanges<ReversalIndex>()
                .LcmEntityChanges<ReversalEntry>()
                .LcmEntityChanges<LinkedFile>()
                .LcmEntityChanges<LinkedFileFolder>()
                .LcmEntityChanges<NotebookRecord>()
                .LcmEntityChanges<NotebookParticipants>());

        // Attach the legacy ExampleSentence translation modifier via Harmony's deferred JSON hook.
        // Do NOT read config.JsonSerializerOptions directly here: SIL.Harmony freezes its type registration
        // the first time the options are built, which would happen before the AddRemoteResourceEntity call
        // below (and AddCrdtRemoteResources in DI) and throw. ConfigureJsonOptions defers the tweak until
        // options are built.
        config.ConfigureJsonOptions(options =>
        {
            // Append to Harmony's existing resolver rather than replacing it (see ConfigureJsonOptions docs).
            if (options.TypeInfoResolver is DefaultJsonTypeInfoResolver resolver)
                resolver.Modifiers.Add(Json.ExampleSentenceTranslationModifier);
            else
                options.TypeInfoResolver = (options.TypeInfoResolver ?? new DefaultJsonTypeInfoResolver())
                    .WithAddedModifier(Json.ExampleSentenceTranslationModifier);
        });

        if (addRemoteResourceEntity)
            config.AddRemoteResourceEntity<LcmFileMetadata>();
    }

    /// <summary>
    /// The registered CRDT change types together with their serialized <c>$type</c> discriminators, straight
    /// from Harmony's registration. Prefer this over <see cref="AllChangeTypes"/> when you need the
    /// discriminator, so it can't drift from what the serializer actually writes.
    /// </summary>
    public static IReadOnlyList<RegisteredChangeType> AllRegisteredChanges()
    {
        var harmonyConfig = new HarmonyConfig();
        ConfigureCrdt(harmonyConfig);
        return harmonyConfig.ChangeTypes;
    }

    public static IEnumerable<Type> AllChangeTypes()
    {
        return AllRegisteredChanges().Select(t => t.Type);
    }

    public static IEnumerable<Type> AllObjectTypes()
    {
        var harmonyConfig = new HarmonyConfig();
        ConfigureCrdt(harmonyConfig);
        return harmonyConfig.ObjectTypes;
    }

    private static ModelVersionChanges LcmEntityChanges<T>(this ModelVersionChanges builder) where T : class, ILcmEntity, new() => builder
        .Change<CreateLcmEntityChange<T>>()
        .Change<EditFieldsChange<T>>()
        .Change<DeleteChange<T>>();

    private static EntityTypeBuilder<T> ConfigureLcmEntity<T, TDetails>(EntityTypeBuilder<T> builder)
        where T : LcmEntity<T, TDetails>, new()
        where TDetails : LcmDetails, new()
    {
        builder.HasIndex(e => e.OwnerId);
        builder.Property(e => e.OwnerKind).HasConversion<string>();
        HasDetails<TDetails>(builder.Property(e => e.Details).IsRequired()!);
        return builder;
    }

    private static void HasDetails<TDetails>(PropertyBuilder<TDetails?> property) where TDetails : LcmDetails => property
        .HasColumnType("jsonb")
        .HasConversion(details => JsonSerializer.Serialize(details, UnescapedJson),
            json => JsonSerializer.Deserialize<TDetails>(json, (JsonSerializerOptions?)null));

    private static IList<Translation> DeserializeTranslations(string json)
    {
        //in the db Translations may be a list, or they could be a json object, so we need to deserialize it differently
        var deserializationTarget = JsonSerializer.Deserialize<DbTranslationDeserializationTarget>(json);
        return deserializationTarget?.GetTranslations() ?? [];
    }

    public static async Task<IMiniLcmApi> OpenCrdtProject(this IServiceProvider services, CrdtProject project)
    {
        await services.GetRequiredService<CurrentProjectService>().SetupProjectContext(project);
        return services.GetRequiredService<IMiniLcmApi>();
    }
}
