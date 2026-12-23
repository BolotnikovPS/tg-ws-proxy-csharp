using Microsoft.AspNetCore.Mvc;
using TgWsProxy.Application.Cqrs;
using TgWsProxy.Application.Logic;
using TgWsProxy.Application.ReadModels;
using TgWsProxy.Application.StartConfig;
using TgWsProxy.Domain;
using Wolverine;
using static TgWsProxy.Domain.AppConstants.Http;

namespace TgWsProxy.Web;

/// <summary>
/// Управление конфигурацией и токенами доступа: <c>/api/config*</c> и <c>/api/tokens*</c>.
/// Содержит логику перевода отказов обработчиков в коды ответов (F-2.9/F-2.12, F-8.8):
/// 400 — значение не проходит валидацию, 404 — нет такого токена, 409 — ключи «только старт»
/// либо идущий перезапуск слушателя.
/// </summary>
internal static partial class WebApiEndpoints
{
    /// <summary>
    /// Регистрирует маршруты конфигурации и токенов.
    /// </summary>
    /// <param name="app">Построенное веб-приложение.</param>
    private static WebApplication MapConfigAndTokenEndpoints(this WebApplication app)
    {
        // F-2.10: конфигурация для формы. Секрет маскирован, открытых значений нет.
        app.MapGet("/api/config", async (IMessageBus bus, CancellationToken cancellationToken) =>
                Results.Json(
                    await bus.InvokeAsync<ConfigDto>(new GetConfigQuery(), cancellationToken),
                    JsonOptions))
            .Produces<ConfigDto>(StatusCodes.Status200OK);

        // F-2.9 / F-2.11 / F-2.12: сохранение изменений. Три отказа различаются кодом и телом:
        // 400 — не проходит валидацию, 409 — ключи «только старт», 409 + Retry-After — идёт
        // перезапуск слушателя, 409 + rolledBack — перепривязка не удалась и файл откачен.
        app.MapPut("/api/config", async (ConfigDto patch, IMessageBus bus, CancellationToken cancellationToken) =>
        {
            try
            {
                var result = await bus.InvokeAsync<ConfigUpdateResult>(
                    new UpdateConfigCommand(patch),
                    cancellationToken);
                return Results.Json(result, JsonOptions);
            }
            catch (ArgumentException ex)
            {
                return Problem(
                    StatusCodes.Status400BadRequest,
                    "Invalid configuration",
                    ex.Message);
            }
            catch (StartupOnlyKeysException ex)
            {
                return Problem(
                    StatusCodes.Status409Conflict,
                    "Configuration keys require a process restart",
                    "These keys are read once at startup and cannot be changed at runtime.",
                    new Dictionary<string, object?> { ["startupOnly"] = ex.StartupOnly },
                    "https://tools.ietf.org/html/rfc9110#section-15.5.10");
            }
            catch (ListenerRebindException ex)
            {
                return Problem(
                    StatusCodes.Status409Conflict,
                    "Listener rebind failed",
                    $"{ex.Message} Previous binding restored.",
                    new Dictionary<string, object?> { ["rolledBack"] = true },
                    "https://tools.ietf.org/html/rfc9110#section-15.5.10");
            }
            catch (ListenerRestartInProgressException)
            {
                return Problem(
                    StatusCodes.Status409Conflict,
                    "Listener restart in progress",
                    "Another listener restart is already running. Retry the request.",
                    retryAfterSeconds: "1");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return Problem(
                    StatusCodes.Status500InternalServerError,
                    "Configuration could not be written",
                    ex.Message);
            }
        })
        .Produces<ConfigUpdateResult>(StatusCodes.Status200OK)
        .Produces<ProblemDetails>(StatusCodes.Status400BadRequest, ProblemContentType)
        .Produces<ProblemDetails>(StatusCodes.Status409Conflict, ProblemContentType)
        .Produces<ProblemDetails>(StatusCodes.Status500InternalServerError, ProblemContentType);

        // F-5.10: сброс к умолчаниям без записи — пользователь подтверждает его через PUT.
        app.MapPost("/api/config/reset", async (IMessageBus bus, CancellationToken cancellationToken) =>
            Results.Json(
                await bus.InvokeAsync<ConfigDto>(new GetDefaultConfigQuery(), cancellationToken),
                JsonOptions));

        // F-8.8: список токенов доступа прокси. Секреты всегда маскированы (N-8);
        // открытое значение выдаётся только при создании и ротации.
        app.MapGet("/api/tokens", async (IMessageBus bus, CancellationToken cancellationToken) =>
                Results.Json(
                    await bus.InvokeAsync<TokenDto[]>(new GetTokensQuery(), cancellationToken),
                    JsonOptions))
            .Produces<TokenDto[]>(StatusCodes.Status200OK);

        // F-8.8: создание токена. Секрет можно не передавать — тогда сервер генерирует
        // 32 hex-символа, что исключает слабые значения из панели. Ответ содержит секрет
        // один раз и запрещён к кэшированию.
        app.MapPost("/api/tokens", async (
            CreateTokenCommand? body,
            IMessageBus bus,
            CancellationToken cancellationToken) =>
        {
            try
            {
                var result = await bus.InvokeAsync<CreateTokenResult>(
                    body ?? new CreateTokenCommand(null, null, null),
                    cancellationToken);

                return new JsonResult<TokenDto>(
                    result.Token,
                    StatusCodes.Status201Created,
                    JsonContentType,
                    [new KeyValuePair<string, string>("Cache-Control", NoStoreHeader)]);
            }
            catch (Exception ex) when (TokenFailure(ex) is { } problem)
            {
                return problem;
            }
        })
        .Produces<TokenDto>(StatusCodes.Status201Created, JsonContentType)
        .Produces<ProblemDetails>(StatusCodes.Status400BadRequest, ProblemContentType)
        .Produces<ProblemDetails>(StatusCodes.Status409Conflict, ProblemContentType);

        // F-8.8 / F-8.9: изменение имени, секрета или признака enabled. Маскированный секрет
        // означает «не менять» — его подставляет ConfigUpdateService по идентификатору токена.
        app.MapPut("/api/tokens/{id}", async (
            string id,
            UpdateTokenRequest? body,
            IMessageBus bus,
            CancellationToken cancellationToken) =>
        {
            try
            {
                var result = await bus.InvokeAsync<UpdateTokenResult>(
                    new UpdateTokenCommand(id, body?.Name, body?.Secret, body?.Enabled),
                    cancellationToken);

                return Results.Json(
                    new { token = result.Token, closedSessions = result.ClosedSessions },
                    JsonOptions);
            }
            catch (Exception ex) when (TokenFailure(ex) is { } problem)
            {
                return problem;
            }
        })
        .Produces<ProblemDetails>(StatusCodes.Status400BadRequest, ProblemContentType)
        .Produces<ProblemDetails>(StatusCodes.Status404NotFound, ProblemContentType);

        // F-8.8: удаление токена. Валидатор не даст удалить последний включённый токен,
        // поэтому запрос вернёт 400 с объяснением (F-8.2).
        app.MapDelete("/api/tokens/{id}", async (
            string id,
            IMessageBus bus,
            CancellationToken cancellationToken) =>
        {
            try
            {
                var result = await bus.InvokeAsync<DeleteTokenResult>(
                    new DeleteTokenCommand(id),
                    cancellationToken);

                return Results.Json(
                    new { deleted = true, closedSessions = result.ClosedSessions },
                    JsonOptions);
            }
            catch (Exception ex) when (TokenFailure(ex) is { } problem)
            {
                return problem;
            }
        })
        .Produces<ProblemDetails>(StatusCodes.Status400BadRequest, ProblemContentType)
        .Produces<ProblemDetails>(StatusCodes.Status404NotFound, ProblemContentType);

        // F-8.8: ротация секрета. Новое значение возвращается один раз и не кэшируется;
        // уже установленные сессии продолжают работать (F-8.6 касается только отзыва).
        app.MapPost("/api/tokens/{id}/rotate", async (
            string id,
            IMessageBus bus,
            CancellationToken cancellationToken) =>
        {
            try
            {
                var result = await bus.InvokeAsync<RotateTokenResult>(
                    new RotateTokenCommand(id),
                    cancellationToken);

                return new JsonResult<TokenDto>(
                    result.Token,
                    StatusCodes.Status200OK,
                    JsonContentType,
                    [new KeyValuePair<string, string>("Cache-Control", NoStoreHeader)]);
            }
            catch (Exception ex) when (TokenFailure(ex) is { } problem)
            {
                return problem;
            }
        })
        .Produces<TokenDto>(StatusCodes.Status200OK, JsonContentType)
        .Produces<ProblemDetails>(StatusCodes.Status404NotFound, ProblemContentType);

        // F-8.8 (исключение): полная ссылка для Telegram и полный секрет токена.
        // Ссылку панель копирует в буфер обмена, секрет показывает при редактировании
        // токена. Ответ запрещён к кэшированию, как и ответы создания/ротации.
        app.MapGet("/api/tokens/{id}/link", async (
            string id,
            IMessageBus bus,
            CancellationToken cancellationToken) =>
        {
            try
            {
                var link = await bus.InvokeAsync<TokenLinkDto>(
                    new GetTokenLinkQuery(id),
                    cancellationToken);

                return new JsonResult<TokenLinkDto>(
                    link,
                    StatusCodes.Status200OK,
                    JsonContentType,
                    [new KeyValuePair<string, string>("Cache-Control", NoStoreHeader)]);
            }
            catch (Exception ex) when (TokenFailure(ex) is { } problem)
            {
                return problem;
            }
        })
        .Produces<TokenLinkDto>(StatusCodes.Status200OK, JsonContentType)
        .Produces<ProblemDetails>(StatusCodes.Status404NotFound, ProblemContentType);

        return app;
    }
}
