using Microsoft.AspNetCore.Http;
using TgWsProxy.Web;

namespace TgWsProxy.Test;

/// <summary>
/// Чтение тела carrier-API (P2-1/P2-2 из docs/code-review-2026-12-07.md).
///
/// Покрываются обе ветки: известный Content-Length (точный буфер без MemoryStream) и
/// chunked-тело (растущий буфер). Отдельно проверяется граница «ровно в предел»: она
/// реализована пробным чтением, и ошибка здесь давала бы 413 на валидный последний кадр.
/// </summary>
public sealed class WebProxyBridgeBodyReadTests
{
    [Fact]
    public async Task DeclaredLength_ReadsWholeBody()
    {
        var payload = "abcdefgh"u8.ToArray();
        var context = Context(payload, declaredLength: payload.Length);

        var (body, status) = await WebProxyBridge.ReadBodyAsync(context.Request, 1024, CancellationToken.None);

        Assert.Equal(WebProxyBridge.BodyReadStatus.Ok, status);
        Assert.Equal(payload, body);
    }

    [Fact]
    public async Task DeclaredLengthLongerThanStream_ShrinksToActual()
    {
        var payload = "abcd"u8.ToArray();
        var context = Context(payload, declaredLength: 16);

        var (body, status) = await WebProxyBridge.ReadBodyAsync(context.Request, 1024, CancellationToken.None);

        Assert.Equal(WebProxyBridge.BodyReadStatus.Ok, status);
        Assert.Equal(payload, body);
    }

    [Fact]
    public async Task DeclaredLengthOverLimit_ReturnsTooLargeWithoutReading()
    {
        var context = Context("ignored"u8.ToArray(), declaredLength: 4096);

        var (body, status) = await WebProxyBridge.ReadBodyAsync(context.Request, 64, CancellationToken.None);

        Assert.Equal(WebProxyBridge.BodyReadStatus.TooLarge, status);
        Assert.Null(body);
    }

    [Fact]
    public async Task EmptyBody_ReturnsEmpty()
    {
        var context = Context([], declaredLength: 0);

        var (body, status) = await WebProxyBridge.ReadBodyAsync(context.Request, 64, CancellationToken.None);

        Assert.Equal(WebProxyBridge.BodyReadStatus.Empty, status);
        Assert.Null(body);
    }

    [Fact]
    public async Task ChunkedBody_UnderLimit_ReturnsOk()
    {
        var payload = "hello"u8.ToArray();
        var context = Context(payload, declaredLength: null);

        var (body, status) = await WebProxyBridge.ReadBodyAsync(context.Request, 64, CancellationToken.None);

        Assert.Equal(WebProxyBridge.BodyReadStatus.Ok, status);
        Assert.Equal(payload, body);
    }

    [Fact]
    public async Task ChunkedBody_ExactlyAtLimit_ReturnsOk()
    {
        var payload = "01234567"u8.ToArray();
        var context = Context(payload, declaredLength: null);

        var (body, status) = await WebProxyBridge.ReadBodyAsync(context.Request, payload.Length, CancellationToken.None);

        Assert.Equal(WebProxyBridge.BodyReadStatus.Ok, status);
        Assert.Equal(payload, body);
    }

    [Fact]
    public async Task ChunkedBody_OverLimit_ReturnsTooLarge()
    {
        var payload = "0123456789"u8.ToArray();
        var context = Context(payload, declaredLength: null);

        var (body, status) = await WebProxyBridge.ReadBodyAsync(context.Request, 8, CancellationToken.None);

        Assert.Equal(WebProxyBridge.BodyReadStatus.TooLarge, status);
        Assert.Null(body);
    }

    private static DefaultHttpContext Context(byte[] payload, long? declaredLength)
    {
        var context = new DefaultHttpContext();
        context.Request.Body = new MemoryStream(payload);
        context.Request.ContentLength = declaredLength;
        return context;
    }
}
