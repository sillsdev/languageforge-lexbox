using System.Net.ServerSentEvents;
using System.Text.Json;
using FwLiteShared.Events;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;

namespace FwLiteWeb.Routes;

public static class EventRoutes
{
    private const string EntriesChangedEventType = "entries-changed";

    public static void MapEventRoutes(this IEndpointRouteBuilder endpoints)
    {
        // Server-sent events, so a client outside the Blazor UI (the Platform.Bible extension) can follow changes.
        // The stream also ends when the client falls too far behind, so a client that reconnects may have missed some.
        endpoints.MapGet("/api/events/entries-changed",
            async (ProjectEventBus bus, IHostApplicationLifetime lifetime, IOptions<JsonOptions> jsonOptions,
                HttpContext context) =>
            {
                // An open stream would otherwise hold up a graceful shutdown until the host gives up waiting.
                using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(
                    context.RequestAborted, lifetime.ApplicationStopping);
                var response = context.Response;
                response.ContentType = "text/event-stream";
                response.Headers.CacheControl = "no-cache,no-store";
                context.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
                using var subscription = bus.SubscribeToEntriesChanged();
                var changes = subscription.ReadAllAsync(cancellation.Token)
                    .Select(change => new SseItem<ProjectEntriesChanged>(change, EntriesChangedEventType));
                try
                {
                    // Sends the headers now rather than with the first change, so a client knows it is subscribed.
                    await response.Body.FlushAsync(cancellation.Token);
                    await SseFormatter.WriteAsync(changes, response.Body,
                        (item, buffer) =>
                        {
                            using var json = new Utf8JsonWriter(buffer);
                            JsonSerializer.Serialize(json, item.Data, jsonOptions.Value.SerializerOptions);
                        },
                        cancellation.Token);
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
                {
                }
            });
    }
}
