using System.Collections.Concurrent;
using System.Text.Json;
using Praxis.Application.Integration;
using Praxis.Infrastructure.Persistence;
using Praxis.Infrastructure.Persistence.Integration;

namespace Praxis.Api.Integration;

/// <summary>
/// Every request on the private endpoint: Host and Origin first, then contract version, quotas and
/// credential, and grant state again immediately before the response leaves. Nothing about content,
/// queries, paths or credentials is logged or audited.
/// </summary>
public sealed class ComponentRequests(ComponentGrantStore grants, SqliteCatalog catalog, TimeProvider clock)
{
    private const int ConcurrentRequestsPerGrant = 8;
    private const int MaximumResponseBytes = 512 * 1024;

    private readonly ConcurrentDictionary<Guid, int> active = new();
    private readonly UnauthenticatedLimiter limiter = new(clock);
    private string? host;

    /// <summary>The exact Host value requests must carry, known once the port is bound.</summary>
    public void Bind(int port) => host = "127.0.0.1:" + port.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// The longest a request may take. It is checked before the final grant check, so a response is never sent late;
    /// work already running inside the catalog is not interrupted, only its result is refused.
    /// </summary>
    internal TimeSpan Deadline { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Test hook: runs after a response is built and before grant state is read again.</summary>
    internal Action? BeforeResponse { get; set; }

    public async Task HandleAsync(HttpContext context)
    {
        Guid requestId = Guid.NewGuid();
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        context.Response.Headers.CacheControl = "no-store";
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        deadline.CancelAfter(Deadline);
        try
        {
            object response = await RouteAsync(context, requestId, started, deadline.Token);

            // Escaping can multiply a 64 KiB text by six; the whole body is measured before anything is sent.
            byte[] payload = JsonSerializer.SerializeToUtf8Bytes(response, response.GetType(), Wire.Json);
            if (payload.Length > MaximumResponseBytes)
            {
                throw Refusal.Internal();
            }

            context.Response.ContentType = "application/json; charset=utf-8";
            await context.Response.Body.WriteAsync(payload, deadline.Token);
        }
        catch (Exception exception) when (!context.Response.HasStarted && !context.RequestAborted.IsCancellationRequested)
        {
            Refusal refusal = exception switch
            {
                Refusal known => known,
                BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge } => Refusal.TooLarge(),
                BadHttpRequestException or JsonException => Refusal.InvalidRequest(),
                IntegrationStoreException or IOException or OperationCanceledException => Refusal.Unavailable(),
                _ => Refusal.Internal()
            };
            context.Response.StatusCode = refusal.Status;
            await context.Response.WriteAsJsonAsync(refusal.ToProblem(requestId), Wire.Json, "application/problem+json",
                context.RequestAborted);
        }
    }

    private async Task<object> RouteAsync(HttpContext context, Guid requestId, long started, CancellationToken cancellationToken)
    {
        HttpRequest request = context.Request;
        if (host is null || request.Headers.Host.Count != 1 || request.Headers.Host[0] != host || request.Headers.ContainsKey("Origin"))
        {
            throw Refusal.Forbidden();
        }

        if (request.Headers[Wire.ContractHeader] is not [Wire.Contract])
        {
            throw Refusal.UnsupportedContract();
        }

        return (request.Method, request.Path.Value) switch
        {
            ("POST", "/v1/pair") => await UnauthenticatedAsync(requestId, "pair", async () =>
            {
                Wire.PairRequest body = await ReadAsync<Wire.PairRequest>(request, cancellationToken);
                PairedCredential paired = grants.Pair(body.Code) ?? throw Refusal.Unauthorized();
                return (paired.GrantId, (object)new Wire.PairResponse(paired.GrantId.ToString("D"), paired.RenewalSecret));
            }),
            ("POST", "/v1/token") => await UnauthenticatedAsync(requestId, "token", async () =>
            {
                Wire.TokenRequest body = await ReadAsync<Wire.TokenRequest>(request, cancellationToken);
                IssuedToken issued = (Guid.TryParseExact(body.GrantId, "D", out Guid grantId)
                    ? grants.Renew(grantId, body.RenewalSecret) : null) ?? throw Refusal.Unauthorized();
                return (issued.GrantId, (object)new Wire.TokenResponse(issued.AccessToken, Wire.Timestamp(issued.ExpiresUtc), issued.RenewalSecret));
            }),
            ("GET", "/v1/authorization") => await AuthorizedAsync(request, requestId, "authorization", started, cancellationToken, access =>
                Task.FromResult<object>(catalog.Scoped.WithView(access.SourceIds, view =>
                    new Wire.AuthorizationResponse(Revision(view), Wire.Timestamp(access.GrantExpiresUtc)), cancellationToken))),
            ("POST", "/v1/knowledge/search") => await AuthorizedAsync(request, requestId, "search", started, cancellationToken, async access =>
            {
                Wire.SearchRequest body = await ReadAsync<Wire.SearchRequest>(request, cancellationToken);
                return catalog.Scoped.WithView(access.SourceIds, view =>
                    new Wire.SearchResponse(Revision(view), KnowledgeQueries.Search(view, body, cancellationToken)), cancellationToken);
            }),
            ("POST", "/v1/knowledge/open") => await AuthorizedAsync(request, requestId, "open", started, cancellationToken, async access =>
            {
                Wire.OpenRequest body = await ReadAsync<Wire.OpenRequest>(request, cancellationToken);
                return catalog.Scoped.WithView(access.SourceIds, view =>
                {
                    (string title, int offset, string text) = KnowledgeQueries.Open(view, body.Citation);
                    return new Wire.OpenResponse(Revision(view), title, offset, text);
                }, cancellationToken);
            }),
            _ => throw Refusal.NotFound()
        };
    }

