using System.Text.Json;
using Microsoft.Data.Sqlite;
using Praxis.Application.Desktop;
using Praxis.Infrastructure.Persistence;
using Praxis.Infrastructure.Tests.Support;
using Xunit;

namespace Praxis.Infrastructure.Tests.Desktop;

/// <summary>An older app that still asks for the retired chat actions is refused and changes nothing.</summary>
public sealed class RetiredActionsTests : IDisposable
{
    private readonly string root = Path.Combine(TestPaths.Temp, "praxis-retired-" + Guid.NewGuid().ToString("N"));

    public RetiredActionsTests()
    {
        Directory.CreateDirectory(root);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(root, recursive: true);
    }

    [Fact]
    public async Task OldClientsCannotListApproveOrRunAStoredRequest()
    {
        using SqliteCatalog catalog = SqliteCatalog.Open(root);
        string id = Guid.NewGuid().ToString("D");
        using (SqliteConnection database = new($"Data Source={catalog.DatabasePath};Pooling=False"))
        {
            database.Open();
            using SqliteCommand insert = database.CreateCommand();
            insert.CommandText = """
                INSERT INTO agent_capability_requests (id, conversation_id, operation, target, description, status, created_utc, updated_utc)
                VALUES ($id, $conversation, 'terminal', 'echo old', 'A request from before the retirement.', 'pending', '2026-12-01T00:00:00.0000000Z', '2026-12-01T00:00:00.0000000Z')
                """;
            insert.Parameters.AddWithValue("$id", id);
            insert.Parameters.AddWithValue("$conversation", Guid.NewGuid().ToString("D"));
            insert.ExecuteNonQuery();
        }

        DesktopProtocol protocol = TestDesktop.Protocol(catalog);
        foreach (string request in new[]
        {
            """{"requestId":"list","action":"capabilityRequests"}""",
            $$"""{"requestId":"approve","action":"capabilityDecide","id":"{{id}}","accept":true}""",
            $$"""{"requestId":"reject","action":"capabilityDecide","id":"{{id}}","accept":false}"""
        })
        {
            using JsonDocument answer = JsonDocument.Parse(await protocol.HandleAsync(request));
            Assert.False(answer.RootElement.GetProperty("ok").GetBoolean());
            Assert.Equal("The desktop action is not supported.", answer.RootElement.GetProperty("error").GetString());
        }

        // Nothing ran and nothing changed: the row is preserved exactly as it was.
        using SqliteConnection check = new($"Data Source={catalog.DatabasePath};Pooling=False");
        check.Open();
        using SqliteCommand read = check.CreateCommand();
        read.CommandText = "SELECT status, updated_utc, detail FROM agent_capability_requests WHERE id = $id";
        read.Parameters.AddWithValue("$id", id);
        using SqliteDataReader row = read.ExecuteReader();
        Assert.True(row.Read());
        Assert.Equal("pending", row.GetString(0));
        Assert.Equal("2026-12-01T00:00:00.0000000Z", row.GetString(1));
        Assert.True(row.IsDBNull(2));
    }
}
