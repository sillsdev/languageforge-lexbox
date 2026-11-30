using LcmCrdt;
using Microsoft.OpenApi;

namespace FwLiteWeb.Routes;

public static class ActivityRoutes
{
    public static IEndpointConventionBuilder MapActivities(this WebApplication app)
    {
        var group = app.MapGroup("/api/activity/{project}").AddOpenApiOperationTransformer((operation, _, _) =>
        {
            operation.Parameters?.Add(new OpenApiParameter()
            {
                Name = RouteKeys.Project,
                In = ParameterLocation.Path,
                Required = true
            });
            return Task.CompletedTask;
        });
        group.MapGet("/", (
            HistoryService historyService,
            int skip = 0,
            int take = 100,
            string[]? authorFilterKeys = null,
            string[]? changeTypeKeys = null,
            ActivitySort sort = ActivitySort.NewestFirst) =>
            // A missing array parameter binds as an empty array, not null, but ActivityQuery reads an empty array as
            // "match nothing": treat a filter that wasn't sent as no filter.
            historyService.ProjectActivity(skip, take,
                new ActivityQuery(NullIfEmpty(authorFilterKeys), NullIfEmpty(changeTypeKeys), sort)));
        group.MapGet("/authors", (HistoryService historyService) => historyService.ListActivityAuthors());
        group.MapGet("/change-types", (HistoryService historyService) => historyService.ListActivityChangeTypes());
        return group;
    }

    private static string[]? NullIfEmpty(string[]? keys) => keys is { Length: 0 } ? null : keys;
}
