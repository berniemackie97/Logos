using Microsoft.Data.Sqlite;
using Praxis.Application.Integration;

namespace Praxis.Infrastructure.Persistence.Integration;

public sealed partial class ComponentGrantStore
{
    private static readonly TimeSpan PairingLifetime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan MaximumGrantLifetime = TimeSpan.FromDays(90);

    /// <summary>Creates a grant over exactly these sources and returns its single-use pairing code.</summary>
    /// <summary>How many grants have ever been created here (they are revoked, never deleted), which a review binds itself to.</summary>
    public int GrantCount() => (int)(long)Scalar("SELECT count(*) FROM grants")!;

    /// <summary>
    /// Creates a grant. When <paramref name="expectedGrantCount"/> is given, the grant is created only if no other grant has
    /// been created since, decided inside the same transaction, so a review cannot be applied twice or after another grant.
    /// </summary>
    public (Guid GrantId, string PairingCode) CreateGrant(IReadOnlyCollection<Guid> sourceIds, DateTimeOffset expiresUtc, int? expectedGrantCount = null)
    {
        ArgumentNullException.ThrowIfNull(sourceIds);
        DateTimeOffset now = clock.GetUtcNow();
        if (sourceIds.Count is < 1 or > MaximumSources || sourceIds.Distinct().Count() != sourceIds.Count || sourceIds.Contains(Guid.Empty))
        {
            throw new ArgumentException($"A grant names between 1 and {MaximumSources} distinct sources.", nameof(sourceIds));
        }

        if (expiresUtc <= now || expiresUtc - now > MaximumGrantLifetime)
        {
            throw new ArgumentOutOfRangeException(nameof(expiresUtc), "A grant must expire within 90 days.");
        }

        Guid grantId = Guid.NewGuid();
        string code = ComponentSecret.Create();
        Write((connection, transaction) =>
        {
            if (expectedGrantCount is { } expected)
            {
                using SqliteCommand count = Command(connection, transaction, "SELECT count(*) FROM grants");
                if ((long)count.ExecuteScalar()! != expected)
                {
                    throw new InvalidOperationException("A grant was created since the review; review again.");
                }
            }

            using (SqliteCommand grant = Command(connection, transaction, "INSERT INTO grants VALUES ($grant, $expires, NULL, 1)",
                ("$grant", grantId.ToString("D")), ("$expires", CatalogValues.Timestamp(expiresUtc))))
            {
                grant.ExecuteNonQuery();
            }

            foreach (Guid sourceId in sourceIds)
            {
                using SqliteCommand source = Command(connection, transaction, "INSERT INTO grant_sources VALUES ($grant, $source)",
                    ("$grant", grantId.ToString("D")), ("$source", sourceId.ToString("D")));
                source.ExecuteNonQuery();
            }

            using SqliteCommand pairing = Command(connection, transaction,
                "INSERT INTO pairing_codes VALUES ($verifier, $grant, $expires, NULL)",
                ("$verifier", ComponentSecret.Verifier(code)!), ("$grant", grantId.ToString("D")),
                ("$expires", CatalogValues.Timestamp(now + PairingLifetime)));
            return pairing.ExecuteNonQuery();
        });
        return (grantId, code);
    }

    /// <summary>Takes effect on the next request, and on any response not yet sent.</summary>
    public bool RemoveSource(Guid grantId, Guid sourceId) => Write((connection, transaction) =>
    {
        using SqliteCommand remove = Command(connection, transaction, """
            DELETE FROM grant_sources WHERE grant_id = $grant AND source_id = $source
            """, ("$grant", grantId.ToString("D")), ("$source", sourceId.ToString("D")));
        if (remove.ExecuteNonQuery() == 0)
        {
            return false;
        }

        using SqliteCommand version = Command(connection, transaction,
            "UPDATE grants SET scope_version = scope_version + 1 WHERE grant_id = $grant", ("$grant", grantId.ToString("D")));
        return version.ExecuteNonQuery() == 1;
    });

    /// <summary>Ends the grant, its renewal family and every outstanding token.</summary>
    public bool Revoke(Guid grantId) => Write((connection, transaction) => Revoke(connection, transaction, grantId.ToString("D")));

    public IReadOnlyList<ComponentGrant> List() => Read((connection, transaction) =>
    {
        List<ComponentGrant> grants = [];
        using SqliteCommand command = Command(connection, transaction,
            "SELECT grant_id, expires_utc, revoked_utc FROM grants ORDER BY expires_utc, grant_id");
        using SqliteDataReader reader = command.ExecuteReader();
        while (reader.Read())
        {
            grants.Add(new ComponentGrant(Guid.Parse(reader.GetString(0)), CatalogValues.ParseTimestamp(reader.GetString(1)),
                reader.IsDBNull(2) ? null : CatalogValues.ParseTimestamp(reader.GetString(2)),
                [.. Sources(connection, transaction, reader.GetString(0))]));
        }

        return grants;
    });

    private bool Revoke(SqliteConnection connection, SqliteTransaction transaction, string grantId)
    {
        using SqliteCommand command = Command(connection, transaction, """
            UPDATE grants SET revoked_utc = $now WHERE grant_id = $grant AND revoked_utc IS NULL
            """, ("$now", Now()), ("$grant", grantId));
        bool ended = command.ExecuteNonQuery() == 1;
        using SqliteCommand tokens = Command(connection, transaction, "DELETE FROM access_tokens WHERE grant_id = $grant", ("$grant", grantId));
        tokens.ExecuteNonQuery();
        return ended;
    }

    private static HashSet<Guid> Sources(SqliteConnection connection, SqliteTransaction transaction, string grantId)
    {
        using SqliteCommand command = Command(connection, transaction,
            "SELECT source_id FROM grant_sources WHERE grant_id = $grant", ("$grant", grantId));
        using SqliteDataReader reader = command.ExecuteReader();
        HashSet<Guid> sources = [];
        while (reader.Read())
        {
            sources.Add(Guid.Parse(reader.GetString(0)));
        }

        return sources;
    }
}
