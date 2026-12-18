using Microsoft.AspNetCore.HttpOverrides;
using Simplenote.Server.Auth;
using Simplenote.Server.Storage;
using Simplenote.Server.Sync;
using System.Net.WebSockets;
using System.Threading.RateLimiting;

namespace Simplenote.Server
{
    /// <summary>Sets up the web server; separate from Program so tests can start one.</summary>
    public static class ServerApp
    {
        public static WebApplication Build(WebApplicationBuilder builder, ServerOptions options, ServerStore store)
        {
            builder.Services.AddSingleton(options);
            builder.Services.AddSingleton(store);
            builder.Services.AddSingleton<SyncHub>();
            builder.Services.AddRateLimiter(limiter =>
            {
                limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
                limiter.OnRejected = (context, cancellationToken) => new ValueTask(context.HttpContext.Response.WriteAsync("too many requests", cancellationToken));
                limiter.AddPolicy(AuthEndpoints.RateLimitPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
                    context.Connection.RemoteIpAddress?.ToString() ?? string.Empty,
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = options.SignInAttemptsPerMinute, Window = TimeSpan.FromMinutes(1) }));
            });

            WebApplication app = builder.Build();

            if (options.BehindProxy)
            {
                ForwardedHeadersOptions forwarded = new() { ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto };
                // The proxy's address isn't known here; only run with this behind a proxy that sets these headers itself
                forwarded.KnownNetworks.Clear();
                forwarded.KnownProxies.Clear();
                app.UseForwardedHeaders(forwarded);
            }

            if (options.PathBase.Length > 0)
            {
                app.UsePathBase(options.PathBase);
            }

            app.UseRateLimiter();
            app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(30) });

            app.MapGet("/", () => "Simplenote sync server");
            app.MapAuthEndpoints();
            app.Map("/sock/1/{appId}/websocket", async (string appId, HttpContext context, SyncHub hub, ILogger<SyncConnection> logger) =>
            {
                if (!context.WebSockets.IsWebSocketRequest)
                {
                    return Results.BadRequest("WebSocket only");
                }

                if (options.AppId.Length > 0 && appId != options.AppId)
                {
                    return Results.NotFound();
                }

                using WebSocket socket = await context.WebSockets.AcceptWebSocketAsync();
                await new SyncConnection(socket, appId, hub, store, options, logger).RunAsync(context.RequestAborted);
                return Results.Empty;
            });

            return app;
        }
    }
}
