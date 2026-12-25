using SIL.Harmony.Config;
using System.Drawing;
using System.Reflection;
using System.Text.Json.Serialization;
using FwLiteShared.Auth;
using FwLiteShared.Events;
using FwLiteShared.LocalSync;
using FwLiteShared.LocalSync.Hosting;
using FwLiteShared.Projects;
using FwLiteShared.Services;
using LcmCrdt;
using LexCore.Entities;
using LexCore.Sync;
using Microsoft.JSInterop;
using MiniLcm;
using MiniLcm.Attributes;
using MiniLcm.Filtering;
using MiniLcm.Models;
using MiniLcm.Models.Lcm;
using Reinforced.Typings;
using Reinforced.Typings.Ast.Dependency;
using Reinforced.Typings.Ast.TypeNames;
using Reinforced.Typings.Fluent;
using Reinforced.Typings.Visitors.TypeScript;
using SIL.Harmony;
using SIL.Harmony.Core;
using SIL.Harmony.Db;
using System.Runtime.CompilerServices;
using FwLiteShared.AppUpdate;
using FwLiteShared.Sync;
using MiniLcm.Media;
using MediaFile = MiniLcm.Media.MediaFile;
using Microsoft.Extensions.Logging;
using Reinforced.Typings.Generators;
using SIL.Harmony.Changes;
using SIL.Harmony.Resource;

namespace FwLiteShared.TypeGen;

//docs https://github.com/reinforced/Reinforced.Typings/wiki/Fluent-configuration
public static class ReinforcedFwLiteTypingConfig
{
    public static void Configure(ConfigurationBuilder builder)
    {
        builder.Global(c => c.AutoAsync()
            .UseModules()
            .UnresolvedToUnknown(true)
            .CamelCaseForProperties()
            .CamelCaseForMethods()
            .AutoOptionalProperties()
            .UseVisitor<TypedImportsVisitor>());
        DisableEsLintChecks(builder);

        builder.Substitute(typeof(Guid), new RtSimpleTypeName("string"));
        builder.Substitute(typeof(Uri), new RtSimpleTypeName("string"));
        builder.Substitute(typeof(DateTimeOffset), new RtSimpleTypeName("string"));
        builder.Substitute(typeof(Color), new RtSimpleTypeName("string"));
        builder.Substitute(typeof(TimeSpan), new RtSimpleTypeName("unknown"));
        builder.Substitute(typeof(Type), new RtSimpleTypeName("unknown"));
        builder.Substitute(typeof(Commit), new RtSimpleTypeName("unknown"));
        builder.Substitute(typeof(IObjectBase), new RtSimpleTypeName("unknown"));
        builder.Substitute(typeof(ValueTask), new RtAsyncType());
        builder.SubstituteGeneric(typeof(ValueTask<>), (type, resolver) => resolver.ResolveTypeName(typeof(Task<>).MakeGenericType(type.GenericTypeArguments[0]), true));
        var dotnetObjectRefInterface = typeof(DotNetObjectReference<>).GetInterfaces().First();
        builder.SubstituteGeneric(typeof(DotNetObjectReference<>), (type, resolver) => resolver.ResolveTypeName(dotnetObjectRefInterface));
        builder.ExportAsThirdParty([dotnetObjectRefInterface],
            exportBuilder => exportBuilder.WithName("DotNet.DotNetObject").Imports([
                new() { From = "@microsoft/dotnet-js-interop", Target = "type {DotNet}" }
            ]));
        builder.Substitute(typeof(IJSStreamReference), new RtSimpleTypeName("Blob | ArrayBuffer | Uint8Array"));
        builder.Substitute(typeof(DotNetStreamReference), new RtSimpleTypeName("{stream: () => Promise<ReadableStream>, arrayBuffer: () => Promise<ArrayBuffer>}"));
        builder.ExportAsInterface<IAsyncDisposable>();

        ConfigureMiniLcmTypes(builder);
        ConfigureFwLiteSharedTypes(builder);
    }

