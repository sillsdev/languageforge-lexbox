using System.Text.RegularExpressions;
using FwDataMiniLcmBridge;
using FwLiteShared;
using FwLiteShared.Auth;
using FwLiteShared.Projects;
using FwLiteShared.Sync;
using LcmCrdt;
using LexCore.Utils;
using FwLiteWeb.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using MiniLcm;
using MiniLcm.Models;
using SIL.WritingSystems;

namespace FwLiteWeb.Routes;

public static class ProjectRoutes
{
    public static IEndpointConventionBuilder MapProjectRoutes(this WebApplication app)
    {
        var group = app.MapGroup("/api");
        group.MapGet("/remoteProjects",
            async (CombinedProjectsService combinedProjectsService) =>
            {
                return (await combinedProjectsService.RemoteProjects()).ToDictionary(p => p.Server.Authority.Authority, p => p.Projects);
            });
        group.MapGet("/localProjects",
            (CombinedProjectsService combinedProjectsService) => combinedProjectsService.LocalProjects());
        // Dev-only: create a blank project from the bundled template. Creating a CRDT project from
        // scratch isn't a supported user flow yet (see HomeView's DevContent gating). Name is free-form;
        // code identifies the project on disk and must match ProjectCode().
        group.MapPost("/project/create",
            async (CrdtProjectsService projectService, string name, string code, string vernacularWs, string? analysisWs) =>
            {
                if (string.IsNullOrWhiteSpace(name)) return Results.BadRequest("Project name is required");
                if (ValidateProjectCode(projectService, code) is { } codeError) return codeError;
                if (string.IsNullOrWhiteSpace(vernacularWs))
                    return Results.BadRequest("Vernacular writing system is required");
                if (!IetfLanguageTag.IsValid(vernacularWs))
                    return Results.BadRequest($"'{vernacularWs}' is not a valid IETF language tag");
                // analysisWs is optional — English analysis always ships in the template.
                if (!string.IsNullOrWhiteSpace(analysisWs) && !IetfLanguageTag.IsValid(analysisWs))
                    return Results.BadRequest($"'{analysisWs}' is not a valid IETF language tag");
                await projectService.CreateProjectFromTemplate(
                    new(name, code, Role: UserProjectRole.Manager),
                    vernacularWs,
                    string.IsNullOrWhiteSpace(analysisWs) ? null : (WritingSystemId?)analysisWs);
                return Results.Ok();
            });
        // User-facing "Create Example Project": the template's system data plus a handful of demo entries.
        group.MapPost("/project/create-demo",
            async (CrdtProjectsService projectService, string name) =>
            {
                if (string.IsNullOrWhiteSpace(name)) return Results.BadRequest("Project name is required");
                // Display name keeps its casing; the on-disk code is its lowercased form (see CreateExampleProject).
                if (ValidateProjectCode(projectService, name.ToLowerInvariant()) is { } error) return error;
                await projectService.CreateExampleProject(name);
                return Results.Ok();
            });
        group.MapPost($"/upload/crdt/{{serverAuthority}}/{{{RouteKeys.Project}}}",
            async (SyncService syncService,
                IOptions<AuthConfig> options,
                string serverAuthority,
                [FromRoute(Name = RouteKeys.Project)]string project,
                [FromQuery] Guid lexboxProjectId) =>
            {
                var server = options.Value.GetServerByAuthority(serverAuthority);
                await syncService.UploadProject(lexboxProjectId, server);
                return TypedResults.Ok();
            });
        group.MapPost("/download/crdt/{serverAuthority}/{code}",
            async (ILoggerFactory loggerFactory,
                IOptions<AuthConfig> options,
                CombinedProjectsService combinedProjectsService,
                string code,
                string serverAuthority,
                [FromQuery] UserProjectRole? role
            ) =>
            {
                var server = options.Value.GetServerByAuthority(serverAuthority);
                DownloadProjectByCodeResult result;
                try
                {
                    result = await combinedProjectsService.DownloadProjectByCode(code, server, role);
                }
                catch (Exception e)
                {
                    // Surface the reason (e.g. a sync failure) to REST callers such as the
                    // Platform.Bible extension; the in-process (Blazor) path already shows it. Log
                    // here too, since catching bypasses the default 500 handler's logging.
                    loggerFactory.CreateLogger(typeof(ProjectRoutes)).LogError(e,
                        "Failed to download project {Code} from {Server}",
                        code.SanitizeForLog(), serverAuthority.SanitizeForLog());
                    return Results.Problem(detail: e.Message,
                        statusCode: StatusCodes.Status500InternalServerError);
                }
                return result switch
                {
                    DownloadProjectByCodeResult.Success => Results.Ok(),
                    DownloadProjectByCodeResult.Forbidden => Results.Forbid(),
                    DownloadProjectByCodeResult.NotCrdtProject => Results.InternalServerError("Not a CRDT project"),
                    DownloadProjectByCodeResult.ProjectNotFound => Results.NotFound("Project not found"),
                    DownloadProjectByCodeResult.ProjectAlreadyDownloaded => Results.NoContent(),
                    // If we reach this point then we updated DownloadProjectByCodeResult and forgot to update this switch
                    _ => Results.InternalServerError("DownloadProjectByCodeResult enum value not handled, please inform FW Lite devs")
                };
            });
        group.MapDelete("/crdt/{code}",
            async (CrdtProjectsService projectService, CombinedProjectsService combinedProjectsService, string code) =>
            {
                if (!projectService.ProjectExists(code)) return Results.NotFound($"Project {code} not found");
                await combinedProjectsService.DeleteProject(code);
                return Results.Ok();
            });
        return group;
    }

    private static IResult? ValidateProjectCode(CrdtProjectsService projectService, string code)
    {
        if (string.IsNullOrWhiteSpace(code)) return Results.BadRequest("Project code is required");
        if (!CrdtProjectsService.ProjectCode().IsMatch(code))
            return Results.BadRequest("Only lowercase letters, numbers and '-' are allowed");
        if (projectService.ProjectExists(code)) return Results.BadRequest("Project already exists");
        return null;
    }
}