    private string Revision(ScopedView view) => AuthorizationRevision.Compute(grants.RevisionKey(), view.Sources);

    private async Task<object> UnauthenticatedAsync(Guid requestId, string capability, Func<Task<(Guid GrantId, object Response)>> work)
    {
        if (!limiter.TryEnter())
        {
            throw Refusal.RateLimited();
        }

        try
        {
            (Guid grantId, object response) = await work();
            grants.Audit(grantId, capability, "ok", requestId);
            return response;
        }
        catch (Refusal refusal)
        {
            limiter.RecordFailure();
            grants.Audit(null, capability, refusal.Code, requestId);
            throw;
        }
        finally
        {
            limiter.Leave();
        }
    }

    private async Task<object> AuthorizedAsync(HttpRequest request, Guid requestId, string capability,
        long started, CancellationToken cancellationToken, Func<GrantedAccess, Task<object>> work)
    {
        string? token = request.Headers.Authorization is [{ } value] && value.StartsWith("Bearer ", StringComparison.Ordinal)
            ? value["Bearer ".Length..] : null;
        GrantedAccess access = grants.Authenticate(token) ?? throw Refusal.Unauthorized();
        if (active.AddOrUpdate(access.GrantId, 1, (_, count) => count + 1) > ConcurrentRequestsPerGrant)
        {
            active.AddOrUpdate(access.GrantId, 0, (_, count) => count - 1);
            throw Refusal.RateLimited();
        }

        try
        {
            string outcome = "ok";
            try
            {
                object response = await work(access);
                BeforeResponse?.Invoke();
                cancellationToken.ThrowIfCancellationRequested();

                // The timer above can be late on a busy machine; elapsed time is what the deadline means.
                if (System.Diagnostics.Stopwatch.GetElapsedTime(started) > Deadline)
                {
                    throw new OperationCanceledException();
                }

                return grants.Standing(access, token!) switch
                {
                    GrantStanding.Current => response,
                    GrantStanding.ScopeChanged => throw Refusal.Unavailable(),
                    _ => throw Refusal.Unauthorized()
                };
            }
            catch (Refusal refusal)
            {
                outcome = refusal.Code;
                throw;
            }
            catch (Exception)
            {
                outcome = "error";
                throw;
            }
            finally
            {
                // A response is not sent unless its audit record was written.
                grants.Audit(access.GrantId, capability, outcome, requestId);
            }
        }
        finally
        {
            active.AddOrUpdate(access.GrantId, 0, (_, count) => count - 1);
        }
    }

    private static async Task<T> ReadAsync<T>(HttpRequest request, CancellationToken cancellationToken)
    {
        if (request.ContentLength > request.HttpContext.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>()?.MaxRequestBodySize)
        {
            throw Refusal.TooLarge();
        }

        return await JsonSerializer.DeserializeAsync<T>(request.Body, Wire.Json, cancellationToken) ?? throw Refusal.InvalidRequest();
    }
}
