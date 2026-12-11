using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Data.Sqlite;
using Praxis.Application.Integration;

namespace Praxis.Infrastructure.Persistence.Integration;

/// <summary>
/// Component grants, credentials, the authorization-revision key and the listener's TLS key, in one
/// owner-private database outside the catalog and the identity registry (ADR 0021 amendment 1).
/// No process holds it open: each operation is one transaction, so the owner can revoke access while
/// the listener serves, and SQLite is the only thing serializing the two.
/// </summary>
public sealed partial class ComponentGrantStore
{
    public const int MaximumSources = 100;

    private const string DatabaseName = "integration.sqlite";
    private const int SchemaVersion = 1;
    private const int KeyBytes = 32;

    private readonly string path;
    private readonly TimeProvider clock;

    private ComponentGrantStore(string path, TimeProvider clock)
    {
        this.path = path;
        this.clock = clock;
    }

    /// <summary>Creates the store with a new revision key and certificate. Never overwrites one.</summary>
    public static ComponentGrantStore Initialize(string directory, string fixtureId, TimeProvider clock)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fixtureId);
        string path = Path.Combine(RequirePrivateDirectory(directory), DatabaseName);
        if (File.Exists(path))
        {
            throw new InvalidOperationException("A grant store already exists here.");
        }

        CreatePrivateFile(path);
        ComponentGrantStore store = new(path, clock);
        using SqliteConnection connection = store.Connect();
        using (SqliteCommand journal = connection.CreateCommand("PRAGMA journal_mode = WAL"))
        {
            journal.ExecuteNonQuery();
        }

        using SqliteTransaction transaction = connection.BeginTransaction();
        Execute(connection, transaction, """
            CREATE TABLE meta (singleton INTEGER PRIMARY KEY CHECK (singleton = 1), fixture_id TEXT NOT NULL,
                revision_key BLOB NOT NULL, tls_pkcs12 BLOB NOT NULL) STRICT;
            CREATE TABLE grants (grant_id TEXT PRIMARY KEY, expires_utc TEXT NOT NULL, revoked_utc TEXT,
                scope_version INTEGER NOT NULL) STRICT;
            CREATE TABLE grant_sources (grant_id TEXT NOT NULL REFERENCES grants(grant_id), source_id TEXT NOT NULL,
                PRIMARY KEY (grant_id, source_id)) STRICT;
            CREATE TABLE pairing_codes (verifier BLOB PRIMARY KEY, grant_id TEXT NOT NULL REFERENCES grants(grant_id),
                expires_utc TEXT NOT NULL, consumed_utc TEXT) STRICT;
            CREATE TABLE renewals (verifier BLOB PRIMARY KEY, grant_id TEXT NOT NULL REFERENCES grants(grant_id),
                consumed INTEGER NOT NULL CHECK (consumed IN (0, 1))) STRICT;
            CREATE TABLE access_tokens (verifier BLOB PRIMARY KEY, grant_id TEXT NOT NULL REFERENCES grants(grant_id),
                expires_utc TEXT NOT NULL) STRICT;
            CREATE TABLE grantable_sources (source_id TEXT PRIMARY KEY, title TEXT NOT NULL) STRICT;
            CREATE TABLE audit (event_id INTEGER PRIMARY KEY, recorded_utc TEXT NOT NULL, grant_id TEXT,
                capability TEXT NOT NULL, outcome TEXT NOT NULL, correlation_id TEXT NOT NULL) STRICT;
            PRAGMA user_version = 1;
            """);
        using SqliteCommand meta = Command(connection, transaction,
            "INSERT INTO meta VALUES (1, $fixture, $key, $tls)",
            ("$fixture", fixtureId), ("$key", RandomNumberGenerator.GetBytes(KeyBytes)), ("$tls", CreateCertificate(clock)));
        meta.ExecuteNonQuery();
        transaction.Commit();
        return store;
    }

    /// <summary>Opens an existing store. A missing or damaged key is a failure, never a reason to make one.</summary>
    public static ComponentGrantStore Open(string directory, string fixtureId, TimeProvider clock)
    {
        string path = Path.Combine(RequirePrivateDirectory(directory), DatabaseName);
        if (!File.Exists(path))
        {
            throw new InvalidOperationException("There is no grant store here.");
        }

        ComponentGrantStore store = new(path, clock);
        using SqliteConnection connection = store.Connect();
        using SqliteCommand command = connection.CreateCommand(
            "SELECT (SELECT user_version FROM pragma_user_version), fixture_id, length(revision_key) FROM meta WHERE singleton = 1");
        using SqliteDataReader reader = command.ExecuteReader();
        return reader.Read() && reader.GetInt64(0) == SchemaVersion && reader.GetString(1) == fixtureId && reader.GetInt64(2) == KeyBytes
            ? store
            : throw new InvalidDataException("The grant store is damaged or belongs to a different root.");
    }

    public byte[] RevisionKey() => (byte[])Scalar("SELECT revision_key FROM meta WHERE singleton = 1")!;

    /// <summary>Every revision value changes; grants are unaffected.</summary>
    public void RotateRevisionKey() => Write((connection, transaction) =>
    {
        using SqliteCommand command = Command(connection, transaction, "UPDATE meta SET revision_key = $key",
            ("$key", RandomNumberGenerator.GetBytes(KeyBytes)));
        return command.ExecuteNonQuery();
    });

    public X509Certificate2 Certificate() => X509CertificateLoader.LoadPkcs12(
        (byte[])Scalar("SELECT tls_pkcs12 FROM meta WHERE singleton = 1")!, null,
        // Windows TLS cannot use an ephemeral key, and macOS does not support one. Neither platform
        // persists a key imported this way beyond the process.
        OperatingSystem.IsWindows() ? X509KeyStorageFlags.UserKeySet : X509KeyStorageFlags.DefaultKeySet);

    /// <summary>The public certificate a client pins.</summary>
    public string CertificatePem()
    {
        using X509Certificate2 certificate = Certificate();
        return certificate.ExportCertificatePem() + "\n";
    }

    /// <summary>Replaces the list shown at grant creation. It is never used to decide access.</summary>
    public void PublishGrantableSources(IReadOnlyCollection<GrantableSource> sources) => Write((connection, transaction) =>
    {
        Execute(connection, transaction, "DELETE FROM grantable_sources");
        foreach (GrantableSource source in sources)
        {
            using SqliteCommand insert = Command(connection, transaction, "INSERT INTO grantable_sources VALUES ($id, $title)",
                ("$id", source.SourceId.ToString("D")), ("$title", source.Title));
            insert.ExecuteNonQuery();
        }

        return sources.Count;
    });

    public IReadOnlyList<GrantableSource> GrantableSources() => Read((connection, transaction) =>
    {
        using SqliteCommand command = Command(connection, transaction, "SELECT source_id, title FROM grantable_sources ORDER BY title, source_id");
        using SqliteDataReader reader = command.ExecuteReader();
        List<GrantableSource> sources = [];
        while (reader.Read())
        {
            sources.Add(new GrantableSource(Guid.Parse(reader.GetString(0)), reader.GetString(1)));
        }

        return sources;
    });

    public void Audit(Guid? grantId, string capability, string outcome, Guid correlationId) => Write((connection, transaction) =>
    {
        using SqliteCommand command = Command(connection, transaction, """
            INSERT INTO audit (recorded_utc, grant_id, capability, outcome, correlation_id)
            VALUES ($now, $grant, $capability, $outcome, $correlation);
            DELETE FROM audit WHERE event_id <= last_insert_rowid() - 10000;
            """,
            ("$now", Now()), ("$grant", (object?)grantId?.ToString("D") ?? DBNull.Value), ("$capability", capability),
            ("$outcome", outcome), ("$correlation", correlationId.ToString("D")));
        return command.ExecuteNonQuery();
    });

    private static byte[] CreateCertificate(TimeProvider clock)
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        CertificateRequest request = new("CN=Logos component listener", key, HashAlgorithmName.SHA256);
        SubjectAlternativeNameBuilder names = new();
        names.AddIpAddress(System.Net.IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
        DateTimeOffset now = clock.GetUtcNow();
        using X509Certificate2 certificate = request.CreateSelfSigned(now.AddDays(-1), now.AddYears(2));
        return certificate.Export(X509ContentType.Pkcs12);
    }

    private static string RequirePrivateDirectory(string directory)
    {
        if (!Path.IsPathFullyQualified(directory) || !Directory.Exists(directory) ||
            (File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidDataException("The grant store directory must be an existing absolute directory, not a link.");
        }

        if (!OperatingSystem.IsWindows() && (File.GetUnixFileMode(directory) &
            ~(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute)) != 0)
        {
            throw new UnauthorizedAccessException("The grant store directory must be private to its owner.");
        }

        return directory;
    }

    private static void CreatePrivateFile(string path)
    {
        FileStreamOptions options = new() { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        new FileStream(path, options).Dispose();
    }

    private SqliteConnection Connect()
    {
        SqliteConnection connection = new(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWrite,
            Pooling = false
        }.ToString());
        connection.Open();
        using SqliteCommand settings = connection.CreateCommand(
            "PRAGMA busy_timeout = 5000; PRAGMA synchronous = FULL; PRAGMA foreign_keys = ON");
        settings.ExecuteNonQuery();
        return connection;
    }

    private object? Scalar(string sql) => Read((connection, transaction) =>
    {
        using SqliteCommand command = Command(connection, transaction, sql);
        return command.ExecuteScalar();
    });

    private T Read<T>(Func<SqliteConnection, SqliteTransaction, T> work) => InTransaction(deferred: true, work);

    private T Write<T>(Func<SqliteConnection, SqliteTransaction, T> work) => InTransaction(deferred: false, work);

    private T InTransaction<T>(bool deferred, Func<SqliteConnection, SqliteTransaction, T> work)
    {
        try
        {
            using SqliteConnection connection = Connect();
            // A write takes SQLite's write lock at BEGIN, so what it reads cannot change before it commits.
            using SqliteTransaction transaction = connection.BeginTransaction(deferred);
            T result = work(connection, transaction);
            transaction.Commit();
            return result;
        }
        catch (SqliteException exception)
        {
            throw new IntegrationStoreException(exception);
        }
    }

    private string Now() => CatalogValues.Timestamp(clock.GetUtcNow());

    private static SqliteCommand Command(SqliteConnection connection, SqliteTransaction transaction, string sql,
        params (string Name, object Value)[] parameters)
    {
        SqliteCommand command = connection.CreateCommand(sql);
        command.Transaction = transaction;
        foreach ((string name, object value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return command;
    }

    private static void Execute(SqliteConnection connection, SqliteTransaction transaction, string sql)
    {
        using SqliteCommand command = Command(connection, transaction, sql);
        command.ExecuteNonQuery();
    }
}
