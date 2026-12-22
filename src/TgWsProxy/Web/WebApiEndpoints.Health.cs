using HealthChecks.UI.Client;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using TgWsProxy.Application;
using TgWsProxy.Application.Abstractions;
using TgWsProxy.Application.Logic;

namespace TgWsProxy.Web;

/// <summary>
/// Liveness и readiness прокси. Вынесено из <see cref="WebApiEndpoints"/>: маршруты проверок
/// живут отдельно от управляющего API, потому что их читают Docker HEALTHCHECK и балансировщик,
/// а не панель.
/// </summary>
internal static partial class WebApiEndpoints
{
    /// <summary>
    /// Регистрирует <c>/healthz</c> и <c>/healthz/ready</c>.
    /// </summary>
    /// <param name="app">Построенное веб-приложение.</param>
    private static WebApplication MapHealthEndpoints(this WebApplication app)
    {
        // F-3.9: liveness. 200 только когда слушатель принимает соединения; во время
        // перезапуска и при мёртвом слушателе — 503 (Docker HEALTHCHECK смотрит на код).
        app.MapGet("/healthz", (IProxyServer server, IListenerController listener, AppRuntimeInfo runtime) =>
        {
            var state = listener.State;
            var status = state switch
            {
                ListenerState.Listening => "ok",
                ListenerState.Restarting => "restarting",
                _ => "unavailable",
            };

            var payload = new
            {
                status,
                listening = server.IsListening,
                uptimeSeconds = runtime.UptimeSeconds,
                version = runtime.Version,
            };

            var statusCode = state == ListenerState.Listening
                ? StatusCodes.Status200OK
                : StatusCodes.Status503ServiceUnavailable;

            return Results.Json(payload, statusCode: statusCode);
        });

        // F-3.4/F-3.9: readiness. Проверки помечены тегом ready; тело формируется
        // штатным UIResponseWriter из AspNetCore.HealthChecks.UI.Client, Degraded
        // трактуется как «не готов» (503), чтобы балансировщик снял инстанс с ротации.
        app.MapHealthChecks("/healthz/ready", new HealthCheckOptions
        {
            Predicate = static check => check.Tags.Contains("ready"),
            ResponseWriter = UIResponseWriter.WriteHealthCheckUIResponse,
            ResultStatusCodes =
            {
                [HealthStatus.Healthy] = StatusCodes.Status200OK,
                [HealthStatus.Degraded] = StatusCodes.Status503ServiceUnavailable,
                [HealthStatus.Unhealthy] = StatusCodes.Status503ServiceUnavailable,
            },
        });

        return app;
    }
}
