# Logos rebaseline: Praxis Core knowledge, memory and learning subsystem

**Status:** Proposed architecture rebaseline for [#562](https://github.com/berniemackie97/Logos/issues/562), incorporating the owner decisions recorded on 2026-12-11 (§14). Read-only against production behavior: this document authorizes no deletion, migration, dependency change, live-service change or repository rename. Architectural reduction begins only after this rebaseline and the Wave A preservation gates are reviewed.

**Date:** 2026-12-11

**Baselines inspected**

| Repository | Revision | Role |
| --- | --- | --- |
| Logos | `b435c8fa099c` on `main`, clean working tree | Subject of this audit |
| Praxis (root) | `b565e50c1876` | Ecosystem composition, master plan |
| Techne | `4a68c84103da` (T3 Code v0.1.15 baseline) | Primary interaction layer |
| Agora | `89c6e38ad182` (Paperclip v2026.1207.0 baseline) | Workforce and organizational operations |
| Hermes Agent | `2e0157dd9307` pinned reference | Capability reference only |

The repository is now named Logos; historical documents and issue links still say Praxis. That is expected history, not a second product.

---

## 1. Summary

Logos is not a small knowledge library. At this revision it is:

- **56,352 lines** of production C# across seven solution projects (plus two CLI tools), with **37,033 lines** of .NET tests, a **19,552-line** native SwiftUI/Xcode application, **112 documentation files**, **42 catalog migrations**, **90 SQLite tables**, and **101 desktop-protocol actions** in 23 action groups.
- A genuinely strong **knowledge foundation**: immutable originals, stable source identity and revisions, supervised intake, bounded text extraction, FTS5 and exact semantic search, reviewable enrichment, a source-linked entity/relation graph, verification, reconsolidation, owner-authored collections and projects, media evidence, financial readers, coherent catalog-plus-original backup/restore, and an owner-private security model.
- Also a **complete competing AI assistant and workbench**: a chat runtime with tool loops, four agent backends (Ollama/OpenAI-compatible/Anthropic/Claude Code/Codex), model/provider discovery and configuration, CLI relays, an MCP relay *client*, capability/package installation, system-action tools, delegation, conversation retention, chat recaps, Dream, Skills, a learning reviewer, and a native chat/model-settings UI.

The reduction is therefore large but concentrated: the knowledge core should survive; the **agent/chat/model-management platform layered on top of it should not**. Cross-repository inspection makes this sharper: Techne and Agora already own chat, orchestration, model routing, voice, scheduling and policy, and Agora already contains a wiki plugin, external memory connectors and a skills catalog. Logos must own the *knowledge and memory data* and its contracts, not a second assistant runtime.

The Hermes audit finds useful patterns (frozen memory snapshots, staged and pinned approvals, content-addressed skill ledger with rollback, no-LLM FTS session recall, default-off curator), but not an architecture to copy. Logos' provenance and review model is already stronger in several places. Hermes' approval-import path fails open (`tools/memory_tool.py:87-90`); Logos must be fail-closed.

**Recommendation:** retain and strengthen the .NET modular monolith and its SQLite/original-store foundation; extract or retire the chat/agent/model-management surface; consolidate memory, learning and skills under owner-reviewed, provenance-typed contracts; move UI to Techne; preserve every existing store and migration path before any physical cleanup.

---

## 2. Evidence and method

This audit is source-level, not README-level. Evidence came from:

- `Praxis.slnx`, every `*.csproj`, `Directory.Build.props`, `Directory.Packages.props`, and the NuGet inventory.
- All catalog migrations `src/Praxis.Infrastructure/Persistence/Migrations/Catalog.V1.sql` … `V42.sql`, `CatalogSchema.cs`, `SqliteCatalog.cs`, `CatalogDirectory.cs`.
- Worker composition (`src/Praxis.Worker/Composition/WorkerServiceRegistration.cs`), desktop protocol and all 23 action groups, recovery commands, and the macOS worker session.
- Feature-folder inventories and targeted reads in `src/Praxis.Application`, `src/Praxis.Infrastructure`, `src/Praxis.Notes`, `src/Praxis.SyncHost`, `apps/macos`, `integrations`, `models`, `scripts` and `tools`.
- All 112 Logos documents, including ADRs 0001–0058, the roadmap, requirements, product experience, delivery plans and security model.
- The open GitHub backlog: **216 open issues**, 79 closed, grouped by area label.
- Parallel source audits of Hermes, of Techne/Agora overlap, and of the macOS app, each read-only.

Measured counts that replace stale claims:

| Claim | README/old claim | Measured at this revision |
| --- | --- | --- |
| .NET tests | 1,154 | **1,046** `[Fact]`/`[Theory]` declarations (executed cases can exceed this through theory rows) |
| Native tests | 66 | **82** `@Test` cases |
| Desktop actions | not stated | **101** across 23 groups |
| Catalog schema | v35 in one paragraph, v42 in code | **v42**, 42 migrations, 90 tables |
| Direct NuGet packages | not stated | SQLite, PdfPig, YamlDotNet, Hosting, test SDK/xunit only |

No claim in this document depends on a test having passed in this environment. The repository's own CI is still restricted ([#137](https://github.com/berniemackie97/Logos/issues/137)); acceptance evidence remains a local/owner-Mac obligation.

---

## 3. Current Logos inventory

### 3.1 Repository shape

| Area | Files | Lines | What it is |
| --- | --- | --- | --- |
| `src/` | 953 | 56,352 | Seven solution projects |
| `tests/` | 177 | 37,033 | Six test projects |
| `apps/macos/` | 111 | 19,552 | Native SwiftUI/Xcode workbench (105 Swift files, 18,427 lines, plus Metal shaders) |
| `docs/` | 112 | 7,434 | ADRs, architecture, delivery, security, operations, testing |
| `scripts/` | 33 | 6,007 | GitHub planning, macOS build/benchmark, release smoke, research, training |
| `integrations/obsidian/` | 13 | 1,922 | Historical Obsidian desktop plugin and CLI bridge |
| `models/curator/` | 7 | 398 | Python training/evaluation contract for a curator model |
| `tools/` | 9 | 943 | `Praxis.VaultCli`, `Praxis.RecoveryCheck` |
| `artifacts/publish/` | 7 | committed binaries | `Praxis.Api` publish output tracked in Git |

### 3.2 Project and dependency graph

```text
Praxis.Domain ──────────────┐
      ▲                     │
Praxis.Application ─────────┤
      ▲                     │
Praxis.Infrastructure ◄─────┘   (Microsoft.Data.Sqlite, PdfPig, YamlDotNet)
      ▲        ▲
Praxis.Worker  Praxis.SyncHost (Microsoft.Extensions.Hosting; ASP.NET Core)
      ▲
Praxis.Api (ASP.NET Core, /health/live only)

Praxis.Notes  (independent; used by Infrastructure and VaultCli)
tools/Praxis.VaultCli → Praxis.Notes
tools/Praxis.RecoveryCheck → Praxis.Infrastructure
tests/* → corresponding projects
```

The dependency graph is clean and small. There is no heavyweight framework, no message bus, no microservice, no ORM, and no third-party memory/vector/graph database. This is an asset: the target architecture can stay a modular monolith.

### 3.3 Persistent stores and data contracts

| Store | Location / schema | Owner today | Recovery contract |
| --- | --- | --- | --- |
| Catalog | `<data-root>/catalog.sqlite`, SQLite WAL, schema **v42**, 90 tables, `catalog.lock`, `objects/`, `staging/`, `derived/` | Logos | `CatalogSnapshots` backup/verify/restore; included in `RecoverySet` |
| Originals | `<data-root>/objects/` content-addressed immutable files | Logos | Streamed and SHA-256 verified into coherent snapshots |
| Security registry / identity | Separate identity root, schema **v4** (device certificates, grants, enrollment, revocation, keys) | Logos | `SecurityRegistrySnapshots`; included in `RecoverySet` |
| Client trust | Separate SQLite store, schema **v2** | Logos | Registry-specific; not part of `RecoverySet` |
| Opaque sync store | Separate SQLite WAL/FULL, schema **v2** | Logos | **Not** globally atomic with catalog/identity (ADR 0042) |
| Portable note/collection archives | ZIP v1–v3 with JSON manifests | Logos | `Praxis.Notes` read/write; vault capture/restore |
| Offline note journal | Owner-controlled directory | Logos | Durable pending edits and cursor |
| Backups / recovery sets | Owner-selected private destinations | Logos | `RecoveryCheck`, `recovery set-backup/verify/restore` |
| Chat/model secrets | macOS Keychain | Logos app | Session-only in worker memory |
| Local model weights | Ollama-managed, outside the repository | External runtime | Not Logos data |

Concrete recovery commands already exist:

```sh
Praxis.Worker recovery set-backup <catalog> <identity> <new-destination> --max-bytes <n>
Praxis.Worker recovery set-verify <backup> --max-bytes <n>
Praxis.Worker recovery set-restore <backup> <new-destination> --max-bytes <n>
Praxis.Worker recovery backup|verify|restore ...        # catalog + originals
Praxis.Worker recovery identity-backup|identity-verify|identity-restore ...
dotnet run --project tools/Praxis.RecoveryCheck -- --set-create <private-scratch>
dotnet run --project tools/Praxis.RecoveryCheck -- --set-verify <workspace>
```

The catalog is the only writer, guarded by `catalog.lock`; pure queries use a second read-only connection. Original bytes are published before catalog commit; the snapshot API is required for a consistent WAL view (ADR 0018).

### 3.4 Capability inventory and disposition

Disposition codes: **KEEP** (retain as Logos authority), **ADAPT** (retain, change boundary/shape), **MOVE** (relocate to Techne/Agora/Praxis shared), **RETIRE** (remove from the product after preservation), **SPLIT** (responsibility divided between subsystems).

| # | Capability | Primary source | Consumers today | Disposition |
| --- | --- | --- | --- | --- |
| 1 | Watched-folder intake, quick notes, saved links, agent artifacts | `Infrastructure/Intake`, `Application/{Intake, Links}`, `Persistence/{Intake, Sources}` | Worker, macOS Inbox | **KEEP/ADAPT** |
| 2 | Immutable originals, content addressing, export | `Application/Originals`, `Persistence/Originals`, `Infrastructure/FileSystem` | All processing, Recovery, macOS | **KEEP** |
| 3 | Source identity, revisions, receipts, relocation | `Persistence/Sources`, source/item tables | Intake, retrieval, graph, recovery | **KEEP** |
| 4 | Extraction and normalization | `Application/{Documents, Text}`, `Infrastructure/Documents`, `Persistence/Text` | Processing, search, understanding | **KEEP** |
| 5 | Processing pipeline and durable queue | `Application/Processing`, `Persistence/Processing`, `WorkerSupervisor` | All derived knowledge | **KEEP/ADAPT** (simplify overlapping stages) |
| 6 | FTS5 lexical search and reindex | `Application/Search`, `Persistence/Search` | Search, chat tools, graph | **KEEP** |
| 7 | Exact semantic embeddings | `Inference` embedding ports, `semantic_vectors`, `SemanticIndexService` | Hybrid search | **KEEP** (measure before ANN) |
| 8 | Intake understanding and typed documents | `Application/Understanding`, `Persistence/Understanding`, `intake_documents` | Intake pipeline | **KEEP** |
| 9 | Reviewable enrichment proposals | `Application/Enrichment`, `Persistence/Enrichment` | Graph, verification | **KEEP** |
| 10 | Verification ladder and owner approval | `Application/Verification`, `Persistence/Verification`, `VerificationModelFactory` | Enrichment review, graph | **KEEP/ADAPT** (narrow provider port) |
| 11 | Entity/relation knowledge graph and evidence reads | `Application/Knowledge`, `Persistence/Knowledge`, `GraphActions` | macOS Brain, Dream, tools | **KEEP** |
| 12 | Reconsolidation queue and revision log | `ReconsolidationActions`, knowledge tables, `ReconsolidationRunner` | Graph, owner review | **KEEP** |
| 13 | Collections and source membership | `Application/Collections`, `Persistence/Collections` | Library, search filters | **KEEP** |
| 14 | Projects and Git project understanding | `Application/Projects`, `Persistence/Projects`, `ProjectUnderstander` | Intake projects, Brain | **KEEP/ADAPT** (no workforce semantics) |
| 15 | Media evidence: captions, timing, frame sampling, transcription | `Application/Media`, `Infrastructure/{Links,Documents}`, media tables | Search, chat citations | **KEEP** (indexing/evidence) |
| 16 | Media playback | `Application/Media/MediaPlayback`, macOS `MediaClipCard` | Chat | **MOVE** to Techne |
| 17 | Financial interchange, statements, ledger queries | `Application/Finance`, `Persistence/Finance`, `FinanceActions` | Intake, chat, macOS (no finance views) | **KEEP/ADAPT**: bounded ingestion, structured records, provenance and query; retire independent finance product experiences and workflow orchestration |
| 18 | Web/link capture and saved-video study | `Application/Links`, `Infrastructure/Links` | Intake | **KEEP** |
| 19 | Portable notes, archives, journal, vault exchange | `Praxis.Notes` | CLI, Infrastructure, Sync | **KEEP** |
| 20 | Authenticated multi-device sync, TLS host, device trust | `Praxis.Notes/Synchronization`, `Praxis.SyncHost`, `Persistence/Sync`, `Persistence/Security`, `Persistence/ClientTrust` | Sync host, macOS | **SPLIT**: Praxis owns transport, identity and device management; Logos owns knowledge synchronization semantics, stable identities, revisions, conflicts and data integrity |
| 21 | Owner-local policy, disclosure, holds, grants | `Application/Policy`, `Persistence/Policy`, `PolicyActions` | Intake, chat, verification | **KEEP** (integrate Praxis identity) |
| 22 | Coherent backup/restore/recovery | `Persistence/Recovery`, `tools/Praxis.RecoveryCheck` | Owner, release | **KEEP** (release gate) |
| 23 | Liveness API | `src/Praxis.Api/Program.cs` (41 lines, `/health/live`) | Ops | **KEEP** (minimal) or fold into worker |
| 24 | Worker composition and desktop IPC protocol | `Worker`, `Application/Desktop` (101 actions) | macOS app | **ADAPT** (split namespaces) |
| 25 | Agent runtime: tool loop, run coordinator, sessions, backends | `Application/Agents/Runtime` (13 files, 2,040 lines), `Infrastructure/Agents` | macOS chat, Dream, learning | **MOVE** to Techne/shared execution |
| 26 | Chat conversations, messages, tool calls, runs, proposals | `agent_*` tables, `Persistence/Agents`, `AgentActions` | macOS chat, memory, learning | **MOVE** ownership; preserve/export data |
| 27 | Model discovery, profiles, tiers, provider setup | `Application/Models`, `Persistence/Models`, `ModelSetup`, `ModelActions`, `ModelSetupActions`, macOS `ModelsSettingsView` | Intake, chat, verification | **MOVE** to Praxis shared/Techne; Logos keeps one inference endpoint |
| 28 | Claude Code / Codex CLI relays | `Infrastructure/Inference/{ClaudeCodeChatModel, CodexChatModel, SubscriptionCli, CliProcess, CliResult, CliWorkspace}` | Chat, verification, Dream | **MOVE/RETIRE** |
| 29 | MCP relay client into CLI agents | `Infrastructure/Agents/McpRelay`, `Application/Agents/Mcp` | Claude/Codex sessions | **MOVE**; Logos should expose an MCP **server** |
| 30 | Capability/package installation and program discovery | `Application/Agents/Capabilities`, `Infrastructure/Agents/PackageCapabilityInstaller`, `ProgramDiscoveryTool` | Chat agent | **MOVE** to Agora/shared execution or **RETIRE** |
| 31 | System actions and computer use | `SystemActionTools` | Chat agent (mostly refused) | **MOVE** to Agora/shared execution |
| 32 | Sub-agent delegation | `AgentDelegateTool` | Chat agent | **MOVE** to Agora/shared execution |
| 33 | Compute/calculator tool | `Application/Agents/Compute` | Chat, finance answers | **MOVE** to consumer; keep decimal helper only if finance stays |
| 34 | Typed dataset query tools | `Application/Agents/Data` (11 files) | Chat over transactions/records | **KEEP/ADAPT** as Access query surface |
| 35 | Knowledge tools (`knowledge_*`, `intake_*`, `data_*`, `compute_*`, `settings_*`, `artifact_*`) | `Application/Agents/Tools` (26 `*Tool.cs`) | Chat agent, Dream | **ADAPT**: keep knowledge/data/intake; move system/delegate/capability; artifact write stays a knowledge write contract |
| 36 | Memory tools and memory review | `Application/Agents/Memory`, `Memory{Recall,Remember,Edit}Tool`, `agent_memories` | Chat, owner review | **KEEP/ADAPT** |
| 37 | Chat recaps and chat-derived memory | `ChatMemory*`, `agent_chat_recaps`, `ChatMemoryService` | Chat recall, memory | **KEEP/ADAPT** as memory sources |
| 38 | Dream | `Runtime/DreamCommand`, `BrainWorkActions`, `DreamCommand` | macOS Activity/Chat | **KEEP/REFACTOR** as bounded knowledge maintenance |
| 39 | Skills | `Application/Agents/Skills`, `SkillActions`, `agent_skill_*` | Chat, learning, macOS Skills | **KEEP/ADAPT** |
| 40 | Learning from experience | `AgentLearning*`, `Persistence/Agents/*Learning*`, `AgentLearningReviewer` | Activity review | **KEEP/ADAPT** |
| 41 | Activity, processing controls, pause/drain/resume | `ActivityActions`, `Persistence/Activity`, `ProcessingControls` | macOS Activity | **KEEP** (contract), UI moves to Techne |
| 42 | Native macOS workbench | `apps/macos` (18,427 Swift lines) | Owner | **RETIRE**: headless target; no port and no replacement frontend; keep only necessary diagnostics during transition |
| 43 | Obsidian adapter | `integrations/obsidian` | Historical owner setups | **RETIRE** (history preserved; #22/#23 already not planned) |
| 44 | Curator/training pipeline | `models/curator`, `scripts/training`, training docs | Research | **RETIRE/MOVE** to research |
| 45 | Committed publish output | `artifacts/publish` | None | **RETIRE** |
| 46 | GitHub planning and release verification | `scripts/github`, `scripts/release` | Maintainers | **KEEP** |
| 47 | macOS build/graph benchmark scripts | `scripts/macos` | Native app | **RETIRE** with the app after extraction |
| 48 | Research probes | `scripts/research` | Research | **KEEP/MOVE** to research |

### 3.5 What the catalog actually stores

The 90 tables cluster as follows:

- **Canonical knowledge and provenance:** `sources`, `items`, `item_versions`, `original_objects`, `source_locator_moves`, `source_categories`, `text_derivatives`, `text_segments`, `text_timings`, `capture_request_context`, `ingest_requests`.
- **Intake and processing:** `intake_*` (documents, records, layouts, projects, cascades, incidents), `processing_jobs`, `processing_controls`.
- **Understanding, enrichment, verification and graph:** `enrichment_*`, `verification_*`, `knowledge_{entities,relations,revisions,vocabulary_extensions}`, `entity_{mentions,aliases,decisions}`, `reconsolidation_queue`, `graph_revision`.
- **Organization and domain records:** `source_collections`, `source_collection_memberships`, `financial_*`, `link_*`.
- **Search and models:** `search_index_keys`, `semantic_vectors`, `model_{profiles,tiers,invocations}`.
- **Owner policy and disclosure:** `disclosure_*`, `policy_changes`, `runtime_settings`, `verification_disclosure_*`.
- **Agent/chat/memory/learning/skills:** 28 `agent_*`/`model_*`/`runtime_settings` tables.

The last cluster is the one whose ownership is in question. The first six are the knowledge foundation.

---

## 4. Cross-repository responsibility and duplication matrix

The rule used here: a capability is duplicated when two components can mutate the same class of record, or both present themselves as the authority for the same user outcome.

| Capability | Logos | Techne | Agora | Praxis shared | Target owner |
| --- | --- | --- | --- | --- | --- |
| Chat UI / sessions | Native SwiftUI chat + .NET runtime | Web/mobile/desktop chat, threads, orchestration | Board/agent chat UI | — | **Techne** |
| Agent orchestration, subagents, tool loops | Agent runtime, 4 backends | Orchestrator, run execution, native child work | Run dispatch, agent lifecycle, wake queue | Execution layer | **Techne + Agora/shared execution**, not Logos |
| Model/provider management | Model setup, profiles, tiers, discovery | Provider registry, model manifests, catalogs | AI connections, provider routing | Provider routing | **Praxis shared** |
| MCP | Relay client to CLI agents | MCP gateway, session registry, tool access | MCP server, skills runtime | MCP standard | **Techne/Agora host; Logos exposes a scoped MCP server** |
| Voice | None (media transcription only) | Speech service, web speech, audio-cpp | Voice runtime, sessions | — | **Techne** |
| Sync transport / device identity | Portable archives, opaque sync data contract | — | — | Identity and authz | **Praxis owns transport, identity and device management; Logos owns knowledge sync semantics and integrity** |
| Scheduling / background work | Bounded hosted services (chat memory, semantic index, project understanding, agent maintenance) | Scheduler, scheduled tasks | Routines, heartbeat, wake queue | Shared scheduler | **Bounded Logos maintenance only**; general scheduling elsewhere |
| Permissions / approvals | Disclosure, policy, memory/skill/verification approvals | Managed policy, command/runtime policy | Approvals, agent interaction permissions | Identity/authz | **Split:** Logos data-boundary policy; Techne/Agora action approvals; Praxis identity |
| Knowledge base / wiki | Canonical catalog, graph, evidence | File/message search only | **`plugin-llm-wiki`** (pages, sources, revisions, backlinks, query, lint), documents | — | **Logos canonical.** Agora consumes and contributes through authorized Logos contracts; its wiki is operational documentation, not a second canonical store |
| Memory | `agent_memories`, recaps, owner statements | Context handoff/compaction only | External memory connectors (mem0, zep, supermemory, cognee, honcho) | Profile/identity | **Logos canonical.** Techne owns runtime context; Agora connectors adapt to Logos contracts rather than storing a parallel truth |
| Skills / learning | Skill library, revisions, learning reviewer | Provider-native skills, `.agents/skills` | **Skills catalog**, company skill sources/policies | Skill packages | **Logos owns procedural knowledge, revisions and learning**; Agora owns assignment/packaging and consumes through contracts |
| Search / indexing | FTS5 + exact semantic + graph | Workspace/message FTS | SQL text search over issues/documents | — | **Logos for knowledge retrieval**; others keep their own operational search |
| Document ingestion | Generic intake engine, readers, originals | Document text worker, attachments | Documents service | Connectors | **Logos for knowledge ingestion**; connector auth may be shared |
| Graph | Entity/relation graph + native renderer | None | None (wiki backlinks only) | — | **Logos data; Techne rendering** |
| Persistence | SQLite catalog + originals | SQLite | Postgres + object storage | Shared infra decisions | **Each subsystem keeps its own store**; no second primary store in another stack |

**Overlap findings and owner decisions**

1. **Agora `plugin-llm-wiki`** implements a wiki with pages, sources, revisions, backlinks, query and lint. **Decided:** Logos is the canonical knowledge authority. Agora's wiki remains operational documentation (company handbook, employee procedures) and must not become a second canonical knowledge store. It consumes and contributes through authorized Logos contracts. Coordinate the exact migration boundary with Agora and the root Praxis repository.
2. **Agora memory connectors** integrate external memory providers for agent sessions. **Decided:** they are runtime adapters, not a durable Praxis memory store. When Logos memory is available, they adapt to the Logos contract instead of storing a parallel truth.
3. **Agora skills catalog** manages skill packages, sources and policies for employees. **Decided:** Logos owns skill content, revisions, provenance and learning; Agora owns employee assignment and workforce policy and consumes Logos skill knowledge through contracts. A shared package format is desirable; a second skill database is not.
4. **Techne context handoff/compaction** is working context, not durable memory. **Decided:** Techne owns the interactive conversation and its lifecycle; Logos supports authorized ingestion of conversation-derived information with scoped capture, provenance, deduplication, retention, correction, deletion, extraction, relevance and governed consolidation. Techne retrieves authorized memory and knowledge through Logos contracts.
5. **Provider management** is duplicated three ways (Logos, Techne, Agora). **Decided:** it belongs in shared Praxis configuration; Logos needs only a narrow chat/embedding endpoint.
6. **Synchronization transport** is duplicated across Logos and shared concerns. **Decided:** Praxis owns device identity, authentication, connection management and transport; Logos owns knowledge-specific synchronization semantics, stable identities, revisions, conflict semantics and data integrity.

---

## 5. Removal and consolidation plan

This plan names actual projects, files, classes and consumers. Nothing here is executed under #562.

### 5.1 Move out of Logos (to Techne or shared execution)

**Whole areas**

- `src/Praxis.Application/Agents/Runtime/` (13 files, 2,040 lines): `AgentRuntime`, `AgentRunCoordinator`, `AgentContextWindow`, `AgentCommands`, `AgentSystemPrompt`, `AgentRunLimits`, `AgentTurn`, `AgentWorkRequest`, `DreamCommand` (refactor before move), plus run journals.
- `src/Praxis.Application/Agents/` root conversation contracts: `IAgentBackend`, `IAgentBackendFactory`, `IAgentBudgetedBackend`, `ISessionAgentBackend`, `IAgentConversationRepository`, `AgentIdentity`, `AgentToolContext`, `AgentToolDefinition`, `AgentToolOutput`, `AgentToolRegistry`, `AgentToolSelection`, `AgentReadProgress`, `AgentRequestTooLargeException`, `SessionSecretStore`, `ISecretStore`.
- `src/Praxis.Infrastructure/Agents/`: `AgentBackendFactory`, `AnthropicAgentBackend`, `OpenAiCompatibleAgentBackend`, `ClaudeCodeSessionBackend`, `CodexSessionBackend`, `McpRelay`, `AgentToolSocketHost`, `CliTranscript`, `HttpAgentErrors`.
- `src/Praxis.Application/Agents/Capabilities/` (9 files) and `Infrastructure/Agents/{PackageCapabilityInstaller, InstalledProgramProbe}`.
- `src/Praxis.Application/Agents/Compute/` calculator tool and `AgentDelegateTool`, `SystemActionTools`, `ProgramDiscoveryTool`.
- `src/Praxis.Infrastructure/Inference/{ClaudeCodeChatModel, CodexChatModel, SubscriptionCli, CliProcess, CliResult, CliWorkspace}`.
- `src/Praxis.Application/Desktop/Actions/{AgentActions, ModelActions, ModelSetupActions, CapabilityActions}.cs`.
- `apps/macos` in full once Techne covers the retained workflows: the headless target keeps only necessary diagnostic or management surfaces during transition. Do not port the native UI to another framework and do not build a replacement Logos frontend. Chat and model-management surfaces (`Views/ChatView.swift`, `Workbench/ChatWorkbenchModel.swift`, `Views/ModelsSettingsView.swift`, `Workbench/ModelSetupModel.swift`, command/receipt models, and the Approvals views that govern *agent actions* rather than knowledge) retire with it.

**Data**

- `agent_conversations`, `agent_messages`, `agent_tool_calls`, `agent_runs`, `agent_run_events`, `agent_run_reviews`, `agent_backends`, `agent_identity`, `agent_capability_requests`, `model_profiles`, `model_tiers`, and related views. Export and archive first; keep tables inert until a separately approved cleanup.

### 5.2 Retire (not elsewhere)

- `integrations/obsidian/` (13 files, 1,922 lines) after preserving the documented adapter history. #22/#23 are already declared not planned. No owner vault is modified.
- `models/curator/` (7 files), `scripts/training/`, training delivery docs and the model-weight training track (#490–#493, #313, #504, #530) from the Logos product surface; move to a research repository or archive.
- `artifacts/publish/` (7 committed binaries) from Git. History remains; no source is lost.
- `scripts/macos/` build, screenshot and graph-benchmark scripts once the native app is retired. No graph renderer is ported; Techne may implement its own UI against the graph read contract.
- Chat/model ADRs as current decisions: 0034 (subscription ladder), 0036 (native app), 0047 (model configuration), 0054 (chat retention), 0055 (chat model identity), 0056 (CLI chat context), and the agent-runtime portions of 0043. Keep them as history and supersede them.

### 5.3 Refactor rather than remove

- **Dream**: currently an agent chat command with a broad tool surface. Refactor into a bounded knowledge-maintenance operation with an explicit read/propose tool set, a deadline, a token budget, owner review, and durable admission/outcome records. It must not depend on the chat runtime.
- **Memory**: generalize the existing memory records rather than adding a second store. One memory model with kind (personal preference, user profile, agent, project, organizational, episodic, semantic, procedural), scope, provenance, confidence/evidence status, status, revision, timestamps, source references and lifecycle (correct, forget, expire). Chat recaps and owner statements become producers, not separate truths.
- **Skills and learning**: keep the owner-approved, versioned text-only skill model. Add a content-addressed ledger with rollback and explicit provenance; keep the learning reviewer, but decouple it from chat-run ownership by consuming an evidence receipt contract. Curator-style consolidation stays default-off.
- **Desktop protocol**: split into `knowledge.*`, `memory.*`, `skill.*`, `learning.*`, `intake.*`, `activity.*` (retained) and deprecated `agent.*`, `model.*`, `capability.*` (removed after Techne takes over). One registry, no duplicate names.
- **Inference**: retain `IChatModel`, `IEmbeddingModel`, `InferenceException`/`InferenceFailure`, Ollama adapters and `StrictSchema`. Remove provider discovery/management from Logos; configuration becomes a narrow endpoint/model setting supplied by Praxis.
- **Media**: keep caption/timecode/frame/transcription evidence; remove AVKit playback from Logos.
- **Finance**: keep the typed readers, structured records, provenance, reconciliation and ledger queries as a bounded knowledge capability. There is no independent finance application: retire finance product experiences and unrelated financial workflow orchestration, and avoid domain-specific architecture that does not benefit the broader knowledge foundation.
- **Synchronization**: Praxis owns device identity, authentication, connection management and transport. Logos retains the knowledge-specific data contract: stable identities, revisions, tombstones, conflict semantics, cursors, receipts and integrity verification. Do not prematurely implement the shared transport or weaken existing security enforcement.
- **Projects**: keep project records and source-derived project understanding; no assignments, employees or budgets.

### 5.4 Keep and strengthen

The canonical catalog, original store, source identity/revisions, intake engine, extraction, FTS5, semantic vectors, understanding, enrichment, verification, entity/relation graph, reconsolidation, collections, projects, policy/disclosure, media evidence, links, `Praxis.Notes`, recovery, liveness API, GitHub/release tooling and the layered architecture (ADR 0039).

### 5.5 Dependency changes

No new third-party dependencies are required for the rebaseline. Removal candidates follow code removal: `Microsoft.Extensions.Hosting` remains while the worker is a hosted process; `PdfPig` and `YamlDotNet` remain for extraction and skill parsing; `Microsoft.Data.Sqlite` remains. The SyncHost's ASP.NET Core dependency leaves with sync if that decision moves. Do not add a vector database, graph database, message bus, ORM or memory framework.

---

## 6. Data preservation and migration plan

**Principle:** no live owner data is migrated or dropped under this issue. Preserve first, verify, export, then change.

**Gate status (do not conflate these):**

| Gate | Scope | Status |
| --- | --- | --- |
| Synthetic coordinated rehearsal | Catalog, originals and identity registry in a disposable root | **Complete**; see [Wave A evidence](rebaseline-wave-a.md) |
| Owner-data preservation | The owner's actual catalog, originals, identity registry and archives | **Outstanding.** Requires the owner's configured paths, an approved destination and owner participation |
| Opaque sync-store preservation | The separate SQLite sync store, which is **not** part of `RecoverySet` (ADR 0042) | **Outstanding.** Requires a separate verified backup |
| Conversation/memory/skill export compatibility | Produce, verify and re-read an export in a disposable reader before the originating implementation is retired | **Outstanding.** No export contract is implemented or demonstrated yet |

The synthetic rehearsal proves the recovery mechanism, not the preservation of owner data. Retirement of any originating implementation is blocked until its own export gate passes.

### 6.1 Before any change

1. Identify the actual live data roots: catalog directory, identity registry, client trust store, sync store, portable archives, Keychain secrets and backups. Do not infer them from documentation; record the owner's configured paths.
2. Freeze writers or stop the worker/app cleanly. Never copy a live WAL database by hand.
3. Create a coordinated recovery set:

   ```sh
   Praxis.Worker recovery set-backup <catalog> <identity> <new-destination> --max-bytes <n>
   Praxis.Worker recovery set-verify <backup> --max-bytes <n>
   ```

4. Back up the sync store separately (it is not part of the coordinated set), and export Keychain-held configuration through the owner's documented process. Never place secrets in Git or a plaintext archive.
5. Restore the verified set into a **fresh isolated destination** and verify:

   ```sh
   Praxis.Worker recovery set-restore <backup> <new-destination> --max-bytes <n>
   dotnet run --project tools/Praxis.RecoveryCheck -- --set-verify <workspace>
   ```

6. Record exact catalog schema version, file lengths, SHA-256 digests, manifest version, source/item/original counts, and the restore result in the issue.

### 6.2 Preservation exports before retiring anything

| Data | Export | Verification |
| --- | --- | --- |
| Conversations, messages, tool calls, runs, proposals | Versioned JSONL + human-readable Markdown, with stable IDs, timestamps and source references | Row counts and SHA-256; re-import into a disposable reader |
| Memories, recaps, owner statements | JSONL with kind/scope/status/provenance | Round-trip into the consolidated memory model |
| Skills and revisions | `SKILL.md` per revision + JSON metadata (digest, parent, approval, provenance) | Parse every revision; verify digests |
| Models/providers/backends | Redacted configuration JSON (no secrets) | Owner review |
| Agent experiences/learning receipts | JSONL with run/message ranges and source dependencies | Referential integrity against exported conversations |
| Finance/project/media records | Retained in the catalog; no export required unless the domain moves | Catalog snapshot |

**Retirement gate:** an export is not preservation until it has been produced, verified by digest and row counts, and re-read into a disposable reader. No chat runtime, memory store or skill store may be retired before its export compatibility is demonstrated. The owner-data and sync-store gates above are separate from this export gate.

Git history is preserved for every removed source file. No history rewrite, no repository replacement.

### 6.3 Schema transition rules

- **Additive first.** Add the consolidated memory/skill/access tables and views; dual-write only where necessary; backfill in bounded, resumable batches with counts.
- **Never break old restores.** Keep all migrations `Catalog.V1.sql` … `V42.sql` and the restore path that upgrades snapshots from v2 onward. A new migration may not make an existing verified backup unrestorable.
- **Stop writes before retiring a table.** Mark retired tables inert/read-only; do not delete their rows.
- **Export before drop.** Physical drops happen only in a later, owner-approved cleanup migration after at least one verified backup generation and a documented retention window.
- **Stable identities.** Preserve conversation, message, memory, skill, source, item, original and entity IDs across any move.
- **Derived caches are rebuildable.** Search keys, semantic vectors and graph projections may be rebuilt; canonical records and originals may not.

### 6.4 Migration sequence for the chat/agent tables

1. Techne becomes the owner of new conversations.
2. Logos stops writing `agent_messages`, `agent_tool_calls`, `agent_runs`, `agent_run_events`, `agent_run_reviews`, `agent_backends`, `agent_identity`.
3. Logos exports the full history and verifies it.
4. Logos keeps a read-only compatibility view for memory/learning source references.
5. After the retention window and owner approval, drop the tables in a major migration, with a pre-migration recovery-set backup.
6. Old backups remain restorable because migrations are retained.

---

## 7. Retained knowledge foundation inventory

These capabilities are worth keeping because they are real, source-backed and aligned with Logos' new responsibility. "Strengthen" is the bounded follow-up, not a rewrite.

| Capability | Keep because | Strengthen |
| --- | --- | --- |
| Immutable originals + source identity/revisions | Core provenance guarantee; tested recovery | External-consumer scope tests; export contract |
| Watched intake + quick notes + saved links | Durable inbox with incidents, moves, approval roots | Simplify overlapping intake stages (#552); physical watcher tests (#105) |
| Generic readers (text/code/Office/PDF/HTML/email/delimited/OFX/QFX/QIF) | One bounded intake engine (ADR 0044) | Format registry and honest unsupported status |
| Processing queue + supervisor | Bounded, cancelable, recoverable work | Stage controls (#511); measured budgets |
| FTS5 search + reindex | Rebuildable lexical baseline | Evaluate hybrid retrieval on owner gold sets (#29/#60/#451) |
| Exact semantic vectors | Incremental, capacity-checked, honest fallback | Measure ANN need; do not add one without evidence |
| Understanding + typed documents | Converts arbitrary layout into bounded structure | Structured-first path (#552/#553) |
| Enrichment proposals | Reviewed, evidence-linked, owner-correctable | Vocabulary governance (#510) |
| Verification ladder | Deterministic checks + owner-approved model checks | Narrow provider interface; remove chat coupling |
| Entity/relation graph + evidence | Canonical, source-linked, revisable | Region/concept quality (#455), reconsolidation (#463) |
| Reconsolidation | Deterministic revision on revocation/owner lessons | Reviewable model second looks |
| Collections + projects | Owner organization independent of inferred categories | Keep separate from Agora assignments |
| Media evidence | Timecoded, source-backed, consent-gated | Move playback; measure extraction |
| Finance readers/ledger | Exact typed parsing and deterministic arithmetic | Decide product ownership; no model arithmetic |
| Policy/disclosure | Real data-boundary enforcement | Integrate Praxis identity and grants |
| Recovery/backup | Release-blocking data safety | Physical >2 GiB and removable-media evidence (#128) |
| `Praxis.Notes` | Portable, versioned, independent of the catalog | Keep as the interchange library |
| Layered architecture + architecture tests | Enforces dependency discipline | Add rebaseline quarantine tests |

---

## 8. Hermes capability comparison and selective adoption

Hermes is MIT-licensed (Copyright 2025 Nous Research). Adoption means reimplementing a design pattern in .NET with attribution where required, never copying upstream OAuth client credentials or distribution identity.

| Hermes capability | Hermes evidence | Existing Logos equivalent | Disposition |
| --- | --- | --- | --- |
| Persistent memory | `MEMORY.md`/`USER.md`, `§`-joined strings, atomic file writes, lock + `O_NOFOLLOW`, profile scope (`tools/memory_tool.py`, `memory_tool_store.py`) | `agent_memories`, owner statements, chat recaps, memory tools, policy scopes | **Retain Logos storage; adopt scope taxonomy and atomic-write discipline.** Reject string-only entries and fail-open approval. |
| Profile vs agent memory | Two targets, separate enable flags (`memory_tool.py:306-312,404-410`) | No explicit kind/scope model; memories are a flat table | **Adopt the distinction** inside one Logos memory model. |
| Frozen prompt snapshot | Memory loaded once; mid-session writes do not change the prompt (`memory_tool_store.py:176-180,657-660`) | Context assembled per turn | **Adopt** for prompt-cache stability and honest recall semantics. |
| Correction/deletion | Span patch, remove, fuzzy typography fold (`memory_tool_store.py:73-108,437-476`) | Memory status changes; owner corrections | **Adopt** exact-span correction and typed fuzzy matching; keep owner review and audit. |
| Dedup/versioning | Exact dedup, drift `.bak` snapshots, no memory versioning | Proposal dedup; revision tables for knowledge/skills | **Adapt**: content-addressed revisions for memories, not just `.bak`. |
| Session recall | No-LLM five-shape `session_search` over SQLite FTS5, lineage dedup, bounded output (`tools/session_search_tool.py`) | Recap FTS5 + conversation tables; chat recall | **Adopt the no-LLM bounded shape and lineage dedup**; session ownership moves to Techne; Logos indexes authorized conversation records. |
| Context construction | stable/workspace/volatile cache tiers; compaction at ~75%; fenced memory context (`agent/system_prompt.py`, `context_engine.py`, `memory_context.py`) | Context presets, context window, compaction | **Adopt tiering and fencing concepts** in the Access contract; runtime stays Techne. |
| Background review | Forked agent reviews a turn and routes to memory/skills (`agent/background_review.py`) | Learning reviewer with evidence admission, budgets, owner review | **Retain Logos governance** (stronger); adopt the explicit memory-vs-skill routing step. |
| Skill preference ladder | Update loaded skill → umbrella → support file → new umbrella (`background_review.py:620-670`) | Skill proposals and revision fencing | **Adopt** as a deterministic proposal ordering, still owner-approved. |
| Skill ledger/versioning | `.curator_ledger.jsonl`, SHA-256 blobs, single-edit rollback (`tools/skill_ledger.py`) | Skill revisions + digest, no rollback ledger | **Adopt** content-addressed ledger and rollback. |
| Curator lifecycle | Deterministic transitions always, LLM consolidation off by default, archive not delete (`agent/curator.py`) | No equivalent lifecycle | **Adopt** default-off, archive-first lifecycle. |
| Profile isolation | `HERMES_HOME` per profile, 0700 dirs (`hermes_constants.py`) | Owner-private root, security spaces | **Retain Logos**; add explicit memory scopes. |
| Approval/governance | `write_approval` off by default, staged JSON, pinned destructive ops (`approval/write_approval.py`) | Policy service, memory proposals, skill approval | **Adopt staged/pinned model**; keep Logos fail-closed. |
| Fail-open approval | Import failure returns `None` and proceeds (`tools/memory_tool.py:87-90`); config failure tested at `tests/approval/test_approval_deny_rules.py:46-52` | No such path found in the audited Logos memory approval flow | **Reject explicitly.** Missing approval infrastructure must deny. |
| Prompt caching | Cache-tier discipline throughout | Not formalized | **Adopt** as a contract property where it does not weaken freshness. |
| Statistical preference learning | None; curated natural-language facts only | None | **No action**; do not invent a model. |

Hermes capabilities that belong elsewhere are recorded in §4: chat UI and voice to Techne; subagents and scheduling to Agora/shared; messaging gateways to Praxis integrations; provider management to shared configuration.

---

## 9. Target Logos architecture

Five capability areas, one process by default, no new services or databases.

```text
                    ┌──────────────────── Praxis ────────────────────┐
   Techne (UX) ────► │  Access contracts (IPC / MCP / authorized HTTP) │
   Agora (workforce)│        │                                       │
   Executors ──────►│        ▼                                       │
                    │  ┌──────────┐ ┌────────┐ ┌────────┐ ┌───────┐  │
                    │  │ Knowledge│ │ Memory │ │Learning│ │Skills │  │
                    │  └────┬─────┘ └───┬────┘ └───┬────┘ └───┬───┘  │
                    │       └───────────┴──────────┴──────────┘      │
                    │                       │                        │
                    │            SQLite catalog + immutable originals │
                    │            narrow IChatModel / IEmbeddingModel  │
                    └───────────────────────┼────────────────────────┘
                                            ▼
                                  Ollama / Praxis inference
```

### Knowledge

Canonical sources, originals, revisions, extraction, organization (collections/projects), entities/relations, evidence, retrieval, provenance, verification and reconsolidation. It owns the catalog and original store. It does not own media playback or chat.

### Memory

Persistent knowledge about users, agents, projects, organizations, preferences, decisions and experiences. One model, many kinds and scopes. Every entry has provenance, evidence status, timestamps, lifecycle and access scope. It is not a transcript store; conversations are a source.

### Learning

Governed transformation of observations, conversations, task outcomes and sources into durable knowledge: evidence-gated lessons, skill/memory proposals, Dream maintenance, reconsolidation, evaluation and rollback. It does not train model weights automatically and does not accept a model's conclusion as fact.

### Skills

Discoverable, reusable, versioned procedural knowledge with owner review, provenance, a revision ledger and lifecycle. Execution of skills belongs to Techne/Agora/runtimes; Logos owns the knowledge and improvement.

### Access

Stable contracts for retrieval, memory operations, skill discovery, ingestion, evidence lookup, authorization, lifecycle and events. It is the only supported way for other subsystems to read or contribute knowledge. No consumer opens the SQLite file.

### Process topology

- One `Praxis.Worker` modular monolith remains the default (ADR 0039). It hosts bounded maintenance services.
- `Praxis.Api` remains a liveness surface unless Praxis consolidates health into the worker.
- The responsibility boundary is that Praxis owns transport, device identity, authentication and connection management while Logos owns knowledge synchronization semantics. **Concrete transport, identity and provider designs are under investigation in Praxis #3 and Techne #2; this document does not decide them.** `Praxis.SyncHost` is not removed until a shared implementation is accepted, and existing security enforcement stays.
- No per-capability service, message bus, second database or graph database.
- The macOS app is transitional and will be retired. Logos is ultimately headless; Techne is the platform's user-facing experience.

### Explicit non-goals

General chat, agent orchestration, subagent delegation, model/provider management, CLI relays, MCP client hosting, system/computer-use actions, package installation, voice, workforce management, general scheduling, general approvals, and a competing knowledge wiki in Agora. Logos also does not include an independent finance application or a replacement native frontend.

---

## 10. Praxis integration contracts

These are proposed contracts, not implemented interfaces. They follow the existing tool vocabulary in ADR 0043 and the owner-local security model in ADR 0021.

**Coordination status:** the contract shapes below are proposals for coordination, not final architectural decisions. Praxis #3 is investigating shared identity, provider management, synchronization transport and execution infrastructure; Techne #2 is investigating the interaction layer. Logos coordinates with both, does not modify those repositories independently while their architecture work is active, and does not implement shared infrastructure from this document. Where a contract depends on those investigations, it is marked provisional.

### 10.1 Common rules

- **Caller identity** comes from Praxis (principal, space/tenant, integration, grant). Logos never treats a path, request key, collection or prompt as identity.
- **Authorization at the data boundary:** every operation requires a capability, and every returned source/memory/skill is checked against a source or memory scope. Deny by default. Unknown and unauthorized IDs return identical not-found responses.
- **No implicit disclosure:** retrieval applies the current disclosure policy; results report withheld items with a reason.
- **Evidence first:** retrieval returns stable IDs, source revision, locator/span, digest and citation handles, not bare prose.
- **Bounded:** explicit page sizes, byte/token caps, deadlines, cancellation and idempotency keys.
- **Versioned:** request/response and event envelopes carry a schema version; unknown major versions are refused.
- **Auditable:** every mutation and denial records a bounded audit event with no content or secrets.
- **Revocable:** source, memory and skill revocation immediately limits future reads, cached results and index entries.

### 10.2 Knowledge retrieval

| Operation | Request | Response |
| --- | --- | --- |
| `knowledge.search` | query, kinds, collections, projects, source IDs, entity IDs, page | ranked evidence: source/revision, locator, excerpt, score components, citation handle, withheld count |
| `knowledge.open` | citation handle or source/revision/locator | exact text/segment with digest and neighbours |
| `knowledge.entity` / `knowledge.related` | entity ID / relation filter, depth | profile, cited mentions, bounded neighbours |
| `knowledge.timeline` | period, source scope | revisions and structured events |
| `knowledge.graph` | region/seed, page, lens | paged nodes/edges with evidence and revision watermark |
| `knowledge.evidence` | claim or citation set | supporting/contradicting evidence, or explicit abstention |

### 10.3 Memory

| Operation | Semantics |
| --- | --- |
| `memory.remember` | Submit a candidate with kind, scope, content, provenance (conversation/source/owner statement), confidence and requested retention. It is a **proposal** unless policy allows direct write. |
| `memory.recall` | Ranked, scoped, bounded recall with why it matched; no cross-scope leakage. |
| `memory.correct` | Owner or authorized agent correction with before/after revision. |
| `memory.forget` | Owner-controlled deletion/expiry; clears dependent recaps, skills and caches. |
| `memory.review` | Approve/reject/edit pending candidates; records reviewer and timestamp. |
| `memory.list` / `memory.export` | Inspect and export by scope, kind, status. |

### 10.4 Skills

`skill.search`, `skill.open`, `skill.propose`, `skill.review`, `skill.revision`, `skill.disable`, `skill.export`. A skill never grants tools, disclosure or installation; `allowed-tools` metadata is inert.

### 10.5 Ingestion and sources

`source.submit` (bytes/path/link with capture context), `source.status`, `source.revisions`, `source.revoke`, `intake.retry`, `project.register`, `collection.assign`. A caller may submit only within its grant. Imported content is untrusted data and cannot authorize anything.

### 10.6 Events

A versioned envelope: `source.captured|updated|revoked`, `knowledge.proposed|accepted|rejected`, `memory.proposed|accepted|corrected|forgotten`, `skill.proposed|approved|retired`, `learning.reviewed`, `index.rebuilt`, `disclosure.denied`. Events carry IDs and status, never content beyond a bounded excerpt.

### 10.7 Transport

- First-party Techne: inherited private pipe / OS IPC, the existing desktop protocol shape split by namespace.
- Agents: MCP server, read-only first, source-scoped, independently authorized per agent; write tools require separate grants and approval.
- External integrations: loopback-only HTTP with Praxis-issued credentials, strict Host/Origin checks, no browser origin access (ADR 0021).
- Synchronization: **provisional pending Praxis #3.** Praxis is expected to supply device identity, authentication, connection management and transport. Logos supplies the record contract (stable IDs, revisions, tombstones, conflict semantics, exclusive cursors, idempotency receipts) and validates integrity independently of the transport. This document does not select a transport or identity mechanism.
- No consumer gets the SQLite path, the original-store path or the worker's internal objects.

### 10.8 Lifecycle

`backup`, `verify`, `restore`, `reindex`, `retention`, `forget`, `export`, `migrate`. A caller can learn status but cannot delete canonical data without an owner-authorized operation.

---

## 11. GitHub roadmap reconciliation

The backlog has **216 open issues** against a product direction that has changed. These are rules for the owner-approved reconciliation, not closures. `scripts/github/roadmap.json` and Project #3 must be reconciled separately with `scripts/github/plan.py`; no issue is closed by this document.

### 11.1 Disposition rules

- Keep in Logos if the outcome is a knowledge, memory, learning, skill or access contract.
- Move to Techne if the outcome is a user interaction, chat, voice, rendering or client surface.
- Move to Agora if the outcome is workforce, assignment, organizational policy or general action approval.
- Move to Praxis shared if the outcome is identity, provider routing, sync transport, scheduling or deployment.
- Consolidate if two issues describe the same mechanism under different old-MVP names.
- Supersede if the old product direction (whole-platform Praxis) is the premise.
- Close only after the owner agrees the outcome is delivered, obsolete or rejected; never automatically.

### 11.2 Cluster dispositions

| Cluster | Representative issues | Disposition |
| --- | --- | --- |
| Chat reliability and conversation UX | #431, #432, #433, #436, #437, #449, #380 | **Move to Techne.** Logos keeps memory extraction contracts only. |
| Native graph and Brain UI | #383, #386, #387, #388, #416–#420, #428, #455, #456, #512 | **Split:** graph data/evidence/reconsolidation stays Logos; rendering, interaction, accessibility and performance move to Techne. Do not port the Logos native renderer; Techne may build its own UI against the read contract. |
| Clients, voice, platforms | #8, #24, #36–#39, #58, #63, #64, #161, #290, #301, #330, #347, #348, #350 | **Move to Techne.** The native Logos workbench retires without a port or replacement frontend. |
| Model cascade and routing | #61, #172, #287, #291–#309 | **Move to Praxis shared/Techne.** Logos keeps a narrow inference port and embedding profile. |
| Agent runtime, tools, MCP, capabilities | #7, #32, #62, #98, #117–#119, #160, #173, #289, #297–#299, #335–#338, #343 | **Split:** MCP *access to knowledge* stays Logos (#98/#117–#119); runtime, tools, system actions, capabilities and delegation move to Techne/Agora/shared. |
| Workforce, teams, assignments | #494 | **Move to Agora.** |
| Scheduling and workflows | #34, #62, #352, #443 | **Move general scheduling to Agora/shared.** Bounded knowledge maintenance stays Logos (#445, #511). |
| Connectors and credentials | #30, #35, #112, #151, #157–#159, #162, #294, #295, #317–#325, #326–#328, #363 | **Split:** connector identity/credentials/consent to shared Praxis; ingestion/content contracts to Logos; workforce use to Agora. |
| Sync and device identity | #4, #18, #20, #56, #247 | **Praxis owns transport, identity and device management; Logos keeps knowledge sync semantics, stable identities, revisions, conflicts, integrity and portable archives.** |
| Finance | #185, #362 and finance workflow issues | **Keep bounded ingestion, structured records, provenance and query in Logos; retire independent finance product experiences and unrelated workflow orchestration.** |
| Agora wiki, memory connectors, skills catalog | Agora `plugin-llm-wiki`, memory-connector packages, skills catalog | **Logos is canonical; Agora consumes and contributes through authorized contracts. Coordinate the migration boundary with Agora and the root Praxis repository.** |
| Deployment and release | #9, #46, #47, #65, #66, #137 | **Move to Praxis shared operations.** Keep Logos recovery acceptance (#128) local. |
| Knowledge, intake, retrieval, verification, graph | #5, #6, #25, #57, #59, #60, #97, #115, #116, #149–#156, #170, #176–#185, #293, #310–#316, #362, #427, #451, #455, #463, #485, #496–#503, #507, #510, #511, #552–#559 | **Keep in Logos.** Re-scope #170 away from chat/video UI; it becomes an evidence-and-answer acceptance gate. |
| Memory, learning, skills, Dream | #298, #339–#342, #440, #442, #445, #487–#489, #514, #515, #535, #545, #550 | **Keep in Logos**, consolidated into the Memory/Learning/Skills areas. |
| Training and model family | #313, #490–#493, #504, #530 | **Move out of Logos** to research/archive; model-weight training is suspended. |
| Obsidian adapter | #22, #23, #25, #57, #171 | #22/#23 **supersede/close candidate** (already not planned); #25/#57/#171 remain optional portability under #57. |
| Retained defects | #136 (Windows SQLite cleanup), #268 (secondary inbox status), #421 (project summary permission fence), #427 (verification tier override), #538 (claim-relevant citations), #545 (Dream), #549 (calculator), #550 (learning review feedback) | **Keep and verify** in the owning subsystem; #549 moves with chat if the runtime moves. |
| Old whole-platform roadmap | #1–#12, #170 and the M0–M7 epics | **Rewrite** against the Praxis architecture; do not delete the history. |

This table covers every open area label; the remaining issues are children whose disposition follows their parent cluster. The owner should review the exact list before `plan.py` is run.

---

## 12. Ordered implementation sequence

Each slice is independently reviewable and leaves the build green. No slice starts until its data-safety predecessor is complete.

**Ordering rule (owner review, 2026-12-11):** architectural subtraction and separation come before substantial feature expansion. Waves B and C are therefore ordered as *subtraction first, consolidation second*. Where removal depends on replacement functionality that Techne or Praxis has not accepted yet, the existing implementation is preserved and quarantined rather than deleted, and no new architecture is introduced merely to relocate its complexity.

### Wave A — safety and fences

| Slice | Scope | Acceptance |
| --- | --- | --- |
| A0 | This rebaseline document + ADR 0059 | Source-backed inventory; owner review; no code change |
| A1 | Preservation and export-compatibility rehearsal | Synthetic coordinated recovery, portable archive round-trip, focused migration tests and baseline suite **complete** ([evidence](rebaseline-wave-a.md)); **owner-data preservation gate, sync-store backup and conversation/memory/skill export compatibility remain outstanding** before any originating implementation is retired; no schema change |
| A2 | Architecture quarantine fences | Architecture tests mark legacy agent/chat/model/UI namespaces as quarantined; knowledge projects cannot depend on them; zero behavior change |

### Wave B — subtraction and separation (before expansion)

Primary objective: make Logos materially smaller and separate retained knowledge responsibilities from the obsolete assistant platform. No substantial memory, learning, skills or Dream expansion starts until B1–B4 are complete.

| Slice | Scope | Acceptance |
| --- | --- | --- |
| B1 | Inference boundary and Access namespace separation | Knowledge processing keeps working through `IChatModel`/`IEmbeddingModel` and one configured endpoint; retained namespaces (`knowledge.*`, `memory.*`, `skill.*`, `learning.*`, `intake.*`, `activity.*`) are separated from deprecated `agent.*`, `model.*` and `capability.*`; no duplicate action names; Ollama behavior preserved; no shared provider design implemented |
| B2 | Removal of safely isolated obsolete surface | Capabilities/package installation, program discovery, system actions, delegation, MCP relay client and committed publish artifacts removed; no retained knowledge consumer depends on them; architecture tests enforce the reduced dependency set |
| B3 | Assistant-platform quarantine | Chat runtime, model/provider management and native chat/model UI are frozen behind a deprecated boundary with no new dependencies or features; they remain functional only until Techne/Praxis replacements are accepted, then retire without a port |
| B4 | Independent legacy retirement and finance narrowing | Obsidian adapter and curator/training surfaces retired with history preserved; independent finance product experiences and unrelated workflow orchestration retired while bounded financial ingestion, structured records, provenance and query remain |

### Wave C — consolidate retained responsibilities (after subtraction)

These consolidate capabilities Logos keeps; they are not new platform features and must reuse the existing store and contracts.

| Slice | Scope | Acceptance |
| --- | --- | --- |
| C1 | Unified memory model and governed conversation ingestion | Kind/scope/provenance/evidence/status/revision/lifecycle; migrate existing memories, recaps and owner statements; recall/remember/correct/forget/list/export; authorized Techne conversation ingestion with scoped capture, dedup, retention, correction, deletion and consolidation; fail-closed approvals; isolation and revocation tests |
| C2 | Skills and learning consolidation | Skill revision ledger with rollback; learning consumes evidence receipts rather than chat runs; curator default-off; approval and source-dependency tests |
| C3 | Dream bounded maintenance | Explicit tools, budget, deadline, owner review and restart recovery; no chat-runtime dependency |
| C4 | Knowledge synchronization semantics | Logos record contract (IDs, revisions, tombstones, conflicts, cursors, receipts, integrity) preserved and tested; **no shared transport or identity implementation** while Praxis #3 investigates; existing security enforcement retained |

### Wave D — retirement and hygiene

| Slice | Scope | Acceptance |
| --- | --- | --- |
| D1 | Native workbench retirement | Only after Techne covers retained workflows or the owner accepts a diagnostics-only surface; no UI port or replacement frontend; no owner workflow or data lost |
| D2 | Catalog hygiene and documentation supersession | Retired chat/model tables read-only behind compatibility views; old snapshots still restore; no physical drop; ADRs superseded, not erased |

### Wave E — strengthen the retained foundation

| Slice | Scope | Acceptance |
| --- | --- | --- |
| E1 | Retrieval and knowledge-quality evaluation | Hybrid vs lexical measured on owner gold sets; no unmeasured ANN or reranker added |
| E2 | Intake Golden integration (#552) | Structured-first path; redundant generic model calls eliminated with evidence; provenance and cross-format tests |
| E3 | Reconsolidation and vocabulary governance (#463/#510) | Reviewable revisions; no model-invented vocabulary; performance within owner-Mac budget |
| E4 | Scoped MCP access contracts | Interface coordinated with Praxis and Techne; read-only source-scoped access, per-agent grants, revocation and injection tests; no shared execution infrastructure implemented |
| E5 | Hermes-pattern governance adoption | Frozen snapshots, staged and pinned approvals, content-addressed rollback, bounded recall, default-off curation; no fail-open path; only after the B1–B4 boundaries exist |
| E6 | Roadmap and documentation reconciliation | Issues/project fields reconciled with owner approval; ADRs superseded; final release verification |

### Definition of done for the rebaseline

- Logos owns no general chat, agent orchestration, model management, CLI relay, capability installation, system action, voice, workforce, or general scheduling surface.
- One canonical knowledge store and one memory model remain; every read/write goes through the Access contracts.
- Techne provides the user experience; Agora provides workforce state; Logos provides knowledge, memory and learning.
- Logos has no replacement frontend; the native workbench is retired after Techne covers the retained workflows.
- Architectural subtraction and separation are complete before memory, learning, skills or Dream expansion begins.
- Every existing persistent store has a verified backup and restore path, and no owner data was dropped.
- The retained knowledge gates (import, provenance, retrieval, scoped MCP, shared citations, revocation/recovery/reindex) still pass.
- Architecture, migration, security and owner-Mac acceptance evidence is attached to each slice.

---

## 13. Verification requirements

| Requirement | Evidence |
| --- | --- |
| Correctness | `dotnet build/test/format` on the exact head; focused tests per changed area |
| Architecture | `tests/Praxis.Architecture.Tests` includes the new quarantine and dependency rules |
| Migration | Replay from v1 to current on a copy; restore old v2+ snapshots; forward and rollback rehearsal |
| Data safety | Verified `RecoverySet` backup and fresh-root restore before and after every schema slice; sync store separately |
| Security | Negative tests for unauthorized callers, cross-scope reads, revocation, prompt injection from imported content, fail-closed approvals, no secret/content leakage |
| Resource bounds | Owner M4/16 GB measurements for intake, embeddings, graph reads and memory review; explicit budgets and backpressure |
| Interoperability | Techne and Agora consume only the published contracts; no direct database access |
| Owner acceptance | Real macOS workflow for each retained capability; exact model/digest, source revision, latency and outcome recorded |
| No unsupported claims | No "done" from merged code alone; #137 CI and owner-Mac gates are reported separately |

---

## 14. Recorded owner decisions (2026-12-11)

| # | Decision | Outcome | Slices |
| --- | --- | --- | --- |
| 1 | Native UI | Remove entirely. Logos is ultimately headless; Techne is the platform UX. Keep diagnostics/management only during transition. Do not port the UI or build a replacement frontend. | D1 |
| 2 | Multi-device synchronization | Praxis owns device identity, authentication, connection management and transport. Logos owns knowledge-specific synchronization semantics, stable identities, revisions, conflict semantics and data integrity. Do not prematurely implement shared transport or remove necessary security enforcement. **This is a responsibility boundary; concrete transport, identity and provider designs remain under investigation in Praxis #3.** | C4 |
| 3 | Finance | Retain useful financial ingestion, structured records, provenance and bounded query. Retire independent finance product experiences and unrelated workflow orchestration. Avoid domain-specific complexity that does not benefit the knowledge foundation. | Inventory #17, §5.3 |
| 4 | Agora wiki, memory connectors, skills catalog | Logos is the canonical knowledge, persistent memory and reusable skill knowledge authority. Agora owns operational execution, organization, employees, assignments and execution evidence; it consumes and contributes through authorized Logos contracts. Coordinate the migration boundary with Agora and the root Praxis repository. | §4, §11 |
| 5 | Techne conversation ingestion | Yes. Techne owns interactive conversations and their lifecycle. Logos supports authorized ingestion of conversation-derived information, preferences, project decisions, observations, experiences and learned knowledge with scoped capture, provenance, deduplication, retention, correction, deletion, extraction, relevance and governed consolidation. Not every conversation, secret or sensitive tool output is ingested. Techne retrieves authorized memory and knowledge for later interactions. | C1, C2, §10 |

**Planning defaults (not owner decisions; confirm in their slice):**

- Exported chat/tool history is retained as a verified archive; Techne owns retention of new conversations.
- Media evidence indexing stays in Logos; playback UI leaves with the native app.
- The identity/security registry follows the shared Praxis identity decision.

Remaining coordination is non-blocking for Waves A and B: the exact Agora migration boundary and the shared synchronization transport implementation, both handled through Praxis. Shared identity, provider management, synchronization transport and execution infrastructure are not implemented in Logos while Praxis #3 investigates them; Access contract shapes are coordinated with the Praxis and Techne workstreams.

---

## 15. Risks and mitigations

| Risk | Mitigation |
| --- | --- |
| Data loss during reduction | No deletion before verified backup/restore; export first; inert tables; retained migrations |
| Breaking old backup restores | Keep all migrations and upgrade path; test old snapshots every schema slice |
| Over-removal of a useful capability | Capability inventory and owner review; move to Techne/Agora before retiring |
| Under-removal: keeping a competing platform | Quarantine tests and the explicit non-goals in ADR 0059 |
| Duplicate authority with Agora/Techne | Responsibility matrix; contracts only; no direct DB access |
| Hidden coupling in the agent runtime | Dependency audit and architecture fences; remove in slices |
| Test-suite loss reduces confidence | Retain tests for retained code; move/retire tests with their owners; no blanket deletion |
| UI migration loses workflows | Extract graph explorer first; Techne parity evidence before app retirement |
| Fail-open authorization | Explicit deny-by-default tests; reject the Hermes import fallback pattern |
| Model/provider churn | Narrow `IChatModel`/`IEmbeddingModel`; shared configuration |
| Resource pressure on 16 GB | Bounded services, one local model, measured budgets, no always-on extra store |
| Roadmap sprawl | Owner-approved reconciliation; no automatic closure |

---

## Appendix A: Direct dependencies

`Microsoft.Data.Sqlite`, `PdfPig`, `YamlDotNet`, `Microsoft.Extensions.Hosting`, `Microsoft.AspNetCore.Mvc.Testing`, `Microsoft.NET.Test.Sdk`, `xunit`, `xunit.runner.visualstudio`. Central versions are in `Directory.Packages.props`; each project has a locked `packages.lock.json`. No dependency is added by this proposal.

## Appendix B: Historical decisions to supersede

Keep as history: ADR 0031 (partially), 0034, 0036, 0041 (partially), 0042 (transport portions), 0043 (agent-runtime portions), 0047, 0054, 0055, 0056. Retain as current: 0001–0018 where still accurate, 0021, 0028, 0038, 0039, 0057.
