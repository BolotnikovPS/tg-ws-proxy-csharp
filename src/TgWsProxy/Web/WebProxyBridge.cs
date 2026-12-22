using System.Buffers.Text;
using System.Globalization;
using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using TgWsProxy.Domain;
using TgWsProxy.Infrastructure.WebProxy;

namespace TgWsProxy.Web;

/// <summary>
/// Bridge-листенер WEB proxy (browser-relay): динамическая bridge-страница на <c>GET /?bridge=…</c>
/// и HTTPS long-poll носитель на <c>{base}api/v1/{session,up,down}</c> (SPEC §1/§2). Делит один
/// Kestrel-хост с панелью, но слушает отдельный порт <see cref="WebProxyConfig.Port"/>, поэтому
/// маршруты различаются по <see cref="ConnectionInfo.LocalPort"/>. Регистрируется до статических
/// файлов панели, чтобы перехватывать корень bridge-порта.
/// </summary>
internal static class WebProxyBridge
{
    // Пределы контракта (MaxCreateBodyBytes, MaxBodyBytes, CarrierBatchBytes), заголовки
    // (PermissionsPolicy) и префиксы подпротокола carrier'а объявлены в Domain — в
    // AppConstants.Carrier. Локальных копий здесь больше нет: сервер и bridge-страница
    // обязаны считать размеры батчей и префиксы протокола по одному источнику.
    private static readonly TimeSpan LongPollTimeout = TimeSpan.FromSeconds(25);

    /// <summary>Регистрирует bridge-конвейер: carrier-API и маршруты bridge-сайта.</summary>
    public static WebApplication MapWebProxyBridge(this WebApplication app)
    {
        // Носитель websocket (F-W.24): апгрейд обслуживает только bridge-порт, панель не затрагивается.
        app.UseWebSockets(new WebSocketOptions
        {
            KeepAliveInterval = TimeSpan.FromSeconds(30),
        });

        app.Use(async (context, next) =>
        {
            var cfg = context.RequestServices.GetRequiredService<Config>();
            if (!cfg.WebProxy.Enabled || context.Connection.LocalPort != cfg.WebProxy.Port)
            {
                await next();
                return;
            }

            var basePath = BridgeCapabilityVerifier.NormalizeBasePath(cfg.WebProxy.BasePath);
            var basePrefix = Base(basePath);
            var rawPath = context.Request.Path.Value ?? "/";

            if (rawPath.StartsWith(basePrefix, StringComparison.Ordinal))
            {
                switch (rawPath[basePrefix.Length..])
                {
                    case "api/v1/session":
                    case "api/v1/up":
                    case "api/v1/down":
                    case "api/v1/ws":
                        await HandleApiAsync(context, rawPath[basePrefix.Length..]);
                        return;
                }
            }

            if (IsBridgeRoot(rawPath, basePath))
            {
                await ServeBridgeAsync(context, cfg, basePath);
                return;
            }

            // Bridge-порт обслуживает только bridge-маршруты; панель сюда не просачивается.
            context.Response.StatusCode = StatusCodes.Status404NotFound;
        });

        return app;
    }

    /// <summary>Префикс carrier-эндпоинтов: <c>/</c> либо <c>/slug/</c> (всегда с хвостовым слэшем).</summary>
    private static string Base(string basePath) => basePath.Length == 0 ? "/" : "/" + basePath + "/";

    private static bool IsBridgeRoot(string rawPath, string basePath)
    {
        if (basePath.Length == 0)
        {
            return rawPath == "/";
        }

        return rawPath == "/" + basePath || rawPath == "/" + basePath + "/";
    }

    // ---------------------------------------------------------------------
    // Bridge-страница
    // ---------------------------------------------------------------------

