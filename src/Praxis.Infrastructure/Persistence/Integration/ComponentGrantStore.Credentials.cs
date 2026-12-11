using Microsoft.Data.Sqlite;
using Praxis.Application.Integration;

namespace Praxis.Infrastructure.Persistence.Integration;

public sealed partial class ComponentGrantStore
{
    private static readonly TimeSpan TokenLifetime = TimeSpan.FromMinutes(15);

    /// <summary>Consumes a pairing code. Concurrent attempts have one winner; every failure looks the same.</summary>
    public PairedCredential? Pair(string? code)
    {
        if (ComponentSecret.Verifier(code) is not { } verifier)
        {
            return null;
        }

        return Write((connection, transaction) =>
        {
            using SqliteCommand consume = Command(connection, transaction, """
                UPDATE pairing_codes SET consumed_utc = $now
                WHERE verifier = $verifier AND consumed_utc IS NULL AND expires_utc > $now
                  AND EXISTS (SELECT 1 FROM grants g WHERE g.grant_id = pairing_codes.grant_id
                              AND g.revoked_utc IS NULL AND g.expires_utc > $now)
                RETURNING grant_id
                """, ("$now", Now()), ("$verifier", verifier));
            if (consume.ExecuteScalar() is not string grantId)
            {
                return null;
            }

            return new PairedCredential(Guid.Parse(grantId), AddRenewal(connection, transaction, grantId));
        });
    }

    /// <summary>
    /// Rotates the renewal secret and issues an access token in one commit. Presenting a secret that
    /// was already used revokes the grant: one of the two holders is not the owner's component.
    /// </summary>
    public IssuedToken? Renew(Guid grantId, string? renewalSecret)
    {
        if (ComponentSecret.Verifier(renewalSecret) is not { } verifier)
        {
            return null;
        }

        string grant = grantId.ToString("D");
        return Write((connection, transaction) =>
        {
            using SqliteCommand find = Command(connection, transaction, """
                SELECT r.consumed, g.expires_utc FROM renewals r JOIN grants g ON g.grant_id = r.grant_id
                WHERE r.verifier = $verifier AND r.grant_id = $grant AND g.revoked_utc IS NULL AND g.expires_utc > $now
                """, ("$verifier", verifier), ("$grant", grant), ("$now", Now()));
            bool consumed;
            DateTimeOffset grantExpires;
            using (SqliteDataReader reader = find.ExecuteReader())
            {
                if (!reader.Read())
                {
                    return null;
                }

                consumed = reader.GetInt64(0) == 1;
                grantExpires = CatalogValues.ParseTimestamp(reader.GetString(1));
            }

            if (consumed)
            {
                Revoke(connection, transaction, grant);
                return null;
            }

            using (SqliteCommand swap = Command(connection, transaction,
                "UPDATE renewals SET consumed = 1 WHERE verifier = $verifier AND consumed = 0", ("$verifier", verifier)))
            {
                if (swap.ExecuteNonQuery() != 1)
                {
                    return null;
                }
            }

            DateTimeOffset now = clock.GetUtcNow();
            DateTimeOffset expires = now + TokenLifetime < grantExpires ? now + TokenLifetime : grantExpires;
            string token = ComponentSecret.Create();
            using SqliteCommand issue = Command(connection, transaction, """
                DELETE FROM access_tokens WHERE expires_utc <= $now;
                INSERT INTO access_tokens VALUES ($verifier, $grant, $expires);
                """, ("$now", Now()), ("$verifier", ComponentSecret.Verifier(token)!), ("$grant", grant),
                ("$expires", CatalogValues.Timestamp(expires)));
            issue.ExecuteNonQuery();
            return new IssuedToken(grantId, token, expires, AddRenewal(connection, transaction, grant));
        });
    }

    /// <summary>The grant an unexpired access token belongs to, with its sources as they are now.</summary>
    public GrantedAccess? Authenticate(string? accessToken)
    {
        if (ComponentSecret.Verifier(accessToken) is not { } verifier)
        {
            return null;
        }

        return Read((connection, transaction) =>
        {
            using SqliteCommand find = Command(connection, transaction, """
                SELECT g.grant_id, g.scope_version, g.expires_utc FROM access_tokens t JOIN grants g ON g.grant_id = t.grant_id
                WHERE t.verifier = $verifier AND t.expires_utc > $now AND g.revoked_utc IS NULL AND g.expires_utc > $now
                """, ("$verifier", verifier), ("$now", Now()));
            using SqliteDataReader reader = find.ExecuteReader();
            return reader.Read()
                ? new GrantedAccess(Guid.Parse(reader.GetString(0)), reader.GetInt64(1), CatalogValues.ParseTimestamp(reader.GetString(2)),
                    Sources(connection, transaction, reader.GetString(0)))
                : null;
        });
    }

    /// <summary>Read again immediately before a response is sent.</summary>
    public GrantStanding Standing(GrantedAccess access, string accessToken)
    {
        ArgumentNullException.ThrowIfNull(access);
        return Authenticate(accessToken) is not { } current ? GrantStanding.Ended
            : current.ScopeVersion == access.ScopeVersion ? GrantStanding.Current
            : GrantStanding.ScopeChanged;
    }

    private static string AddRenewal(SqliteConnection connection, SqliteTransaction transaction, string grantId)
    {
        string secret = ComponentSecret.Create();
        using SqliteCommand insert = Command(connection, transaction, "INSERT INTO renewals VALUES ($verifier, $grant, 0)",
            ("$verifier", ComponentSecret.Verifier(secret)!), ("$grant", grantId));
        insert.ExecuteNonQuery();
        return secret;
    }
}