    private static void ConfigureMiniLcmTypes(ConfigurationBuilder builder)
    {
        builder.Substitute(typeof(WritingSystemId), new RtSimpleTypeName("string"));
        builder.Substitute(typeof(MediaUri), new RtSimpleTypeName("string"));
        builder.ExportAsThirdParty<MultiString>().WithName("IMultiString").Imports([
            new() { From = "$lib/dotnet-types/i-multi-string", Target = "type {IMultiString}" }
        ]);
        builder.ExportAsThirdParty<RichMultiString>().WithName("IRichMultiString").Imports([
            new() { From = "$lib/dotnet-types/i-multi-string", Target = "type {IRichMultiString}" }
        ]);
        var config = new HarmonyConfig();
        LcmCrdtKernel.ConfigureCrdt(config);
        builder.ExportAsInterfaces([
                // Only liblcm uses the ones in that namespace
                ..config.ObjectTypes.Where(type => type.Namespace != typeof(LcmObject).Namespace),
                typeof(WritingSystems),
                typeof(MiniLcmJsInvokable.MiniLcmFeatures),
                typeof(IObjectWithId),
                typeof(RichString),
                typeof(RichTextObjectData),
                typeof(Translation),

                typeof(Picture),
                typeof(MediaFile),
                typeof(LcmFileMetadata),
                typeof(ViewField),
                typeof(ViewWritingSystem),
            ],
            exportBuilder => exportBuilder.WithPublicNonStaticProperties(exportBuilder =>
        {
            if (exportBuilder.Member.GetCustomAttribute<MiniLcmInternalAttribute>() is not null || exportBuilder.Member.GetCustomAttribute<JsonIgnoreAttribute>() is { Condition: JsonIgnoreCondition.Always })
            {
                exportBuilder.Ignore();
            }
        }));
        builder.ExportAsInterface<RichSpan>().WithPublicNonStaticProperties().WithPublicFields(exportBuilder => exportBuilder.CamelCase());
        builder.ExportAsEnums([
            typeof(RichTextToggle),
            typeof(RichTextAlign),
            typeof(RichTextSizeUnit),
            typeof(RichTextLineHeightType),
            typeof(RichTextSpellingMode),
            typeof(RichTextEditable),
            typeof(RichTextSuperscript),
            typeof(RichTextUnderline),
            typeof(RichTextObjectDataType),
        ]);
        builder.ExportAsEnum<WritingSystemType>();
        builder.ExportAsEnum<ReadFileResult>().UseString();
        builder.ExportAsEnum<UploadFileResult>().UseString();
        builder.ExportAsEnum<ThreadStatus>().UseString();
        builder.ExportAsEnum<SubjectType>().UseString();
        builder.ExportAsEnum<MiniLcm.Models.FieldWorks.FieldWorksDataType>().UseString();
        builder.ExportAsInterface<MiniLcmJsInvokable>()
            .FlattenHierarchy()
            .WithPublicProperties()
            .WithPublicMethods(b => b.AlwaysReturnPromise().OnlyJsInvokable());
        builder.ExportAsEnum<SortField>().UseString();
        builder.ExportAsInterfaces([
                typeof(QueryOptions),
                typeof(FilterQueryOptions),
                typeof(IndexQueryOptions),
                typeof(SortOptions),
                typeof(ExemplarOptions),
                typeof(CreateEntryOptions),
                typeof(EntryFilter),
                typeof(MiniLcmJsInvokable.ReadFileResponseJs),
                typeof(UploadFileResponse)
            ],
            exportBuilder => exportBuilder.WithPublicNonStaticProperties(propExportBuilder =>
        {
            propExportBuilder.IgnoreComputedGetters();
            if (propExportBuilder.Member.Name == nameof(FilterQueryOptions.MatchDiacritics))
                propExportBuilder.ForceNullable();
        }));
    }

