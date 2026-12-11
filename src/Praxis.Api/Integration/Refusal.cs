namespace Praxis.Api.Integration;

/// <summary>A request that ends in one of the contract's fixed problem documents.</summary>
public sealed class Refusal : Exception
{
    private Refusal(int status, string code, string title) : base(code)
    {
        Status = status;
        Code = code;
        Title = title;
    }

    public int Status { get; }

    public string Code { get; }

    public string Title { get; }

    public static Refusal InvalidRequest() => new(400, "invalid_request", "Invalid request");

    public static Refusal UnsupportedContract() => new(400, "unsupported_contract", "Unsupported contract version");

    public static Refusal Unauthorized() => new(401, "unauthorized", "Unauthorized");

    public static Refusal Forbidden() => new(403, "forbidden", "Forbidden");

    public static Refusal NotFound() => new(404, "not_found", "Not found");

    public static Refusal TooLarge() => new(413, "too_large", "Request too large");

    public static Refusal RateLimited() => new(429, "rate_limited", "Too many requests");

    public static Refusal Internal() => new(500, "internal_error", "Internal error");

    public static Refusal Unavailable() => new(503, "unavailable", "Service unavailable");

    public Wire.Problem ToProblem(Guid requestId) =>
        new("https://praxis.local/problems/" + Code, Title, Status, Code, requestId.ToString("D"));
}
