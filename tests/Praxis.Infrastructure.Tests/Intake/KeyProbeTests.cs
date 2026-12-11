using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Xunit;
using Xunit.Abstractions;

namespace Praxis.Infrastructure.Tests.Intake;

public sealed class KeyProbeTests(ITestOutputHelper output)
{
    private static string[] Keys()
    {
        string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Crypto");
        return Directory.Exists(root) ? Directory.GetFiles(root, "*", SearchOption.AllDirectories) : [];
    }

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public void ProbeUserKeySetLifecycle()
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        CertificateRequest request = new("CN=probe", key, HashAlgorithmName.SHA256);
        using X509Certificate2 created = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        byte[] pfx = created.Export(X509ContentType.Pkcs12);
        string[] before = Keys();
        output.WriteLine($"PROBE before={before.Length}");

        X509Certificate2 loaded = X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.UserKeySet);
        string[] during = Keys();
        output.WriteLine($"PROBE afterLoad={during.Length} new={during.Except(before).Count()}");
        string? file = during.Except(before).FirstOrDefault();
        if (file is not null)
        {
            FileSecurity security = new FileInfo(file).GetAccessControl();
            output.WriteLine($"PROBE keyFile acl inheritanceProtected={security.AreAccessRulesProtected}");
            foreach (FileSystemAccessRule rule in security.GetAccessRules(true, true, typeof(System.Security.Principal.NTAccount)))
            {
                output.WriteLine($"PROBE   {rule.AccessControlType} {rule.IdentityReference} {rule.FileSystemRights}");
            }
        }

        loaded.Dispose();
        output.WriteLine($"PROBE afterDispose={Keys().Length} leftover={Keys().Except(before).Count()}");

        X509Certificate2 leaked = X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.UserKeySet);
        _ = leaked.GetHashCode();
        leaked = null!;
        GC.Collect();
        GC.WaitForPendingFinalizers();
        output.WriteLine($"PROBE afterLeakAndGc leftover={Keys().Except(before).Count()}");

        using X509Certificate2 persisted = X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.PersistKeySet);
        output.WriteLine($"PROBE withPersistKeySet leftoverWhileLoaded={Keys().Except(before).Count()}");
    }
}