    private static void ConfigureFwLiteSharedTypes(ConfigurationBuilder builder)
    {

        builder.ExportAsEnum<DotnetService>().UseString();
        builder.ExportAsEnum<PreferenceKey>().UseString();
        builder.ExportAsEnum<FwLitePlatform>().UseString();
        builder.ExportAsEnum<UpdateResult>().UseString();
        builder.ExportAsEnum<ProjectSyncStatusEnum>().UseString();
        builder.ExportAsEnum<ProjectSyncStatusErrorCode>().UseString();
        builder.ExportAsEnum<ProjectDataFormat>();
        builder.ExportAsEnum<UserProjectRole>().UseString();
        builder.ExportAsEnum<ProjectRole>().UseString();
        builder.ExportAsEnum<MorphTypeKind>().UseString();
        builder.ExportAsEnum<SyncStatus>().UseString();
        builder.ExportAsEnum<LoginResult>().UseString();
        builder.ExportAsEnum<DownloadProjectByCodeResult>().UseString();
        builder.ExportAsEnum<SyncJobStatusEnum>().UseString();
        builder.ExportAsEnum<FolderSyncStatus>().UseString();
        builder.ExportAsEnum<OpenFromFolderOutcome>().UseString();
        builder.ExportAsEnum<JoinState>().UseString();
        builder.ExportAsEnum<JoinRejection>().UseString();
        builder.ExportAsEnum<JoinSessionState>().UseString();
        builder.ExportAsEnum<LocalSyncProblem>().UseString();
        builder.ExportAsEnum<HostingProblem>().UseString();
        builder.ExportAsEnum<ViewBase>().UseString();
        var serviceTypes = Enum.GetValues<DotnetService>()
            //lcm has it's own dedicated export, config is not a service just a object, and testing needs a custom export below
            .Where(s => s is not (DotnetService.MiniLcmApi or DotnetService.FwLiteConfig or DotnetService.TroubleshootingService))
            .Select(FwLiteProvider.GetServiceType);
        builder.ExportAsInterfaces(serviceTypes, exportBuilder => exportBuilder.WithPublicMethods(b => b.AlwaysReturnPromise().OnlyJsInvokable()));
        builder.ExportAsInterfaces([typeof(ITroubleshootingService)], exportBuilder => exportBuilder.WithPublicMethods(b => b.AlwaysReturnPromise()));

        builder.ExportAsInterface<ProjectSyncStatus>().WithPublicNonStaticProperties();
        builder.ExportAsInterfaces([
            typeof(ServerStatus),
            typeof(ProjectModel),
            typeof(ServerProjects),
            typeof(SyncJobResult),
            typeof(SyncResult),
            typeof(SyncResults),
            typeof(PendingCommits),
            typeof(LexboxServer),
            typeof(CrdtProject),
            typeof(IProjectIdentifier),
            typeof(FwLiteConfig),
            typeof(HistoryLineItem),
            typeof(ProjectActivity),
            typeof(ActivityChange),
            typeof(ActivityChangeInfo),
            typeof(ActivityEntryName),
            typeof(ActivitySenseName),
            typeof(ActivityTarget),
            typeof(ActivityAuthor),
            typeof(ActivityChangeType),
            typeof(ActivityQuery),
            typeof(ChangeContext),
            typeof(ChangeEntity<IChange>),
            typeof(IChange),
            typeof(CommitMetadata),
            typeof(ObjectSnapshot),
            typeof(ProjectScope),
            typeof(FwLiteRelease),
            typeof(AvailableUpdate),
            typeof(HarmonyResource<LcmFileMetadata>),
            typeof(CameraResult),
            typeof(FolderSyncSummary),
            typeof(OpenFromFolderResult),
            typeof(HostingView),
            typeof(PeerView),
            typeof(NearbyDeviceView),
            typeof(HostingOptions),
            typeof(AvailableNetworkView),
            typeof(StartHostingResult),
            typeof(NearbyHostView),
            typeof(JoinSessionView),
        ], exportBuilder => exportBuilder.WithPublicProperties());
        builder.ExportAsInterface<ProjectData>().WithPublicProperties(propertyBuilder =>
        {
            if (propertyBuilder.Member.GetCustomAttribute<JsonIgnoreAttribute>() is { Condition: JsonIgnoreCondition.Always })
                propertyBuilder.Ignore();
        });

        builder.ExportAsClass<ChangeType>().WithCodeGenerator<ChangeTypesCodeGenerator>();
        builder.ExportAsInterface<ActivityChangeType>()
            .WithProperty(t => t.Key, p => p.Type<ChangeType>());
        builder.ExportAsInterface<ActivityQuery>()
            .WithProperty(q => q.ChangeTypeKeys, p => p.Type<ChangeType[]>());

        builder.ExportAsEnum<ActivitySort>().UseString();
        builder.ExportAsEnum<FwEventType>().UseString();
        builder.ExportAsEnum<UserNotificationType>().UseString();
        builder.ExportAsEnum<UserNotificationDuration>().UseString();
        builder.ExportAsEnum<AuthenticationChangeCause>().UseString();
        builder.ExportAsEnum<LogLevel>().UseString(false);
        var eventJsAttrs = typeof(IFwEvent).GetCustomAttributes<JsonDerivedTypeAttribute>();
        builder.ExportAsInterfaces(
            typeof(IFwEvent).Assembly.GetTypes()
                .Where(t => t.IsClass && !t.IsAbstract && t.IsAssignableTo(typeof(IFwEvent)))
                .Select(t =>
                {
                    if (eventJsAttrs.All(a => a.DerivedType != t)) throw new Exception(
                        $"Missing JsonDerivedTypeAttribute for {t.FullName} on {nameof(IFwEvent)}");
                    return t;
                })
                .Append(typeof(IFwEvent)),
            exportBuilder => exportBuilder.WithPublicProperties()
        );

    }

