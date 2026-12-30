using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// lib/discord's _discord_post curl in this process (slice 132 of 141 of #252): curl --silent --fail --max-time 5
// -H "Content-Type: application/json" -d "${payload}" "${url}" > /dev/null 2>&1. One POST of the payload's bytes as
// they are, HTTP/1.1 with curl's Accept and Content-Type, no redirect followed, no retry, five seconds for the whole
// request, proxies from the environment; the answer is curl's exit status for it (0 below 400, 22 from 400, 28 when the
// time ran out, 6, 7 and 35 when the name, the connection or TLS failed, 3 for a malformed URL, 1 for a scheme other
// than http and https, 56 otherwise). A URL with no scheme is taken as http://, as curl guesses it. The URL carries the
// webhook's token, so it is never logged or put in an exception: only the status comes back
public static class WebhookSender
{
    public const int POSTED = 0;

    public const int UNSUPPORTED_PROTOCOL = 1;

    public const int MALFORMED_URL = 3;

    public const int NAME_NOT_RESOLVED = 6;

    public const int NOT_CONNECTED = 7;

    public const int HTTP_ERROR = 22;

    public const int TIMED_OUT = 28;

    public const int TLS_FAILED = 35;

    public const int RECEIVE_FAILED = 56;

    public const string USER_AGENT = "Credfeto.Orchestrator";

    private const int FIRST_HTTP_ERROR = 400;

    private static readonly TimeSpan MaxTime = TimeSpan.FromSeconds(5);

    private static readonly Encoding StrictUtf8 = new UTF8Encoding(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true
    );

    private static readonly MediaTypeHeaderValue Json = new("application/json");

    // The payload posted to the URL as curl posted it: curl's exit status
    public static int Post(ReadOnlySpan<byte> payload, ReadOnlySpan<byte> url)
    {
        return Post(payload: payload, url: url, maxTime: MaxTime);
    }

    // As Post with another time limit than curl's five seconds
    public static int Post(ReadOnlySpan<byte> payload, ReadOnlySpan<byte> url, TimeSpan maxTime)
    {
        Uri? target = Target(url: url, refused: out int refused);

        if (target is null)
        {
            return refused;
        }

        using CancellationTokenSource limit = new(maxTime);
        using SocketsHttpHandler handler = Handler();
        using HttpClient client = Client(handler);
        using HttpRequestMessage request = Request(payload: payload.ToArray(), target: target);

        try
        {
            using HttpResponseMessage response = client.Send(
                request: request,
                completionOption: HttpCompletionOption.ResponseContentRead,
                cancellationToken: limit.Token
            );

            return Status(response.StatusCode);
        }
        catch (OperationCanceledException)
        {
            return TIMED_OUT;
        }
        catch (HttpRequestException exception)
        {
            return Failure(exception);
        }
    }

    // As Post, waiting asynchronously; cancelling the token cancels the post (an OperationCanceledException)
    public static ValueTask<int> PostAsync(
        ReadOnlyMemory<byte> payload,
        ReadOnlyMemory<byte> url,
        CancellationToken cancellationToken
    )
    {
        return PostAsync(payload: payload, url: url, maxTime: MaxTime, cancellationToken: cancellationToken);
    }

    // As PostAsync with another time limit than curl's five seconds
    public static async ValueTask<int> PostAsync(
        ReadOnlyMemory<byte> payload,
        ReadOnlyMemory<byte> url,
        TimeSpan maxTime,
        CancellationToken cancellationToken
    )
    {
        Uri? target = Target(url: url.Span, refused: out int refused);

        if (target is null)
        {
            return refused;
        }

        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(maxTime);
        using SocketsHttpHandler handler = Handler();
        using HttpClient client = Client(handler);
        using HttpRequestMessage request = Request(payload: payload.ToArray(), target: target);

        try
        {
            using HttpResponseMessage response = await client.SendAsync(
                request: request,
                completionOption: HttpCompletionOption.ResponseContentRead,
                cancellationToken: limit.Token
            );

            return Status(response.StatusCode);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return TIMED_OUT;
        }
        catch (HttpRequestException exception)
        {
            return Failure(exception);
        }
    }

    // The URL as curl takes it, or null with curl's status for one it refuses
    private static Uri? Target(ReadOnlySpan<byte> url, out int refused)
    {
        string text;

        try
        {
            text = StrictUtf8.GetString(url);
        }
        catch (DecoderFallbackException)
        {
            refused = MALFORMED_URL;

            return null;
        }

        if (!text.Contains("://", StringComparison.Ordinal))
        {
            text = "http://" + text;
        }

        if (
            !Uri.TryCreate(uriString: text, uriKind: UriKind.Absolute, result: out Uri? target)
            || target.Host.Length == 0
        )
        {
            refused = MALFORMED_URL;

            return null;
        }

        if (!IsHttp(target))
        {
            refused = UNSUPPORTED_PROTOCOL;

            return null;
        }

        refused = POSTED;

        return target;
    }

    private static bool IsHttp(Uri url)
    {
        return StringComparer.Ordinal.Equals(x: url.Scheme, y: Uri.UriSchemeHttps)
            || StringComparer.Ordinal.Equals(x: url.Scheme, y: Uri.UriSchemeHttp);
    }

    // A client of its own for each post, as each curl had its own connection: no redirects (curl without -L), no
    // cookies or decompression, the time limit the caller's token
    private static HttpClient Client(SocketsHttpHandler handler)
    {
        return new(handler: handler, disposeHandler: false) { Timeout = Timeout.InfiniteTimeSpan };
    }

    private static SocketsHttpHandler Handler()
    {
        return new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.None,
            UseCookies = false,
        };
    }

    private static HttpRequestMessage Request(byte[] payload, Uri target)
    {
        ByteArrayContent content = new(payload);
        content.Headers.ContentType = Json;
        content.Headers.ContentLength = payload.Length;

        HttpRequestMessage request = new(method: HttpMethod.Post, requestUri: target)
        {
            Content = content,
            Version = HttpVersion.Version11,
            VersionPolicy = HttpVersionPolicy.RequestVersionExact,
        };
        _ = request.Headers.TryAddWithoutValidation(name: "User-Agent", value: USER_AGENT);
        _ = request.Headers.TryAddWithoutValidation(name: "Accept", value: "*/*");

        return request;
    }

    // --fail: an HTTP error is exit 22; anything below 400, a redirect included, is a success
    private static int Status(HttpStatusCode code)
    {
        return (int)code >= FIRST_HTTP_ERROR ? HTTP_ERROR : POSTED;
    }

    private static int Failure(HttpRequestException exception)
    {
        return exception.HttpRequestError switch
        {
            HttpRequestError.NameResolutionError => NAME_NOT_RESOLVED,
            HttpRequestError.ConnectionError => NOT_CONNECTED,
            HttpRequestError.SecureConnectionError => TLS_FAILED,
            _ => RECEIVE_FAILED,
        };
    }
}
