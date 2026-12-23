using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using TgWsProxy.Application.Abstractions;
using TgWsProxy.Application.Logic;
using TgWsProxy.Domain;
using TgWsProxy.Infrastructure;
using TgWsProxy.Infrastructure.Instances;
using TgWsProxy.Infrastructure.Session;
using TgWsProxy.Infrastructure.Wire;

namespace TgWsProxy.Test;

/// <summary>
/// Страховка от регрессии P0-2 (<c>docs/code-review-2026-12-07.md</c>): лог запуска не должен
/// содержать секреты токенов в открытом виде (N-8/§3.4). Ссылки dd/ee несут hex секрета, поэтому
/// они доступны только через защищённый <c>GET /api/tokens/{id}/link</c>, а в лог попадает лишь маска.
/// </summary>
public class StartupSecretLoggingTests
{
    [Fact]
    public async Task LogLinks_DoesNotPrintFullTokenSecret()
    {
        const string secret = "0123456789abcdef0123456789abcdef";
        var config = NewConfig(secret, enabled: true, webProxyEnabled: true);
        var logger = new CapturingLogger<ProxyServer>();

        await NewServer(config, logger).LogLinks();

        var text = logger.Text;
        Assert.DoesNotContain(secret, text, StringComparison.OrdinalIgnoreCase);
        // Маска обязательна: оператор должен понимать, какой токен включён.
        Assert.Contains(SecretMask.Mask(secret), text, StringComparison.Ordinal);
        // Ссылки-приглашения не печатаются вовсе — ни dd, ни ee, ни web.
        Assert.DoesNotContain("tg://proxy", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("t.me/webproxy", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secret=dd", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secret=ee", text, StringComparison.OrdinalIgnoreCase);
        // Fake TLS-домен входит в ee-ссылку как hex, но сам по себе секретом не является.
        Assert.Contains("example.com", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LogLinks_PointsToProtectedLinkEndpoint()
    {
        const string secret = "ffffffffffffffffffffffffffffffff";
        var logger = new CapturingLogger<ProxyServer>();

        await NewServer(NewConfig(secret, enabled: true, webProxyEnabled: false), logger).LogLinks();

        Assert.Contains("/api/tokens/", logger.Text, StringComparison.Ordinal);
        Assert.Contains("no-store", logger.Text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task LogLinks_DisabledToken_IsNotDescribed()
    {
        const string secret = "aaaabbbbccccddddeeeeffff00001111";
        var logger = new CapturingLogger<ProxyServer>();

        await NewServer(NewConfig(secret, enabled: false, webProxyEnabled: false), logger).LogLinks();

        Assert.DoesNotContain(secret, logger.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("no enabled tokens", logger.Text, StringComparison.OrdinalIgnoreCase);
    }

    private static Config NewConfig(string secret, bool enabled, bool webProxyEnabled)
    {
        var config = new Config
        {
            MtProto = new MtProtoConfig { Port = 1443 },
            FakeTlsDomain = "example.com",
        };
        config.Tokens.Add(new ProxyToken { Id = "t1", Name = "phone", Secret = secret, Enabled = enabled });
        config.WebProxy.Enabled = webProxyEnabled;
        return config;
    }

    private static ProxyServer NewServer(Config config, ILogger<ProxyServer> logger)
        => new(
            config,
            new Dictionary<int, string> { [2] = "149.154.167.50:443" },
            new StubSessionHandler(),
            new PeerAccessControl(config),
            new ConnectionLimiter(config),
            new PeerRateLimiter(config),
            new PeerStatsRegistry(config),
            new ActiveSessionRegistry(
                Microsoft.Extensions.Logging.Abstractions.NullLogger<ActiveSessionRegistry>.Instance),
            new ProxyStats(),
            logger);

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        private readonly List<string> _lines = [];

        public string Text
        {
            get
            {
                lock (_lines)
                {
                    return string.Join('\n', _lines);
                }
            }
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var line = formatter(state, exception);
            lock (_lines)
            {
                _lines.Add(line);
            }
        }
    }

    private sealed class StubSessionHandler : IClientSessionHandler
    {
        public Task Handle(
            Socket client,
            ClientContext context,
            ISessionTokenBinding? session,
            CancellationToken cancellationToken) => Task.CompletedTask;

        public void Warmup(CancellationToken cancellationToken)
        {
        }
    }
}
