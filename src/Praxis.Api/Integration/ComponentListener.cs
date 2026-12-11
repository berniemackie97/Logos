using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Praxis.Infrastructure.Persistence;
using Praxis.Infrastructure.Persistence.Integration;

namespace Praxis.Api.Integration;

/// <summary>
/// The private TLS endpoint for component grants, separate from the health host. It binds numeric
/// loopback only, ignores host configuration that could widen that, and serves only a fixture root.
/// </summary>
public sealed class ComponentListener : IAsyncDisposable
{
    private const int MaximumBodyBytes = 256 * 1024;
    private const int MaximumHeaderBytes = 16 * 1024;

    private readonly WebApplication app;
    private readonly SqliteCatalog catalog;
    private readonly X509Certificate2 certificate;
    private readonly string discoveryPath;

    private ComponentListener(WebApplication app, SqliteCatalog catalog, X509Certificate2 certificate, string discoveryPath,
        Wire.Discovery discovery)
    {
        this.app = app;
        this.catalog = catalog;
        this.certificate = certificate;
        this.discoveryPath = discoveryPath;
        Discovery = discovery;
    }

    public Wire.Discovery Discovery { get; }

    public static async Task<ComponentListener> StartAsync(string fixtureRoot, string discoveryPath, int port, TimeProvider clock,
        CancellationToken cancellationToken, Action? beforeResponse = null, TimeSpan? deadline = null)
    {
        FixtureRoot root = FixtureRoot.Validate(fixtureRoot);
        ComponentGrantStore grants = root.OpenGrants(clock);
        SqliteCatalog catalog = root.OpenCatalog(clock);
        X509Certificate2? certificate = null;
        try
        {
            // Nothing can change the catalog while this process holds it, so the list stays accurate.
            grants.PublishGrantableSources(catalog.Scoped.GrantableSources());
            certificate = grants.Certificate();

            WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = [] });
            builder.Logging.ClearProviders();
            X509Certificate2 serving = certificate;
            builder.WebHost.UseKestrelHttpsConfiguration();
            builder.WebHost.ConfigureKestrel(server =>
            {
                server.Configure(new ConfigurationBuilder().Build(), reloadOnChange: false);
                server.AddServerHeader = false;
                server.Limits.MaxRequestBodySize = MaximumBodyBytes;
                server.Limits.MaxRequestHeadersTotalSize = MaximumHeaderBytes;
                server.Limits.MaxConcurrentConnections = 32;
                server.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(10);
                server.Limits.KeepAliveTimeout = TimeSpan.FromSeconds(10);
                server.Listen(IPAddress.Loopback, port, listen => listen.UseHttps(serving));
            });
            WebApplication app = builder.Build();
            ComponentRequests requests = new(grants, catalog, clock) { BeforeResponse = beforeResponse, Deadline = deadline ?? TimeSpan.FromSeconds(30) };
            app.Run(requests.HandleAsync);
            await app.StartAsync(cancellationToken);

            int bound = new Uri(app.Urls.Single()).Port;
            requests.Bind(bound);
            Wire.Discovery discovery = new("127.0.0.1", bound, [Wire.Contract], Environment.ProcessId, Wire.Timestamp(clock.GetUtcNow()));
            WriteDiscovery(discoveryPath, discovery);
            return new ComponentListener(app, catalog, certificate, discoveryPath, discovery);
        }
        catch
        {
            certificate?.Dispose();
            catalog.Dispose();
            throw;
        }
    }

    public Task WaitForShutdownAsync(CancellationToken cancellationToken) => app.WaitForShutdownAsync(cancellationToken);

    public async ValueTask DisposeAsync()
    {
        File.Delete(discoveryPath);
        await app.DisposeAsync();
        catalog.Dispose();
        certificate.Dispose();
    }

    private static void WriteDiscovery(string path, Wire.Discovery discovery)
    {
        string directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(directory);
        string temporary = path + "." + Environment.ProcessId + ".tmp";
        FileStreamOptions options = new() { Mode = FileMode.Create, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using (FileStream stream = new(temporary, options))
        {
            JsonSerializer.Serialize(stream, discovery, Wire.Json);
        }

        File.Move(temporary, path, overwrite: true);
    }
}
