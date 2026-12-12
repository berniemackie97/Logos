using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Praxis.Application.Agents.Skills;
using Praxis.Domain.Agents;
using Praxis.Infrastructure.Agents;
using Praxis.Infrastructure.FileSystem;
using Praxis.Infrastructure.Persistence;
using Praxis.Infrastructure.Persistence.Recovery;
using Praxis.Infrastructure.Tests.Support;
using Xunit;
using Xunit.Abstractions;

namespace Praxis.Infrastructure.Tests.Recovery;

public sealed class RecordExportTests : IDisposable
{
    private const long Budget = 20_000_000;
    private readonly string root = Path.Combine(TestPaths.Temp, "logos-synthetic-records-" + Guid.NewGuid().ToString("N"));
    private readonly ManualTimeProvider clock = new(new DateTimeOffset(2026, 12, 11, 12, 0, 0, TimeSpan.Zero));
    private readonly ITestOutputHelper output;
    private string Live => Path.Combine(root, "synthetic");
    private string Snapshot => Path.Combine(root, "snapshot");
    private string Export => Path.Combine(root, "export");

    public RecordExportTests(ITestOutputHelper output)
    {
        this.output = output;
        PrivateDirectory.Create(root);
        PrivateDirectory.Create(Live);
    }

    [Fact]
    public async Task ProductionRecordsExportAndRecoverWithExactHistoryAndProvenance()
    {
        const string statement = "Keep the synthetic café 東京 project separate. " +
            "This exact owner statement must survive export, including repeated details. ";
        Guid conversation, memory, run, firstSkill, secondSkill, pendingSkill, rejectedSkill;
        string sourceDigest, skillDigest, memoryText;
        using (SqliteCatalog catalog = SqliteCatalog.Open(Live, clock))
        {
            using MemoryStream source = new(Encoding.UTF8.GetBytes("Synthetic evidence: café 東京 🧠\n"));
            var captured = await catalog.Originals.CaptureFileAsync(Path.Combine(root, "synthetic-note.md"), source, 1024, "synthetic-only");
            sourceDigest = captured.Sha256;
            catalog.Agents.SaveBackend(new AgentBackendProfile("synthetic", AgentBackendKinds.OpenAiCompatible,
                "http://127.0.0.1:11434/v1", "synthetic-model", null, null, true));
            conversation = catalog.Agents.Create("synthetic", "Synthetic café 東京 🧠").ConversationId;
            run = Guid.NewGuid();
            catalog.AgentRuns.Enqueue(run, conversation, "Synthetic preservation", true, "chat");
            Assert.True(catalog.AgentRuns.TryStart(run));
            AgentToolCall[] calls = [new("evidence-1", "knowledge_open", "{\"synthetic\":true}"), new("review-1", "brain_entity_review", "{}")];
            AgentCitation[] citations = [new(captured.SourceId, captured.ItemId, captured.Revision, "text:0", "synthetic-note.md")];
            catalog.Agents.Append(conversation, AgentMessage.FromUser("Synthetic question\n\"quotes\"\t東京 🧠"));
            catalog.Agents.Append(conversation, AgentMessage.FromAssistant("", calls));
            catalog.Agents.Append(conversation, AgentMessage.FromTool("evidence-1", "Synthetic evidence", citations));
            catalog.Agents.AppendFinal(conversation, AgentMessage.FromAssistant("Synthetic answer [1]", []));
            foreach (AgentToolCall call in calls)
            {
                catalog.Agents.RecordToolCall(new AgentToolCallRecord(conversation, call.CallId, call.Name, "read", call.ArgumentsJson,
                    "ok", 18, 1, 0, clock.GetUtcNow(), TimeSpan.FromMilliseconds(2)));
            }
            catalog.AgentRuns.AppendEvent(run, "synthetic_completed", null, "No external runtime used.");
            catalog.AgentRuns.Finish(run, AgentRunStatus.Completed,
                new AgentReply(conversation, "Synthetic answer [1]", AgentReply.Completed, calls, citations, 0,
                    new AnswerCheck([], false, false), 11, 7), null);
            memory = catalog.Agents.SaveOwnerCorrection(conversation, string.Concat(Enumerable.Repeat(statement, 4)), true).MemoryId;
            memoryText = catalog.Agents.ReadMemory(memory)!.Text;
            catalog.Agents.AddMemory(conversation, "Synthetic pending preference", AgentMemory.Proposed);
            catalog.Agents.AddMemory(null, "Synthetic rejected observation", AgentMemory.Rejected);
            catalog.Agents.SaveNameCorrection(conversation, new AgentNameCorrection("Old synthetic name", "New synthetic name", false), true);
            clock.UtcNow += TimeSpan.FromSeconds(10);
            var work = catalog.ChatMemory.Next();
            Assert.NotNull(work);
            Assert.True(catalog.ChatMemory.SaveRecap(work, "Synthetic café recap from four messages."));

            SkillLibrary library = new([], catalog.Skills, new YamlSkillDocumentParser());
            firstSkill = library.Propose(Markdown("First synthetic step."), null, "Synthetic import.").RevisionId;
            Assert.True(library.Resolve(firstSkill, true));
            var second = library.Propose(Markdown("Revised synthetic café step."), conversation, "Synthetic learned procedure.", firstSkill, run);
            secondSkill = second.RevisionId;
            skillDigest = second.Digest;
            Assert.True(library.Resolve(secondSkill, true));
            Assert.True(library.SetEnabled("synthetic-procedure", false));
            pendingSkill = library.Propose(Markdown("Pending synthetic step."), conversation, "Synthetic pending change.", secondSkill).RevisionId;
            rejectedSkill = library.Propose(Markdown("Rejected synthetic step."), null, "Synthetic rejected change.").RevisionId;
            Assert.True(library.Resolve(rejectedSkill, false));
            Assert.NotNull(catalog.AgentRuns.ClaimLearning(5, 30_000));
            catalog.AgentRuns.FinishLearning(run, "learned", secondSkill, 13, 5, "synthetic-model");
            catalog.Agents.AddProposal(conversation, AgentProposal.EntityType, "{\"synthetic\":true}", "Synthetic pending review.", AgentProposal.Pending);
            await catalog.Recovery.BackupAsync(Snapshot, Budget);
            // A later edit must not leak into either export or restored state.
            Assert.True(catalog.Agents.EditMemory(memory, "Synthetic change after snapshot"));
        }

        RecordExportManifest manifest = await CatalogRecordExport.ExportAsync(Snapshot, Export, Budget);
        Assert.Equal(1, manifest.FormatVersion);
        Assert.Equal(42, manifest.CatalogVersion);
        Assert.Equal((await CatalogSnapshots.VerifyAsync(Snapshot, Budget)).CatalogSha256, manifest.CatalogSha256);
        Assert.Equal(manifest.Files, (await CatalogRecordExport.VerifyAsync(Snapshot, Export, Budget)).Files);
        foreach (RecordExportFile file in manifest.Files)
        {
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(Export, file.Name));
            Assert.Equal(file.Bytes, bytes.Length);
            Assert.Equal(file.Sha256, Convert.ToHexStringLower(SHA256.HashData(bytes)));
            Assert.Equal(file.Rows, File.ReadLines(Path.Combine(Export, file.Name)).LongCount());
            PrivateDirectory.RequireFile(Path.Combine(Export, file.Name));
        }
        JsonElement[] messages = Rows("conversations.jsonl", "agent_messages");
        Assert.Equal(4, messages.Length);
        Assert.Equal([1, 2, 3, 4], messages.Select(row => row.GetProperty("sequence").GetInt32()));
        Assert.All(messages, row => Assert.Equal(conversation, row.GetProperty("conversation_id").GetGuid()));
        Assert.Equal("Synthetic question\n\"quotes\"\t東京 🧠", messages[0].GetProperty("content").GetString());
        Assert.Equal("evidence-1", messages[2].GetProperty("tool_call_id").GetString());
        AgentCitation[] exportedCitations = JsonSerializer.Deserialize<AgentCitation[]>(messages[2].GetProperty("citations").GetString()!,
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal("text:0", Assert.Single(exportedCitations).Locator);
        JsonElement corrected = Rows("memories.jsonl", "agent_memories").Single(row => row.GetProperty("memory_id").GetGuid() == memory);
        Assert.Equal(memoryText, corrected.GetProperty("text").GetString());
        Assert.Equal(string.Concat(Enumerable.Repeat(statement, 4)), corrected.GetProperty("owner_statement").GetString());
        Assert.Equal(4, Rows("memories.jsonl", "agent_memories").Length);
        Assert.Equal(4, Rows("skills.jsonl", "agent_skill_revisions").Length);
        Assert.Equal(run, Assert.Single(Rows("skills.jsonl", "agent_skill_experiences")).GetProperty("run_id").GetGuid());
        foreach (JsonElement revision in Rows("skills.jsonl", "agent_skill_revisions"))
        {
            string markdown = revision.GetProperty("markdown").GetString()!;
            Assert.Equal(revision.GetProperty("digest").GetString(), Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(markdown))));
            SkillDocument parsed = new YamlSkillDocumentParser().Parse(markdown);
            Assert.Equal(revision.GetProperty("name").GetString(), parsed.Name);
            Assert.Equal(revision.GetProperty("description").GetString(), parsed.Description);
        }

        string restoredRoot = Path.Combine(root, "fresh-disposable");
        await CatalogSnapshots.RestoreAsync(Snapshot, restoredRoot, Budget);
        using (SqliteCatalog restored = SqliteCatalog.Open(restoredRoot, clock))
        {
            Assert.Equal("Synthetic café 東京 🧠", restored.Agents.Read(conversation)?.Title);
            Assert.Equal(4, restored.Agents.ReadMessages(conversation).Count);
            Assert.Equal(2, restored.Agents.ReadToolCalls(conversation, 10).Count);
            Assert.Equal(string.Concat(Enumerable.Repeat(statement, 4)), restored.Agents.ReadMemory(memory)?.OwnerStatement);
            Assert.Equal(memoryText, restored.Agents.ReadMemory(memory)?.Text);
            Assert.Equal("Synthetic café recap from four messages.", restored.ChatMemory.ReadRecap(conversation));
            Assert.Single(restored.ChatMemory.Search("synthetic café", null, 5));
            SkillLibrary library = new([], restored.Skills, new YamlSkillDocumentParser());
            Assert.Equal(skillDigest, library.ReadRevision(secondSkill)?.Summary.Digest);
            Assert.Equal(firstSkill, library.ReadRevision(secondSkill)?.Summary.BaseRevisionId);
            Assert.Equal("pending", library.ReadRevision(pendingSkill)?.Summary.State);
            Assert.Equal("rejected", library.ReadRevision(rejectedSkill)?.Summary.State);
            Assert.Null(library.Open("synthetic-procedure", true, true));
            Assert.Equal(AgentRunStatus.Completed, restored.AgentRuns.Status(run, 0)?.State);
            Assert.Equal(secondSkill, Assert.Single(restored.AgentRuns.LearningHistory(10)).SkillRevisionId);
            Assert.Equal(sourceDigest, Assert.Single(Directory.EnumerateFiles(Path.Combine(restoredRoot, "objects"), "*", SearchOption.AllDirectories)).Split(Path.DirectorySeparatorChar)[^1]);
            OriginalRecoveryInspection inspection = await restored.Recovery.InspectAsync();
            Assert.Equal(0, inspection.CorruptObjects);
            Assert.Equal(0, inspection.MissingObjects);
            await restored.Recovery.BackupAsync(Path.Combine(root, "recovered-snapshot"), Budget);
        }
        string recoveredExport = Path.Combine(root, "recovered-export");
        RecordExportManifest recovered = await CatalogRecordExport.ExportAsync(Path.Combine(root, "recovered-snapshot"), recoveredExport, Budget);
        Assert.Equal(manifest.Files, recovered.Files);
        foreach (RecordExportFile file in manifest.Files)
        {
            Assert.Equal(await File.ReadAllBytesAsync(Path.Combine(Export, file.Name)), await File.ReadAllBytesAsync(Path.Combine(recoveredExport, file.Name)));
        }
        output.WriteLine(JsonSerializer.Serialize(manifest));
        output.WriteLine($"Synthetic source digest: {sourceDigest}; skill digest: {skillDigest}; conversation: {conversation}; memory: {memory}; run: {run}");
    }

    [Fact]
    public async Task PinnedProjectionKeepsVerifiedBytesWhenTheSourceIsReplacedAndCleansItsCopy()
    {
        await EmptySnapshot();
        string copy;
        using (RecordExportSnapshot pinned = await RecordExportSnapshot.OpenAsync(Snapshot, Budget, CancellationToken.None))
        {
            copy = pinned.Connection.DataSource;
            Assert.NotEqual(Path.Combine(Snapshot, "catalog.sqlite"), copy);
            PrivateDirectory.RequireFile(copy);
            await File.WriteAllBytesAsync(Path.Combine(Snapshot, "catalog.sqlite"), [1, 2, 3]);
            using SqliteCommand command = pinned.Connection.CreateCommand();
            command.CommandText = "PRAGMA user_version";
            Assert.Equal(42L, command.ExecuteScalar());
            Assert.Equal(pinned.Report.CatalogSha256, Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(copy))));
        }
        Assert.False(Directory.Exists(Path.GetDirectoryName(copy)));
        await Assert.ThrowsAsync<InvalidDataException>(() => CatalogRecordExport.ExportAsync(Snapshot, Export, Budget));
        Assert.False(Directory.Exists(Export));
    }

    [Fact]
    public async Task HistoricalCapabilityRequestsSurviveExportWithoutReactivatingTheirRetiredService()
    {
        Guid id = Guid.NewGuid(), conversation = Guid.NewGuid();
        using (SqliteCatalog catalog = SqliteCatalog.Open(Live, clock))
        {
            // The originating capability-request writer has retired. Seed a historical row in its
            // unchanged schema; no package manager, terminal, credentials or external process runs.
            using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = catalog.DatabasePath, Pooling = false }.ToString());
            connection.Open();
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO agent_capability_requests(id,conversation_id,operation,target,description,status,detail,created_utc,updated_utc)
                VALUES($id,$conversation,'terminal',NULL,'Synthetic historical request','rejected','Not executed',$now,$now)
                """;
            command.Parameters.AddWithValue("$id", id.ToString("D"));
            command.Parameters.AddWithValue("$conversation", conversation.ToString("D"));
            command.Parameters.AddWithValue("$now", clock.GetUtcNow().ToString("O"));
            command.ExecuteNonQuery();
            await catalog.Recovery.BackupAsync(Snapshot, Budget);
        }
        await CatalogRecordExport.ExportAsync(Snapshot, Export, Budget);
        JsonElement request = Assert.Single(Rows("conversations.jsonl", "agent_capability_requests"));
        Assert.Equal(id, request.GetProperty("id").GetGuid());
        Assert.Equal(conversation, request.GetProperty("conversation_id").GetGuid());
        Assert.Equal("rejected", request.GetProperty("status").GetString());
        Assert.Equal("Not executed", request.GetProperty("detail").GetString());
        await CatalogRecordExport.VerifyAsync(Snapshot, Export, Budget);
    }

    [Fact]
    public async Task ExportsAllMessagesBeyondTheRuntimeReadLimitAndRefusesEscapingOverBudget()
    {
        CatalogSnapshotReport snapshot;
        using (SqliteCatalog catalog = SqliteCatalog.Open(Live, clock))
        {
            catalog.Agents.SaveBackend(new AgentBackendProfile("synthetic", AgentBackendKinds.OpenAiCompatible,
                "http://127.0.0.1:11434/v1", "synthetic-model", null, null, true));
            Guid conversation = catalog.Agents.Create("synthetic", "Synthetic large history").ConversationId;
            for (int index = 0; index < 2001; index++)
            {
                catalog.Agents.Append(conversation, AgentMessage.FromUser(index < 3 ? new string('\u0001', 400_000) : "Synthetic message"));
            }
            Assert.Equal(2000, catalog.Agents.ReadMessages(conversation).Count);
            snapshot = await catalog.Recovery.BackupAsync(Snapshot, Budget);
        }
        await Assert.ThrowsAsync<InvalidDataException>(() => CatalogRecordExport.ExportAsync(Snapshot, Export, snapshot.TotalBytes));
        Assert.False(Directory.Exists(Export));
        RecordExportManifest report = await CatalogRecordExport.ExportAsync(Snapshot, Export, Budget);
        Assert.Equal(2001, Rows("conversations.jsonl", "agent_messages").Length);
        string file = Path.Combine(Export, "conversations.jsonl");
        // Even replacing the digest in the manifest cannot substitute different records for this snapshot.
        string text = await File.ReadAllTextAsync(file);
        await File.WriteAllTextAsync(file, text.Replace("Synthetic message", "Changedxx message", StringComparison.Ordinal));
        JsonNode manifest = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(Export, "manifest.json")))!;
        manifest["Files"]![0]!["Sha256"] = Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(file)));
        await File.WriteAllTextAsync(Path.Combine(Export, "manifest.json"), manifest.ToJsonString());
        await Assert.ThrowsAsync<InvalidDataException>(() => CatalogRecordExport.VerifyAsync(Snapshot, Export, Budget));
        Assert.Equal(3, report.Files.Count);
    }

    [Fact]
    public async Task DigestTamperingFormatChangesMissingFilesAndWrongSnapshotFailClosed()
    {
        await EmptySnapshot();
        await CatalogRecordExport.ExportAsync(Snapshot, Export, Budget);
        string path = Path.Combine(Export, "memories.jsonl");
        await File.WriteAllTextAsync(path, "{\"table\":\"agent_memories\",\"values\":{}}\n");
        await Assert.ThrowsAsync<InvalidDataException>(() => CatalogRecordExport.VerifyAsync(Snapshot, Export, Budget));
        File.Delete(path);
        await Assert.ThrowsAsync<InvalidDataException>(() => CatalogRecordExport.VerifyAsync(Snapshot, Export, Budget));
        await File.WriteAllTextAsync(path, "");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        string manifestPath = Path.Combine(Export, "manifest.json");
        JsonNode manifest = JsonNode.Parse(await File.ReadAllTextAsync(manifestPath))!;
        manifest["FormatVersion"] = 99;
        await File.WriteAllTextAsync(manifestPath, manifest.ToJsonString());
        await Assert.ThrowsAsync<InvalidDataException>(() => CatalogRecordExport.VerifyAsync(Snapshot, Export, Budget));
        manifest["FormatVersion"] = 1;
        manifest["CatalogSha256"] = new string('0', 64);
        await File.WriteAllTextAsync(manifestPath, manifest.ToJsonString());
        await Assert.ThrowsAsync<InvalidDataException>(() => CatalogRecordExport.VerifyAsync(Snapshot, Export, Budget));
    }

    [Fact]
    public async Task BudgetCancellationExistingAndNestedDestinationsNeverPublishOrOverwrite()
    {
        await EmptySnapshot();
        await Assert.ThrowsAsync<InvalidDataException>(() => CatalogRecordExport.ExportAsync(Snapshot, Export, 1));
        Assert.False(Directory.Exists(Export));
        using CancellationTokenSource cancel = new();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CatalogRecordExport.ExportAsync(Snapshot, Export, Budget, cancel.Token));
        Assert.False(Directory.Exists(Export));
        await Assert.ThrowsAsync<InvalidOperationException>(() => CatalogRecordExport.ExportAsync(Snapshot, Path.Combine(Snapshot, "nested"), Budget));
        await CatalogRecordExport.ExportAsync(Snapshot, Export, Budget);
        await Assert.ThrowsAsync<IOException>(() => CatalogRecordExport.ExportAsync(Snapshot, Export, Budget));
        await Assert.ThrowsAsync<InvalidDataException>(() => CatalogRecordExport.VerifyAsync(Snapshot, Export, 1));
        Assert.Equal(3, (await CatalogRecordExport.VerifyAsync(Snapshot, Export, Budget)).Files.Count);
    }

    [Fact]
    public async Task OlderSnapshotsRemainUnchangedAndKeepTheirExistingRestorePath()
    {
        string databasePath = Path.Combine(Live, "catalog.sqlite");
        using (SqliteConnection database = new(new SqliteConnectionStringBuilder { DataSource = databasePath, Pooling = false }.ToString()))
        {
            database.Open();
            foreach (int version in new[] { 1, 2 })
            {
                using Stream schema = typeof(SqliteCatalog).Assembly.GetManifestResourceStream($"Praxis.Infrastructure.Catalog.V{version}.sql")!;
                using StreamReader reader = new(schema);
                using SqliteCommand command = database.CreateCommand();
                command.CommandText = await reader.ReadToEndAsync();
                command.ExecuteNonQuery();
            }
        }
        byte[] original = await File.ReadAllBytesAsync(databasePath);
        await CatalogSnapshots.BackupExistingAsync(Live, Snapshot, Budget);
        await Assert.ThrowsAsync<NotSupportedException>(() => CatalogRecordExport.ExportAsync(Snapshot, Export, Budget));
        Assert.False(Directory.Exists(Export));
        Assert.Equal(original, await File.ReadAllBytesAsync(databasePath));
        string restored = Path.Combine(root, "restored-legacy");
        await CatalogSnapshots.RestoreAsync(Snapshot, restored, Budget);
        using (SqliteCatalog catalog = SqliteCatalog.Open(restored))
        {
            Assert.Equal(42, catalog.SchemaVersion);
            await catalog.Recovery.BackupAsync(Path.Combine(root, "upgraded-snapshot"), Budget);
        }
        Assert.Equal(42, (await CatalogRecordExport.ExportAsync(Path.Combine(root, "upgraded-snapshot"), Export, Budget)).CatalogVersion);
    }

    [Fact]
    public async Task ExposedOrLinkedExportFilesAreRefused()
    {
        await EmptySnapshot();
        await CatalogRecordExport.ExportAsync(Snapshot, Export, Budget);
        string file = Path.Combine(Export, "skills.jsonl");
        if (OperatingSystem.IsWindows())
        {
            // A directory with inherited parent permissions must not become a trusted export root.
            string exposed = Path.Combine(root, "inherited");
            Directory.CreateDirectory(exposed);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => CatalogRecordExport.VerifyAsync(Snapshot, exposed, Budget));
        }
        else
        {
            File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.OtherRead);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => CatalogRecordExport.VerifyAsync(Snapshot, Export, Budget));
            File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.Move(file, Path.Combine(root, "linked-target"));
            File.CreateSymbolicLink(file, Path.Combine(root, "linked-target"));
            await Assert.ThrowsAsync<InvalidDataException>(() => CatalogRecordExport.VerifyAsync(Snapshot, Export, Budget));
        }
    }

    private async Task EmptySnapshot()
    {
        using SqliteCatalog catalog = SqliteCatalog.Open(Live, clock);
        await catalog.Recovery.BackupAsync(Snapshot, Budget);
    }

    private JsonElement[] Rows(string file, string table) => File.ReadLines(Path.Combine(Export, file))
        .Select(line => JsonSerializer.Deserialize<JsonElement>(line))
        .Where(row => row.GetProperty("table").GetString() == table)
        .Select(row => row.GetProperty("values")).ToArray();

    private static string Markdown(string instruction) => $"---\nname: synthetic-procedure\ndescription: Synthetic preservation procedure.\n---\n\n{instruction}\n";

    public void Dispose() => Directory.Delete(root, recursive: true);
}