    private static async Task ServeBridgeAsync(HttpContext context, Config cfg, string basePath)
    {
        var logger = GetLogger(context);
        try
        {
            var request = context.Request;
            if (!HttpMethods.IsGet(request.Method))
            {
                NotFound(context);
                return;
            }

            // Точно один параметр query: bridge=<43-char capability>.
            var query = request.Query;
            if (query.Count != 1 || !query.TryGetValue("bridge", out var capabilityValues)
                || capabilityValues.Count != 1)
            {
                NotFound(context);
                return;
            }

            var capability = capabilityValues[0]!;
            if (capability.Length != 43)
            {
                NotFound(context);
                return;
            }

            var relay = context.RequestServices.GetRequiredService<IWebProxyRelaySession>();
            var host = request.Host.Host;
            var token = relay.ResolveToken(host, capability);
            if (token is null)
            {
                NotFound(context);
                return;
            }

            var manager = context.RequestServices.GetRequiredService<WebProxySessionManager>();
            var bootstrap = manager.IssueBootstrap(token);

            var publicHost = WebProxyLinkBuilder.ResolveBridgeHost(cfg) ?? host;
            var relayBase = "https://" + publicHost + Base(basePath);
            var nonce = GenerateNonce();

            var html = WebProxyBridgePage.Template
                .Replace("__NONCE__", nonce, StringComparison.Ordinal)
                .Replace("__RELAY_BASE__", JsonEncode(relayBase), StringComparison.Ordinal)
                .Replace("__BOOTSTRAP__", JsonEncode(bootstrap), StringComparison.Ordinal)
                .Replace("__CARRIER_MODE__", JsonEncode(manager.CurrentCarrierMode), StringComparison.Ordinal)
                .Replace("__BATCH_LIMIT__", AppConstants.Carrier.CarrierBatchBytes.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);

            var response = context.Response;
            response.StatusCode = StatusCodes.Status200OK;
            response.ContentType = "text/html; charset=utf-8";
            response.Headers.ContentSecurityPolicy = BuildCsp(nonce, publicHost);
            response.Headers.CacheControl = "no-store";
            response.Headers["Referrer-Policy"] = "no-referrer";
            response.Headers.XContentTypeOptions = "nosniff";
            response.Headers["X-DNS-Prefetch-Control"] = "off";
            response.Headers["Permissions-Policy"] = AppConstants.Carrier.PermissionsPolicy;

            var body = Encoding.UTF8.GetBytes(html);
            response.ContentLength = body.Length;
            await response.Body.WriteAsync(body, context.RequestAborted);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "web-proxy bridge page failed");
            context.Abort();
        }
    }

    // ---------------------------------------------------------------------
    // Carrier API
    // ---------------------------------------------------------------------

    private static async Task HandleApiAsync(HttpContext context, string suffix)
    {
        var logger = GetLogger(context);
        try
        {
            var request = context.Request;

            // Носитель websocket авторизуется подпротоколом, а не заголовком Authorization (F-W.24).
            if (suffix == "api/v1/ws")
            {
                await HandleWebSocketAsync(context);
                return;
            }

            // Остальные carrier-запросы — без query и с единственным Authorization-заголовком.
            if (request.QueryString.HasValue || request.Headers.Authorization.Count > 1)
            {
                NotFound(context);
                return;
            }

            if (!TryParseBearer(request.Headers.Authorization.ToString(), out var token))
            {
                NotFound(context);
                return;
            }

            switch (suffix)
            {
                case "api/v1/session":
                    await HandleSessionAsync(context, token);
                    break;
                case "api/v1/up":
                    await HandleUpAsync(context, token);
                    break;
                case "api/v1/down":
                    await HandleDownAsync(context, token);
                    break;
                default:
                    NotFound(context);
                    break;
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "web-proxy carrier request failed");
            context.Abort();
        }
    }

    private static async Task HandleSessionAsync(HttpContext context, string token)
    {
        var manager = context.RequestServices.GetRequiredService<WebProxySessionManager>();
        var request = context.Request;
        var ct = context.RequestAborted;

        if (HttpMethods.IsDelete(request.Method))
        {
            if (!await IsEmptyBodyAsync(request, ct) || request.ContentType is not null)
            {
                NotFound(context);
                return;
            }

            if (!manager.CloseSession(token))
            {
                NotFound(context);
                return;
            }

            context.Response.Headers.CacheControl = "no-store";
            context.Response.StatusCode = StatusCodes.Status204NoContent;
            return;
        }

        if (!HttpMethods.IsPost(request.Method) || !IsBinaryContentType(request.ContentType))
        {
            NotFound(context);
            return;
        }

        var (body, bodyStatus) = await ReadBodyAsync(request, AppConstants.Carrier.MaxCreateBodyBytes, ct);
        if (bodyStatus == BodyReadStatus.TooLarge)
        {
            PayloadTooLarge(context);
            return;
        }

        if (body is null)
        {
            NotFound(context);
            return;
        }

        var peer = ResolvePeer(context);
        var result = manager.CreateSession(token, body, peer, "web-proxy|" + context.Connection.Id);

        switch (result.Status)
        {
            case WebProxyCreateStatus.Ok:
                var response = context.Response;
                response.Headers.CacheControl = "no-store";
                response.ContentType = "application/octet-stream";
                response.Headers["X-Session-Token"] = result.SessionToken;
                response.Headers["X-Carrier-Mode"] = result.CarrierMode;
                response.Headers["X-Down-Cursor"] = "0";
                response.StatusCode = StatusCodes.Status200OK;
                response.ContentLength = result.Welcome!.Length;
                await response.Body.WriteAsync(result.Welcome, ct);
                return;

            case WebProxyCreateStatus.Busy:
                context.Response.Headers.CacheControl = "no-store";
                context.Response.Headers.RetryAfter = "1";
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                return;

            default:
                NotFound(context);
                return;
        }
    }

    private static async Task HandleUpAsync(HttpContext context, string token)
    {
        var manager = context.RequestServices.GetRequiredService<WebProxySessionManager>();
        var request = context.Request;
        var ct = context.RequestAborted;

        if (!HttpMethods.IsPost(request.Method) || !IsBinaryContentType(request.ContentType))
        {
            NotFound(context);
            return;
        }

        if (!TryParseCanonicalUint(request.Headers["X-Up-Seq"].ToString(), out var sequence)
            || sequence == 0)
        {
            NotFound(context);
            return;
        }

        var session = manager.GetSession(token);
        if (session is null || !IsHttpsCarrier(session))
        {
            NotFound(context);
            return;
        }

        var (body, bodyStatus) = await ReadBodyAsync(request, AppConstants.Carrier.MaxBodyBytes, ct);
        if (bodyStatus == BodyReadStatus.TooLarge)
        {
            PayloadTooLarge(context);
            return;
        }

        if (body is null)
        {
            NotFound(context);
            return;
        }

        var result = await session.ProcessUpAsync(sequence, body, ct);
        if (!result.Accepted)
        {
            NotFound(context);
            return;
        }

        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers["X-Up-Ack"] = result.Ack.ToString(CultureInfo.InvariantCulture);
        context.Response.StatusCode = StatusCodes.Status204NoContent;
    }

    private static async Task HandleDownAsync(HttpContext context, string token)
    {
        var manager = context.RequestServices.GetRequiredService<WebProxySessionManager>();
        var request = context.Request;
        var ct = context.RequestAborted;

        if (!HttpMethods.IsPost(request.Method) || request.ContentType is not null)
        {
            NotFound(context);
            return;
        }

        if (!TryParseCanonicalUint(request.Headers["X-Down-Cursor"].ToString(), out var cursor))
        {
            NotFound(context);
            return;
        }

        var session = manager.GetSession(token);
        if (session is null || !IsHttpsCarrier(session))
        {
            NotFound(context);
            return;
        }

        if (!await IsEmptyBodyAsync(request, ct))
        {
            NotFound(context);
            return;
        }

        // Long-poll: ждём данных, закрытия сессии либо 25-секундного таймаута.
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(LongPollTimeout);

        WebProxyDownlink downlink;
        try
        {
            downlink = await session.PollAsync(cursor, cts.Token);
        }
        catch (InvalidDataException)
        {
            NotFound(context);
            return;
        }

        if (ct.IsCancellationRequested)
        {
            // Клиент оборвал соединение — писать некуда.
            return;
        }

        var response = context.Response;
        response.Headers.CacheControl = "no-store";
        response.Headers["X-Down-Cursor"] = downlink.Cursor.ToString(CultureInfo.InvariantCulture);

        if (downlink.Closed || downlink.Batch is null)
        {
            response.StatusCode = downlink.Closed
                ? StatusCodes.Status404NotFound
                : StatusCodes.Status204NoContent;
            return;
        }

        response.StatusCode = StatusCodes.Status200OK;
        response.ContentType = "application/octet-stream";
        response.ContentLength = downlink.Batch.Length;
        await response.Body.WriteAsync(downlink.Batch, ct);
    }

    // ---------------------------------------------------------------------
    // Носитель websocket
    // ---------------------------------------------------------------------

    // Префиксы подпротокола (одиночный — tproxy-v1., полосовой — tproxy-lane-v1., который
    // отклоняется) объявлены в AppConstants.Carrier вместе с остальным контрактом носителя.

    /// <summary>
    /// <c>GET {base}api/v1/ws</c>: апгрейд в WebSocket и дуплексный обмен батчами relay-кадров.
    /// Авторизация — подпротокол <c>tproxy-v1.&lt;session-token&gt;</c> (F-W.24): session-токен
    /// выдаётся только после погашения bootstrap, поэтому подделка без bridge-страницы невозможна.
    /// </summary>
    private static async Task HandleWebSocketAsync(HttpContext context)
    {
        var logger = GetLogger(context);
        var request = context.Request;

        // Контракт носителя: GET без query, без Authorization и Cookie, ровно один подпротокол.
        if (!HttpMethods.IsGet(request.Method)
            || request.QueryString.HasValue
            || request.Headers.Authorization.Count != 0
            || request.Headers.Cookie.Count != 0
            || !context.WebSockets.IsWebSocketRequest)
        {
            NotFound(context);
            return;
        }

        var protocols = request.Headers.SecWebSocketProtocol;
        if (protocols.Count != 1)
        {
            NotFound(context);
            return;
        }

        var protocol = protocols[0]!;
        if (!protocol.StartsWith(AppConstants.Carrier.WebSocketProtocolPrefix, StringComparison.Ordinal))
        {
            if (protocol.StartsWith(AppConstants.Carrier.WebSocketLaneProtocolPrefix, StringComparison.Ordinal))
            {
                logger.LogDebug("web-proxy websocket: lane carrier requested but not supported");
            }

            NotFound(context);
            return;
        }

        var token = protocol[AppConstants.Carrier.WebSocketProtocolPrefix.Length..];
        if (!IsCanonicalBearer(token))
        {
            NotFound(context);
            return;
        }

        var manager = context.RequestServices.GetRequiredService<WebProxySessionManager>();
        var session = manager.GetSession(token);
        if (session is null || !string.Equals(session.CarrierMode, "websocket", StringComparison.Ordinal))
        {
            // Сессия неизвестна либо создана под другим носителем — смешивать каналы нельзя.
            NotFound(context);
            return;
        }

        if (!session.TryAcquireWebSocketCarrier())
        {
            logger.LogDebug("web-proxy websocket: session already has an active websocket carrier");
            NotFound(context);
            return;
        }

        using var socket = await context.WebSockets.AcceptWebSocketAsync(protocol);
        try
        {
            var channel = new WebSocketRelayChannel(socket);
            await WebProxyWebSocketCarrier.RunAsync(
                session,
                channel,
                LongPollTimeout * 2,
                logger,
                context.RequestAborted);
        }
        finally
        {
            session.ReleaseWebSocketCarrier();
        }

        if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
        {
            using var closeCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try
            {
                await socket.CloseAsync(
                    WebSocketCloseStatus.NormalClosure,
                    "carrier closed",
                    closeCts.Token);
            }
            catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or IOException)
            {
                // Соединение уже разорвано — закрывать нечего.
            }
        }
    }

    /// <summary>Сессия создана под носителем <c>https</c> (long-poll).</summary>
    private static bool IsHttpsCarrier(WebProxyHttpSession session)
        => string.Equals(session.CarrierMode, "https", StringComparison.Ordinal);

    /// <summary>Канонический bearer: 32 байта в base64url без выравнивания (43 символа).</summary>
    private static bool IsCanonicalBearer(string token)
    {
        if (token.Length != 43)
        {
            return false;
        }

        Span<byte> decoded = stackalloc byte[32];
        return Base64Url.TryDecodeFromChars(token, decoded, out var written)
            && written == decoded.Length
            && string.Equals(Base64Url.EncodeToString(decoded), token, StringComparison.Ordinal);
    }

    /// <summary>Адаптер ASP.NET Core WebSocket к протокольному каналу носителя.</summary>
    private sealed class WebSocketRelayChannel(WebSocket socket) : IWebProxyWebSocketChannel
    {
        private byte[] _buffer = new byte[64 * 1024];

        public async ValueTask<byte[]?> ReceiveBatchAsync(CancellationToken ct)
        {
            while (true)
            {
                var result = await socket.ReceiveAsync(_buffer.AsMemory(), ct);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    return null;
                }

                if (result.MessageType != WebSocketMessageType.Binary)
                {
                    throw new InvalidOperationException("web-proxy websocket: binary frames required");
                }

                if (result.EndOfMessage)
                {
                    return _buffer.AsSpan(0, result.Count).ToArray();
                }

                // Сообщение пришло фрагментами: дочитываем в тот же буфер, наращивая его до
                // предела контракта (MaxBodyBytes).
                var offset = result.Count;
                while (true)
                {
                    if (offset >= _buffer.Length)
                    {
                        if (_buffer.Length >= AppConstants.Carrier.MaxBodyBytes)
                        {
                            throw new InvalidOperationException("web-proxy websocket: batch exceeds limit");
                        }

                        Array.Resize(ref _buffer, Math.Min(AppConstants.Carrier.MaxBodyBytes, _buffer.Length * 2));
                    }

                    var more = await socket.ReceiveAsync(_buffer.AsMemory(offset), ct);
                    if (more.MessageType == WebSocketMessageType.Close)
                    {
                        return null;
                    }

                    offset += more.Count;
                    if (more.EndOfMessage)
                    {
                        return _buffer.AsSpan(0, offset).ToArray();
                    }
                }
            }
        }

        public async ValueTask SendBatchAsync(ReadOnlyMemory<byte> batch, CancellationToken ct)
            => await socket.SendAsync(batch, WebSocketMessageType.Binary, endOfMessage: true, ct);

        public ValueTask SendPingAsync(CancellationToken ct)
            // Простой держит Kestrel (KeepAliveInterval=30s в WebSocketOptions): он сам шлёт
            // protocol-level ping. Пустое бинарное сообщение здесь недопустимо — клиент принял бы
            // его за пустой батч кадров и отверг сессию.
            => ValueTask.CompletedTask;
    }

    // ---------------------------------------------------------------------
    // Вспомогательные
    // ---------------------------------------------------------------------

    private static ILogger GetLogger(HttpContext context)
        => context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("web-proxy");

    private static void NotFound(HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";
        context.Response.StatusCode = StatusCodes.Status404NotFound;
    }

    /// <summary>Тело больше лимита контракта: 413, чтобы клиент не считал это «сессии нет».</summary>
    private static void PayloadTooLarge(HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";
        context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
        // Тело не вычитано до конца: сигнализируем, что соединение переиспользовать нельзя,
        // иначе остаток кадра будет прочитан как начало следующего запроса. В HTTP/2
        // connection-specific заголовки запрещены — там закрытием потока занимается сам протокол.
        if (context.Request.Protocol.StartsWith("HTTP/1", StringComparison.Ordinal))
        {
            context.Response.Headers.Connection = "close";
        }
    }

    private static bool IsBinaryContentType(string? contentType)
        => string.Equals(contentType, "application/octet-stream", StringComparison.OrdinalIgnoreCase);

    /// <summary>Итог чтения тела: тело, «пусто» и «больше предела» — разные ответы.</summary>
    internal enum BodyReadStatus
    {
        Ok,
        Empty,
        TooLarge,
    }

    /// <summary>
    /// Читает тело с пределом <paramref name="maxBytes"/>.
    ///
    /// При известном Content-Length буфер выделяется сразу нужного размера: POST /api/v1/up
    /// вызывается на каждый кадр, и лишняя пара «MemoryStream + ToArray» здесь заметна.
    /// Для chunked-тела буфер растёт удвоением, но не выше предела.
    /// </summary>
    internal static async Task<(byte[]? Body, BodyReadStatus Status)> ReadBodyAsync(
        HttpRequest request,
        int maxBytes,
        CancellationToken ct)
    {
        var declared = request.ContentLength;

        // Объявленный размер уже больше предела — тело не читаем вовсе.
        if (declared > maxBytes)
        {
            return (null, BodyReadStatus.TooLarge);
        }

        if (declared == 0)
        {
            return (null, BodyReadStatus.Empty);
        }

        if (declared is { } size)
        {
            var exact = new byte[(int)size];
            var filled = 0;
            while (filled < exact.Length)
            {
                var read = await request.Body.ReadAsync(exact.AsMemory(filled), ct);
                if (read == 0)
                {
                    break;
                }

                filled += read;
            }

            if (filled == 0)
            {
                return (null, BodyReadStatus.Empty);
            }

            if (filled < exact.Length)
            {
                // Клиент закрыл поток раньше объявленного размера.
                Array.Resize(ref exact, filled);
            }

            return (exact, BodyReadStatus.Ok);
        }

        var buffer = new byte[Math.Min(maxBytes, AppConstants.Carrier.InitialBodyBufferBytes)];
        var total = 0;
        while (true)
        {
            if (total == buffer.Length)
            {
                if (buffer.Length >= maxBytes)
                {
                    // Предел выбран — отличаем «ровно в предел» от «есть ещё данные».
                    var probe = new byte[1];
                    var extra = await request.Body.ReadAsync(probe, ct);
                    return extra == 0
                        ? (buffer, BodyReadStatus.Ok)
                        : (null, BodyReadStatus.TooLarge);
                }

                Array.Resize(ref buffer, Math.Min(maxBytes, buffer.Length * 2));
            }

            var read = await request.Body.ReadAsync(buffer.AsMemory(total), ct);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        if (total == 0)
        {
            return (null, BodyReadStatus.Empty);
        }

        if (total < buffer.Length)
        {
            Array.Resize(ref buffer, total);
        }

        return (buffer, BodyReadStatus.Ok);
    }

    private static async Task<bool> IsEmptyBodyAsync(HttpRequest request, CancellationToken ct)
    {
        if (request.ContentLength == 0)
        {
            return true;
        }

        if (request.ContentLength is null)
        {
            var single = new byte[1];
            var read = await request.Body.ReadAsync(single, ct);
            return read == 0;
        }

        return false;
    }

    /// <summary>Bearer-токен: 43-char канонический base64url, декодируется ровно в 32 байта.</summary>
    private static bool TryParseBearer(string? authorization, out string token)
    {
        token = "";
        if (string.IsNullOrEmpty(authorization))
        {
            return false;
        }

        const string prefix = "Bearer ";
        if (!authorization.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var candidate = authorization[prefix.Length..];
        if (candidate.Length == 0 || candidate.Contains(' '))
        {
            return false;
        }

        byte[] decoded;
        try
        {
            decoded = System.Buffers.Text.Base64Url.DecodeFromChars(candidate);
        }
        catch (FormatException)
        {
            return false;
        }

        if (decoded.Length != 32 || System.Buffers.Text.Base64Url.EncodeToString(decoded) != candidate)
        {
            return false;
        }

        token = candidate;
        return true;
    }

    /// <summary>Каноническое десятичное без знака: без ведущих нулей и <c>+</c>, без пробелов.</summary>
    private static bool TryParseCanonicalUint(string? value, out long result)
    {
        result = 0;
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        if (value.Length > 1 && value[0] == '0')
        {
            return false;
        }

        if (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out result))
        {
            return false;
        }

        return result >= 0 && result.ToString(CultureInfo.InvariantCulture) == value;
    }

    private static IPAddress? ResolvePeer(HttpContext context)
    {
        var remote = context.Connection.RemoteIpAddress;

        // X-Forwarded-For доверяем только от петлевого (same-host) обратного прокси.
        // Иначе клиент подделал бы адрес напрямую и обошёл бы per-IP лимиты сессий.
        if (IsTrustedProxy(remote))
        {
            var forwarded = context.Request.Headers["X-Forwarded-For"].ToString();
            if (!string.IsNullOrEmpty(forwarded) && !forwarded.Contains(','))
            {
                return IPAddress.TryParse(forwarded.Trim(), out var parsed) ? parsed : null;
            }
        }

        return remote;
    }

    /// <summary>Петлевой адрес: обратный прокси на том же хосте (nginx/HAProxy).</summary>
    private static bool IsTrustedProxy(IPAddress? address)
        => address is not null && IPAddress.IsLoopback(address);

    private static string GenerateNonce()
    {
        Span<byte> bytes = stackalloc byte[18];
        RandomNumberGenerator.Fill(bytes);
        return BridgeCapabilityVerifier.Base64Url.Encode(bytes);
    }

    private static string BuildCsp(string nonce, string host)
        => "default-src 'none'; base-uri 'none'; child-src 'none'; connect-src 'self' wss://" + host
            + "; font-src 'none'; form-action 'none'; frame-ancestors http://127.0.0.1:*; frame-src 'none'; img-src 'none'; manifest-src 'none'; media-src 'none'; object-src 'none'; script-src 'nonce-"
            + nonce + "'; style-src 'none'; worker-src 'none'; sandbox allow-same-origin allow-scripts";

    private static string JsonEncode(string value) => System.Text.Json.JsonSerializer.Serialize(value);
}
