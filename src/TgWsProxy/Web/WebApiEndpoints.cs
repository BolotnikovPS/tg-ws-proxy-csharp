using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using TgWsProxy.Application.Cqrs;
using TgWsProxy.Domain;
using static TgWsProxy.Domain.AppConstants.Http;

namespace TgWsProxy.Web;

/// <summary>
/// Служебные HTTP-эндпоинты прокси: <c>/healthz</c> (liveness для Docker HEALTHCHECK),
/// <c>/metrics</c> (Prometheus), <c>/api/*</c> (JSON для страницы инфографики) и
/// <c>/</c> — единственная HTML-страница без сборщика и CDN (F-5.1).
///
/// Слой только описывает контракт: валидация, обращение к конфигурации, агрегация статистики
/// и смена состояния выполняются обработчиками CQRS в Application, а сюда приходят через
/// шину сообщений Wolverine. Логика перевода исключений в коды ответов (ProblemDetails)
/// остаётся здесь.
///
/// Класс разбит на partial-файлы: конвейер и общие помощники — здесь,
/// проверки живости — в <c>WebApiEndpoints.Health.cs</c>, метрики — в
/// <c>WebApiEndpoints.Metrics.cs</c>, конфигурация и токены — в <c>WebApiEndpoints.Tokens.cs</c>.
/// </summary>
internal static partial class WebApiEndpoints
{
    /// <summary>Единые настройки сериализации JSON для всех <c>/api/*</c> ответов.</summary>
    private static readonly System.Text.Json.JsonSerializerOptions JsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
    };

    /// <summary>
    /// Регистрирует конвейер и маршруты служебных эндпоинтов в приложении.
    /// </summary>
    /// <param name="app">Построенное веб-приложение.</param>
    public static WebApplication MapWebApiEndpoints(this WebApplication app)
    {
        // F-1.6: необработанное исключение в обработчике превращается в 500 + ProblemDetails,
        // а не в обрыв соединения. Текст исключения наружу не отдаём: в нём могут быть пути
        // и параметры конфигурации.
        app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
        {
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            context.Response.ContentType = ProblemContentType;
            await context.Response.WriteAsJsonAsync(
                new ProblemDetails
                {
                    Status = StatusCodes.Status500InternalServerError,
                    Title = "Internal server error",
                    Detail = "The request failed unexpectedly. See the server log for details.",
                    Instance = context.Request.Path,
                },
                JsonOptions);
        }));

        // F-3.8: панель управления (/api/*) требует Authorization: Bearer — всегда.
        // Fail-closed: если webApiToken пуст, /api/* отключён (иначе при прослушивании
        // 0.0.0.0:80 менять конфигурацию мог бы любой). /healthz, /metrics и страница
        // остаются открытыми — их читают Docker и Prometheus.
        app.Use(async (context, next) =>
        {
            if (!context.Request.Path.StartsWithSegments("/api"))
            {
                await next();
                return;
            }

            var config = context.RequestServices.GetRequiredService<Config>();
            var expected = config.WebApiToken;

            if (string.IsNullOrWhiteSpace(expected))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                context.Response.ContentType = ProblemContentType;
                await context.Response.WriteAsJsonAsync(
                    new ProblemDetails
                    {
                        Status = StatusCodes.Status403Forbidden,
                        Title = "Management API disabled",
                        Detail = "webApiToken is empty: set it in config.json to enable /api/*.",
                        Instance = context.Request.Path,
                    },
                    JsonOptions);
                return;
            }

            var header = context.Request.Headers.Authorization.ToString();
            if (!IsAuthorized(header, expected))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                context.Response.Headers.WWWAuthenticate = "Bearer";
                context.Response.ContentType = ProblemContentType;
                await context.Response.WriteAsJsonAsync(
                    new ProblemDetails
                    {
                        Status = StatusCodes.Status401Unauthorized,
                        Title = "Unauthorized",
                        Detail = "A valid bearer token is required: send 'Authorization: Bearer <token>'.",
                        Instance = context.Request.Path,
                    },
                    JsonOptions);
                return;
            }

            await next();
        });

        // F-5.1: статическая страница из wwwroot без сборщика. UseDefaultFiles отдаёт index.html
        // на GET /, UseStaticFiles — site.css и app.js. no-cache заставляет браузер перепроверять
        // файлы по ETag, чтобы после обновления панель не показывала устаревшие app.js/site.css.
        var staticFileOptions = new StaticFileOptions
        {
            OnPrepareResponse = staticContext =>
                staticContext.Context.Response.Headers.CacheControl = "no-cache",
        };
        app.UseDefaultFiles()
            .UseStaticFiles(staticFileOptions);

        app.MapHealthEndpoints()
            .MapMetricsEndpoints()
            .MapConfigAndTokenEndpoints();

        // F-3.1: экспозиция Prometheus через prometheus-net. Значения снимаются со
        // счётчиков в before-collect колбэке реестра, поэтому формат и имена метрик
        // целиком принадлежат библиотеке (счётчики получают суффикс _total).
        app.MapGet("/metrics", async (ProxyMetrics metrics, HttpContext context) =>
        {
            context.Response.ContentType = AppConstants.Metrics.ContentType;
            await metrics.CollectAsync(context.Response.Body, context.RequestAborted);
        });

        return app;
    }

    /// <summary>
    /// Проверяет заголовок <c>Authorization</c> на соответствие схеме Bearer.
    /// Сравнение — за постоянное время, чтобы токен нельзя было подобрать по задержке.
    /// </summary>
    /// <param name="header">Значение заголовка целиком.</param>
    /// <param name="expected">Ожидаемый токен из конфигурации.</param>
    internal static bool IsAuthorized(string? header, string expected)
    {
        if (string.IsNullOrEmpty(header) || string.IsNullOrEmpty(expected))
        {
            return false;
        }

        if (!header.StartsWith(BearerScheme, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var provided = header.AsSpan(BearerScheme.Length).Trim();
        var expectedBytes = Encoding.UTF8.GetBytes(expected);
        var providedBytes = Encoding.UTF8.GetBytes(provided.ToString());

        return providedBytes.Length == expectedBytes.Length
            && CryptographicOperations.FixedTimeEquals(providedBytes, expectedBytes);
    }

    /// <summary>
    /// Собирает базовый адрес Kestrel для заданных хоста и порта.
    /// Поддерживает wildcard-хосты (<c>*</c>, <c>0.0.0.0</c>, <c>::</c>) и IPv6-литералы.
    /// </summary>
    /// <param name="host">Хост привязки.</param>
    /// <param name="port">Порт привязки.</param>
    /// <returns>URL вида <c>http://host:port</c>.</returns>
    public static string BuildListenUrl(string host, int port)
    {
        if (string.IsNullOrWhiteSpace(host) || host == "*" || host == "+" || host == "0.0.0.0")
        {
            return string.Create(CultureInfo.InvariantCulture, $"http://*:{port}");
        }

        if (host is "::" or "[::]")
        {
            return string.Create(CultureInfo.InvariantCulture, $"http://[::]:{port}");
        }

        // IPv6-литерал без скобок Kestrel не примет в URI — оборачиваем.
        var formattedHost = host.Contains(':', StringComparison.Ordinal) && !host.Contains('[', StringComparison.Ordinal)
            ? $"[{host}]"
            : host;

        return string.Create(CultureInfo.InvariantCulture, $"http://{formattedHost}:{port}");
    }

    /// <summary>
    /// Переводит исключения обработчиков токенов в HTTP-ответ. Возвращает <see langword="null"/>
    /// для незнакомых исключений — тогда срабатывает общий обработчик 500, и текст наружу не уходит.
    /// </summary>
    /// <param name="exception">Исключение, пришедшее из обработчика.</param>
    /// <returns>Готовый ответ либо <see langword="null"/>, если исключение не про токены.</returns>
    private static IResult? TokenFailure(Exception exception) => exception switch
    {
        TokenNotFoundException notFound => Problem(
            StatusCodes.Status404NotFound,
            "Token not found",
            notFound.Message),
        TokenConflictException conflict => Problem(
            StatusCodes.Status409Conflict,
            "Token conflict",
            conflict.Message,
            conflict.ConflictName is { } name
                ? new Dictionary<string, object?> { ["name"] = name }
                : null),
        ArgumentException invalid => Problem(
            StatusCodes.Status400BadRequest,
            "Invalid token",
            invalid.Message),
        IOException or UnauthorizedAccessException => Problem(
            StatusCodes.Status500InternalServerError,
            "Configuration could not be written",
            exception.Message),
        _ => null,
    };

    /// <summary>
    /// Собирает ответ <c>application/problem+json</c> по контракту §5. Дополнительные поля
    /// (<c>startupOnly</c>, <c>rolledBack</c>) добавляются в <see cref="ProblemDetails.Extensions"/>
    /// и сериализуются на верхнем уровне.
    /// </summary>
    /// <param name="statusCode">Код ответа.</param>
    /// <param name="title">Краткое название проблемы.</param>
    /// <param name="detail">Подробность для пользователя.</param>
    /// <param name="extensions">Дополнительные поля тела.</param>
    /// <param name="type">URI типа проблемы (RFC 9110) или <see langword="null"/>.</param>
    /// <param name="retryAfterSeconds">Значение заголовка <c>Retry-After</c> для 409 (F-7.6).</param>
    private static IResult Problem(
        int statusCode,
        string title,
        string detail,
        IReadOnlyDictionary<string, object?>? extensions = null,
        string? type = null,
        string? retryAfterSeconds = null)
    {
        var problem = new ProblemDetails
        {
            Status = statusCode,
            Title = title,
            Detail = detail,
            Type = type,
        };

        if (extensions is not null)
        {
            foreach (var (key, value) in extensions)
            {
                problem.Extensions[key] = value;
            }
        }

        return retryAfterSeconds is null
            ? Results.Json(problem, JsonOptions, contentType: ProblemContentType, statusCode: statusCode)
            : new JsonResult<ProblemDetails>(
                problem,
                statusCode,
                ProblemContentType,
                [new KeyValuePair<string, string>("Retry-After", retryAfterSeconds)]);
    }

    /// <summary>
    /// JSON-ответ с дополнительными заголовками. Нужен там, где <c>Results.Json</c> не
    /// позволяет выставить заголовок ответа (например, <c>Retry-After</c> при 409, F-7.6).
    /// </summary>
    private sealed class JsonResult<T>(
        T value,
        int statusCode,
        string contentType,
        IReadOnlyList<KeyValuePair<string, string>> headers) : IResult
    {
        /// <inheritdoc />
        public Task ExecuteAsync(HttpContext httpContext)
        {
            ArgumentNullException.ThrowIfNull(httpContext);

            foreach (var (name, headerValue) in headers)
            {
                httpContext.Response.Headers[name] = headerValue;
            }

            httpContext.Response.StatusCode = statusCode;
            httpContext.Response.ContentType = contentType;
            return httpContext.Response.WriteAsJsonAsync(value, JsonOptions);
        }
    }
}
