using TgWsProxy.Application.Cqrs;
using TgWsProxy.Application.Logic;
using TgWsProxy.Application.ReadModels;
using Wolverine;

namespace TgWsProxy.Web;

/// <summary>
/// Метрики и статистика для страницы инфографики: <c>/api/info</c>, <c>/api/metrics*</c>,
/// <c>/api/per-ip</c> и <c>/api/dc-check</c>. Все обработчики — обёртки над CQRS-запросами
/// в Application, поэтому файл содержит только трансляцию результата в JSON.
/// </summary>
internal static partial class WebApiEndpoints
{
    /// <summary>
    /// Регистрирует группы «чтение статистики» и проверку доступности DC.
    /// </summary>
    /// <param name="app">Построенное веб-приложение.</param>
    private static WebApplication MapMetricsEndpoints(this WebApplication app)
    {
        // F-3.6: версия, uptime, состояние подсистем и действующие лимиты.
        // F-7.8: состояние слушателя, число перезапусков и время последнего перезапуска.
        app.MapGet("/api/info", async (IMessageBus bus, CancellationToken cancellationToken) =>
                Results.Json(
                    await bus.InvokeAsync<InfoDto>(new GetInfoQuery(), cancellationToken),
                    JsonOptions))
            // F-1.12: явная схема ответа — из IResult Swashbuckle тип не выводит.
            .Produces<InfoDto>(StatusCodes.Status200OK);

        // F-3.2: снимок счётчиков в JSON — источник данных для страницы инфографики.
        app.MapGet("/api/metrics", async (IMessageBus bus, CancellationToken cancellationToken) =>
                Results.Json(
                    await bus.InvokeAsync<MetricsDto>(new GetMetricsQuery(), cancellationToken),
                    JsonOptions))
            .Produces<MetricsDto>(StatusCodes.Status200OK);

        // F-3.3: временной ряд из кольцевого буфера. Окно и шаг ограничены разумными
        // пределами, чтобы запрос не мог потребовать неограниченный объём работы.
        app.MapGet(
                "/api/metrics/timeseries",
                async (IMessageBus bus, CancellationToken cancellationToken, int? window, int? step) =>
                    Results.Json(
                        await bus.InvokeAsync<TimeseriesDto>(
                            new GetTimeseriesQuery(window, step),
                            cancellationToken),
                        JsonOptions))
            .Produces<TimeseriesDto>(StatusCodes.Status200OK);

        // F-3.5 / F-4.7 / F-9.4: страница списка пар «IP, токен», отсортированного по трафику.
        // offset — смещение, limit — размер страницы (50 по умолчанию, 500 максимум),
        // q — префиксный фильтр по адресу, group — разрез (pair по умолчанию, ip, token),
        // token — фильтр по идентификатору токена.
        app.MapGet(
                "/api/per-ip",
                async (
                    IMessageBus bus,
                    CancellationToken cancellationToken,
                    int? offset,
                    int? limit,
                    string? q,
                    string? group,
                    string? token) =>
                    Results.Json(
                        await bus.InvokeAsync<PerIpPageDto>(
                            new GetPerIpQuery(offset, limit, q, group, token),
                            cancellationToken),
                        JsonOptions))
            .Produces<PerIpPageDto>(StatusCodes.Status200OK);

        // F-9.5: агрегаты по токену целиком, без разреза по адресам — для блока «Токены доступа».
        app.MapGet("/api/metrics/by-token", async (IMessageBus bus, CancellationToken cancellationToken) =>
                Results.Json(
                    await bus.InvokeAsync<IReadOnlyList<TokenUsageDto>>(new GetTokenUsageQuery(), cancellationToken),
                    JsonOptions))
            .Produces<IReadOnlyList<TokenUsageDto>>(StatusCodes.Status200OK);

        // F-9.x: проверка доступности дата-центров прямо с хоста прокси. Проверяются
        // четыре маршрута до каждого DC (прямой WebSocket, прямой TCP, CF-фронтинг,
        // CF Worker), чтобы понять, какой путь реально открыт из сети развёртывания.
        // Результаты — это видимость сети именно с сервера, а не с машины клиента.
        app.MapPost("/api/dc-check", async (IMessageBus bus, CancellationToken cancellationToken) =>
                Results.Json(
                    await bus.InvokeAsync<DcCheckReport>(new RunDcCheckQuery(), cancellationToken),
                    JsonOptions))
            .Produces<DcCheckReport>(StatusCodes.Status200OK);

        return app;
    }
}