    private static MethodExportBuilder AlwaysReturnPromise(this MethodExportBuilder exportBuilder)
    {
        exportBuilder.WithCodeGenerator<NullableMethodReturnBuilder>();
        var isUpdatePatchMethod = exportBuilder.Member.GetParameters()
            .Any(p => p.ParameterType.IsGenericType &&
                      p.ParameterType.GetGenericTypeDefinition() == typeof(UpdateObjectInput<>));
        if (isUpdatePatchMethod)
        {
            exportBuilder.Ignore();
            return exportBuilder;
        }

        var isTaskMethod = (exportBuilder.Member.ReturnType.IsGenericType &&
                            (exportBuilder.Member.ReturnType.GetGenericTypeDefinition() == typeof(Task<>)
                             || exportBuilder.Member.ReturnType.GetGenericTypeDefinition() == typeof(ValueTask<>)))
                           || exportBuilder.Member.ReturnType == typeof(Task)
                           || exportBuilder.Member.ReturnType == typeof(ValueTask);
        if (!isTaskMethod)
        {
            if (exportBuilder.Member.ReturnType == typeof(void))
            {
                exportBuilder.Returns(typeof(Task));
            }
            else
            {
                exportBuilder.Returns(typeof(Task<>).MakeGenericType(exportBuilder.Member.ReturnType));
            }
        }
        return exportBuilder;
    }

    private static void IgnoreComputedGetters(this PropertyExportBuilder exportBuilder)
    {
        // see: https://stackoverflow.com/a/72266104
        var property = exportBuilder.Member;
        if (property.SetMethod == null && property.GetMethod?.GetCustomAttribute(typeof(CompilerGeneratedAttribute)) is null)
            exportBuilder.Ignore();
    }

    private static void OnlyJsInvokable(this MethodExportBuilder exportBuilder)
    {
        if (exportBuilder.Member.GetCustomAttribute<JSInvokableAttribute>() is null)
            exportBuilder.Ignore();
    }

    private static T WithPublicNonStaticProperties<T>(this T tc, Action<PropertyExportBuilder>? configuration = null)
        where T : ClassOrInterfaceExportBuilder
    {
        return tc.WithProperties(BindingFlags.Public | BindingFlags.Instance, configuration);
    }

    private static void DisableEsLintChecks(ConfigurationBuilder builder)
    {
        typeof(ExportContext).GetProperty(nameof(ExportContext.FileOperations))?.SetValue(builder.Context,
            new EsLintDisableFileOperation() { Context = builder.Context });
    }

    internal class EsLintDisableFileOperation : FilesOperations
    {
        protected override void ExportCore(StreamWriter tw, ExportedFile file)
        {
            // Force LF line endings so generated files don't flip to CRLF on Windows
            tw.NewLine = "\n";
            tw.WriteLine("/* eslint-disable */");
            base.ExportCore(tw, file);
            tw.WriteLine("/* eslint-enable */");
        }
    }

    internal class TypedImportsVisitor(TextWriter writer, ExportContext exportContext)
        : TypeScriptExportVisitor(writer, exportContext)
    {
        public override void Visit(RtImport node)
        {
            //change import, was:
            // import { IEntry } from './i-entry';
            //now:
            // import type {IEntry} from './i-entry';
            if (!node.Target.StartsWith("type "))
            {
                node.Target = $"type {node.Target.Replace("{ ", "{").Replace(" }", "}")}";
            }
            base.Visit(node);
        }
    }

    /// <summary>
    /// introspects the return type of a method to determine if it is nullable and modifies the return type to be T | undefined
    /// before Task<T?> -> Promise<T> after Promise<T | undefined>
    /// </summary>
    internal class NullableMethodReturnBuilder : MethodCodeGenerator
    {
        private static NullabilityInfoContext _nullabilityInfoContext = new();
        protected override void GetFunctionNameAndReturnType(MethodInfo element, TypeResolver resolver, out string name, out RtTypeName type)
        {
            base.GetFunctionNameAndReturnType(element, resolver, out name, out type);
            if (type is RtAsyncType {TypeNameOfAsync: RtSimpleTypeName asyncResolveType})
            {
                var nullabilityInfo = _nullabilityInfoContext.Create(element.ReturnParameter);
                var mayBeNull = false;
                //some methods return Task<T> but some just return T and we force them to always show as Promise<T>
                //but here we need to know which as we're looking at the underlying type
                if (element.ReturnType.IsGenericType &&
                    (element.ReturnType.GetGenericTypeDefinition() == typeof(Task<>)
                     || element.ReturnType.GetGenericTypeDefinition() == typeof(ValueTask<>)))
                {
                    mayBeNull = (nullabilityInfo.GenericTypeArguments.FirstOrDefault()?.ReadState ?? NullabilityState.Nullable) == NullabilityState.Nullable;
                }
                else
                {
                    mayBeNull = nullabilityInfo.ReadState == NullabilityState.Nullable;
                }

                if (mayBeNull)
                {
                    type = new RtAsyncType(new RtSimpleTypeName(asyncResolveType.TypeName + " | undefined"));
                }
            }

        }
    }
}
