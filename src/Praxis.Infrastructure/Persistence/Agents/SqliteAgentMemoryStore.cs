using Microsoft.Data.Sqlite;
using Praxis.Application.Agents.Memory;
using Praxis.Domain.Agents;

namespace Praxis.Infrastructure.Persistence.Agents;

/// <summary>Owner memory and corrections over the existing catalog, independent of chat configuration and execution.</summary>
public sealed partial class SqliteAgentMemoryStore : IAgentMemoryStore
{
    private readonly CatalogDatabase database;
    private readonly TimeProvider clock;

    internal SqliteAgentMemoryStore(CatalogDatabase database, TimeProvider clock) =>
        (this.database, this.clock) = (database, clock);

    public AgentMemory AddMemory(Guid? conversationId, string text, string status)
    {
        AgentMemory memory = new(Guid.NewGuid(), text.Trim(), status, conversationId, clock.GetUtcNow());
        Write("""
            INSERT INTO agent_memories (memory_id, conversation_id, text, status, created_utc, updated_utc) VALUES ($id, $conversation, $text, $status, $now, $now)
            """, ("$id", memory.MemoryId.ToString("D")), ("$conversation", conversationId?.ToString("D")), ("$text", memory.Text), ("$status", status),
            ("$now", CatalogValues.Timestamp(memory.CreatedUtc)));
        return memory;
    }

    public IReadOnlyList<AgentMemory> ReadMemories(string? status, string? search, int limit) => database.ExecuteRead(connection =>
    {
        using SqliteCommand command = connection.CreateCommand("""
            SELECT memory_id, text, status, conversation_id, created_utc, owner_statement FROM agent_memories
            WHERE ($status IS NULL OR status = $status) AND ($search IS NULL OR instr(lower(text), lower($search)) > 0)
            ORDER BY created_utc DESC LIMIT $limit
            """);
        command.Parameters.AddWithValue("$status", (object?)status ?? DBNull.Value);
        command.Parameters.AddWithValue("$search", (object?)search ?? DBNull.Value);
        command.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 500));
        using SqliteDataReader reader = command.ExecuteReader();
        List<AgentMemory> memories = [];
        while (reader.Read())
        {
            memories.Add(ReadMemory(reader));
        }

