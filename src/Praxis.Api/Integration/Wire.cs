using System.Text.Json;
using System.Text.Json.Serialization;

namespace Praxis.Api.Integration;

/// <summary>The knowledge/1 messages. Every object is closed: unknown or repeated members are refused.</summary>
public static class Wire
{
    public const string ContractHeader = "X-Praxis-Contract";
    public const string Contract = "knowledge/1.0";

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true
    };

    public sealed record PairRequest(string Code);

    public sealed record PairResponse(string GrantId, string RenewalSecret);

    public sealed record TokenRequest(string GrantId, string RenewalSecret);

    public sealed record TokenResponse(string AccessToken, string ExpiresAt, string RenewalSecret);

    public sealed record AuthorizationResponse(string AuthorizationRevision, string GrantExpiresAt);

    public sealed record SearchRequest(string Query, int Limit, JsonElement SourceIds = default);

    public sealed record Locator(int ByteOffset, int ByteLength);

    public sealed record Citation(string SourceId, string ItemId, int RevisionId, string SourceDigest, string ProcessorKey,
        string TextDigest, Locator Locator);

    public sealed record Hit(Citation Citation, string Title, string Excerpt);

    public sealed record SearchResponse(string AuthorizationRevision, IReadOnlyList<Hit> Hits);

    public sealed record OpenRequest(Citation Citation);

    public sealed record OpenResponse(string AuthorizationRevision, string Title, int TextByteOffset, string Text);

    public sealed record Problem(string Type, string Title, int Status, string Code, string RequestId);

    public sealed record Discovery(string Address, int Port, IReadOnlyList<string> Contracts, int ProcessId, string StartedAt);

    public static string Timestamp(DateTimeOffset time) => time.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", System.Globalization.CultureInfo.InvariantCulture);
}
