using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Praxis.Api.Integration;
using Praxis.Infrastructure.FileSystem;
using Praxis.Infrastructure.Persistence.Integration;
using Xunit;

namespace Praxis.Api.Tests.Integration;

/// <summary>A disposable fixture root with synthetic sources, and a client that trusts only its certificate.</summary>
internal sealed class ComponentHarness : IAsyncDisposable
{
    internal const string Contract = "knowledge/1.0";

    private readonly string workspace;
    private ComponentListener? listener;

    private ComponentHarness(string workspace, FixtureRoot root)
    {
        this.workspace = workspace;
        Root = root;
    }

    internal ManualClock Clock { get; } = new(DateTimeOffset.UtcNow);

    internal FixtureRoot Root { get; }

    internal TimeSpan ClientTimeout { get; set; } = TimeSpan.FromSeconds(30);

    internal HttpClient? Client { get; private set; }

    internal Wire.Discovery? Discovery => listener?.Discovery;

    internal Dictionary<string, JsonElement> Sources { get; } = [];

    internal static async Task<ComponentHarness> CreateAsync(params (string Name, string Text)[] documents)
    {
        string workspace = FileSystemPaths.Canonicalize(Directory.CreateTempSubdirectory("praxis-component-").FullName);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(workspace, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        ComponentHarness harness = new(workspace, FixtureRoot.Create(Path.Combine(workspace, "root"), TimeProvider.System));
        foreach ((string name, string text) in documents)
        {
            await harness.AddAsync(name, text);
        }

        return harness;
    }

    internal async Task<JsonElement> AddAsync(string name, string text)
    {
        string file = Path.Combine(workspace, name);
        await File.WriteAllTextAsync(file, text, new UTF8Encoding(false));
        JsonElement added = Element(await FixtureDriver.RunAsync("add", Json(new { root = Root.Path, file, name }), Clock, default));
        Sources[name] = added;
        File.Delete(file);
        return added;
    }

    internal Task<object> Verb(string verb, object arguments) =>
        FixtureDriver.RunAsync(verb, Json(arguments), Clock, default);

    internal Guid SourceId(string name) => Guid.Parse(Sources[name].GetProperty("sourceId").GetString()!);

    /// <summary>Creates a grant and pairs, renews, and returns a ready client.</summary>
    internal async Task<(Guid GrantId, string RenewalSecret, string Token)> PairAsync(params string[] names)
    {
        (Guid grantId, string code, string certificate) = await GrantAsync(names);
        return await PairWithAsync(grantId, code, certificate);
    }

    internal async Task<(Guid GrantId, string RenewalSecret, string Token)> PairWithAsync(Guid grantId, string code, string certificate)
    {
        Pin(certificate);
        JsonElement pair = await Body(await Post("/v1/pair", new { code }));
        (string token, string renewal) = await RenewAsync(grantId, pair.GetProperty("renewalSecret").GetString()!);
        return (grantId, renewal, token);
    }

    private string? pinned;

    internal async Task<(Guid GrantId, string Code, string Certificate)> GrantAsync(params string[] names)
    {
        JsonElement bundle = Element(await Verb("grant", new { root = Root.Path, sourceIds = names.Select(name => SourceId(name).ToString("D")) }))
            .GetProperty("bundle");
        Guid grantId = Root.OpenGrants(Clock).List().Select(grant => grant.GrantId).Except(known).Single();
        known.Add(grantId);
        return (grantId, bundle.GetProperty("code").GetString()!, bundle.GetProperty("certificate").GetString()!);
    }

    private readonly HashSet<Guid> known = [];

    internal async Task<(string Token, string Renewal)> RenewAsync(Guid grantId, string secret)
    {
        JsonElement issued = await Body(await Post("/v1/token", new { grantId = grantId.ToString("D"), renewalSecret = secret }));
        return (issued.GetProperty("accessToken").GetString()!, issued.GetProperty("renewalSecret").GetString()!);
    }

    internal async Task StartAsync(Action? beforeResponse = null, TimeSpan? deadline = null)
    {
        listener = await ComponentListener.StartAsync(Root.Path, Path.Combine(Root.IntegrationDirectory, "logos.json"), 0, Clock,
            default, beforeResponse, deadline);
        if (pinned is not null)
        {
            Pin(pinned);
        }
    }

    internal async Task StopAsync()
    {
        Client?.Dispose();
        Client = null;
        if (listener is not null)
        {
            await listener.DisposeAsync();
            listener = null;
        }
    }

    /// <summary>Talks to a listener running in another process.</summary>
    internal void UseServer(int port, string certificatePem)
    {
        remotePort = port;
        Pin(certificatePem);
    }

    private int? remotePort;

    internal void Pin(string certificatePem)
    {
        pinned = certificatePem;
        string hash = Convert.ToHexString(SHA256.HashData(X509Certificate2.CreateFromPem(certificatePem).RawData));
        Client?.Dispose();
        SocketsHttpHandler handler = new() { UseProxy = false };
        handler.SslOptions.RemoteCertificateValidationCallback = (_, certificate, _, _) =>
            certificate is not null && Convert.ToHexString(SHA256.HashData(certificate.GetRawCertData())) == hash;
        Client = new HttpClient(handler) { BaseAddress = new Uri($"https://127.0.0.1:{remotePort ?? listener!.Discovery.Port}"), Timeout = ClientTimeout };
    }

    internal Task<HttpResponseMessage> Post(string path, object body, string? token = null, Action<HttpRequestMessage>? adjust = null) =>
        Send(HttpMethod.Post, path, token, JsonContent.Create(body), adjust);

    internal Task<HttpResponseMessage> PostContent(string path, HttpContent content) =>
        Send(HttpMethod.Post, path, null, content, null);

    internal Task<HttpResponseMessage> Get(string path, string? token = null, Action<HttpRequestMessage>? adjust = null) =>
        Send(HttpMethod.Get, path, token, null, adjust);

    private Task<HttpResponseMessage> Send(HttpMethod method, string path, string? token, HttpContent? content, Action<HttpRequestMessage>? adjust)
    {
        HttpRequestMessage request = new(method, path) { Content = content };
        request.Headers.Add("X-Praxis-Contract", Contract);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        adjust?.Invoke(request);
        return Client!.SendAsync(request);
    }

    internal static async Task<JsonElement> Body(HttpResponseMessage response)
    {
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<JsonElement>(text);
    }

    /// <summary>A refusal with the request id removed, so two refusals can be compared byte for byte.</summary>
    internal static async Task<string> Refusal(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.Equal(expected, response.StatusCode);
        JsonElement problem = JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsStringAsync());
        Assert.True(Guid.TryParseExact(problem.GetProperty("requestId").GetString(), "D", out _));
        return string.Join(",", problem.EnumerateObject().Where(property => property.Name != "requestId").Select(property => property.Value.ToString()));
    }

    internal static JsonElement Element(object value) => JsonSerializer.SerializeToElement(value);

    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(workspace, recursive: true);
    }
}