        return memories;
    });

    public AgentMemory SaveNameCorrection(Guid conversationId, AgentNameCorrection correction, bool apply) =>
        database.Execute(connection =>
        {
            using SqliteTransaction transaction = connection.BeginTransaction();
            AgentMemory? existing = null;
            using (SqliteCommand select = connection.CreateCommand("""
                SELECT memory_id, text, status, conversation_id, created_utc
                FROM agent_memories WHERE name_key = $key AND current_name = $name AND business_name = $business
                  AND status IN ('active', 'proposed') ORDER BY status LIMIT 1
                """))
            {
                select.Transaction = transaction;
                select.Parameters.AddWithValue("$key", correction.Key);
                select.Parameters.AddWithValue("$name", correction.Current);
                select.Parameters.AddWithValue("$business", correction.Business ? 1 : 0);
                using SqliteDataReader reader = select.ExecuteReader();
                if (reader.Read())
                {
                    existing = ReadMemory(reader);
                }
            }

            if (existing?.Status == AgentMemory.Active || (!apply && existing is not null))
            {
                transaction.Commit();
                return existing;
            }

            string status = apply ? AgentMemory.Active : AgentMemory.Proposed;
            DateTimeOffset now = clock.GetUtcNow();
            string timestamp = CatalogValues.Timestamp(now);
            AgentMemory saved = existing is null
                ? new(Guid.NewGuid(), correction.Describe(), status, conversationId, now)
                : existing with { Status = status };
            string id = saved.MemoryId.ToString("D");
            connection.Run(transaction, """
                UPDATE agent_memories SET status = 'rejected', updated_utc = $now WHERE name_key = $key
                  AND memory_id <> $id AND (status = 'proposed' OR ($apply = 1 AND status = 'active'))
                """, ("$now", timestamp), ("$key", correction.Key), ("$id", id), ("$apply", apply ? 1 : 0));
            connection.Run(transaction, """
                INSERT INTO agent_memories
                    (memory_id, conversation_id, text, status, created_utc, updated_utc, previous_name, current_name, name_key, business_name)
                VALUES ($id, $conversation, $text, $status, $now, $now, $previous, $current, $key, $business)
                ON CONFLICT(memory_id) DO UPDATE SET status = excluded.status, updated_utc = excluded.updated_utc
                """, ("$id", id), ("$conversation", conversationId.ToString("D")), ("$text", saved.Text), ("$status", status),
                ("$now", timestamp), ("$previous", correction.Previous), ("$current", correction.Current), ("$key", correction.Key),
                ("$business", correction.Business ? 1 : 0));
            transaction.Commit();
            return saved;
        });

    public IReadOnlyList<AgentNameCorrection> ReadNameCorrections() => database.ExecuteRead(connection =>
    {
        using SqliteCommand command = connection.CreateCommand("""
            SELECT previous_name, current_name, business_name FROM agent_memories
            WHERE name_key IS NOT NULL AND status = 'active' ORDER BY updated_utc DESC
            """);
        using SqliteDataReader reader = command.ExecuteReader();
        List<AgentNameCorrection> corrections = [];
        while (reader.Read())
        {
            corrections.Add(new AgentNameCorrection(reader.GetString(0), reader.GetString(1), reader.GetInt64(2) != 0));
        }
        return corrections;
    });

    // Structured corrections are changed through the owner's exact correction flow, not a raw text tool.
    public bool EditMemory(Guid memoryId, string? replacement) => replacement is null
        ? Write("DELETE FROM agent_memories WHERE memory_id = $id AND status = 'active' AND name_key IS NULL",
            ("$id", memoryId.ToString("D"))) == 1
        : Write("""
            UPDATE agent_memories SET text = $text, updated_utc = $now
            WHERE memory_id = $id AND status = 'active' AND name_key IS NULL
              AND NOT EXISTS (SELECT 1 FROM agent_memories WHERE memory_id <> $id
                  AND status = 'active' AND lower(trim(text)) = lower(trim($text)))
            """, ("$id", memoryId.ToString("D")), ("$text", replacement), ("$now", Now())) == 1;

    public bool SetMemoryStatus(Guid memoryId, string status) => database.Execute(connection =>
    {
        using SqliteTransaction transaction = connection.BeginTransaction();
        string id = memoryId.ToString("D");
        string now = Now();
        if (status == AgentMemory.Active)
        {
            connection.Run(transaction, """
                UPDATE agent_memories SET status = 'rejected', updated_utc = $now
                WHERE status = 'active' AND name_key =
                    (SELECT name_key FROM agent_memories WHERE memory_id = $id AND status = 'proposed')
                """, ("$now", now), ("$id", id));
        }

        int changed = connection.Run(transaction, """
            UPDATE agent_memories SET status = $status, updated_utc = $now WHERE memory_id = $id AND status = 'proposed'
            """, ("$status", status), ("$now", now), ("$id", id));
        transaction.Commit();
        return changed == 1;
    });

    private static AgentMemory ReadMemory(SqliteDataReader reader) =>
        new(Guid.Parse(reader.GetString(0)), reader.GetString(1), reader.GetString(2),
            reader.IsDBNull(3) ? null : Guid.Parse(reader.GetString(3)), CatalogValues.ParseTimestamp(reader.GetString(4)), reader.FieldCount > 5 ? Text(reader, 5) : null);

    private int Write(string sql, params (string Name, object? Value)[] parameters) => database.Execute(connection =>
    {
        using SqliteTransaction transaction = connection.BeginTransaction();
        int changed = connection.Run(transaction, sql, parameters);
        transaction.Commit();
        return changed;
    });

    private static string? Text(SqliteDataReader reader, int column) => reader.IsDBNull(column) ? null : reader.GetString(column);

    private string Now() => CatalogValues.Timestamp(clock.GetUtcNow());
}
