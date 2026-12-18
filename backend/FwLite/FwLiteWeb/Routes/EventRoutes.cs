using System.Text.Json;
using FwLiteShared.Events;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;

namespace FwLiteWeb.Routes;

public static class EventRoutes
{
    // Node's fetch (the PT10 extension's) drops a response that sends nothing for 5 minutes.
    private static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(30);

    public static void MapEventRoutes(this IEndpointRouteBuilder endpoints)
    {
        // Every project's events as server-sent events, for clients outside the Blazor UI. Best effort, like the UI's
        // own feed (JsEventListener): events are dropped while a client is too far behind.
        endpoints.MapGet("/api/events",
            async (JsEventListener listener, IHostApplicationLifetime lifetime, IOptions<JsonOptions> jsonOptions,
                HttpContext context) =>
            {
                // An open stream would otherwise hold up a graceful shutdown until the host gives up waiting.
                using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(
                    context.RequestAborted, lifetime.ApplicationStopping);
                var token = cancellation.Token;
                var response = context.Response;
                response.ContentType = "text/event-stream";
                response.Headers.CacheControl = "no-cache,no-store";
                context.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
                try
                {
                    // Sends the headers now rather than with the first event, so a client knows it is subscribed.
                    await response.Body.FlushAsync(token);
                    var next = listener.NextEventsAsync(token).AsTask();
                    var heartbeat = Task.Delay(HeartbeatInterval, token);
                    while (true)
                    {
                        // A ping keeps the same pending read: starting a second one could lose the events the first
                        // takes. Lines starting with ':' are SSE comments, which clients ignore.
                        if (await Task.WhenAny(next, heartbeat) == heartbeat)
                        {
                            await response.WriteAsync(": ping\n\n", token);
                            heartbeat = Task.Delay(HeartbeatInterval, token);
                            continue;
                        }

                        var events = await next;
                        if (events.Length == 0) return;
                        foreach (var e in events.OfType<ProjectEvent>())
                        {
                            var json = JsonSerializer.Serialize<IFwEvent>(e, jsonOptions.Value.SerializerOptions);
                            await response.WriteAsync($"event: {e.Event.Type}\ndata: {json}\n\n", token);
                        }
                        next = listener.NextEventsAsync(token).AsTask();
                    }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                }
            });
    }
}
