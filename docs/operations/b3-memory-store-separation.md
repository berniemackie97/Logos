# B3 increment: memory persistence without the chat repository

For #570, based on Logos `main` `4c723bf400704890e1bddaaf06d683fc3cc581bc`.

`IAgentMemoryStore` was already a retained, narrow contract, but its production SQL implementation lived entirely inside `SqliteAgentRepository`, which also owns chat backend configuration, conversations, transcripts and tool audit. Worker memory review and agent memory tools received that combined repository. This slice moves the existing memory and owner-correction SQL into `SqliteAgentMemoryStore`, exposed as `SqliteCatalog.Memories`. The store implements only `IAgentMemoryStore` and depends on the existing catalog connection/lock and injected clock.

Worker memory review, proposal validation, memory recall/remember/edit tools and proposal appliers now receive that retained store. The legacy chat repository forwards its existing memory methods to the same instance. There is one SQL implementation and one set of rows; legacy callers keep their existing behavior while retained consumers no longer need the combined chat repository for memory persistence.

No new service, database, schema, interface or wire contract was introduced. All historical migrations remain. The existing writer serialization, reader connection, status transitions, duplicate protection, structured-name correction protection, exact owner statements and timestamps are preserved. Conversation deletion still detaches memories instead of deleting them. Snapshot recovery remains unchanged.

## Dependencies deliberately retained

- `OwnerCorrectionService` still uses the chat backend factory and transcript append path to map an owner statement into proposed graph edits. Its statement persistence and proposal memory validation now receive the retained memory store directly. Replacing the interactive mapping needs a bounded consumer contract; this slice does not remove it.
- `SqliteChatMemoryStore` recaps and FTS depend on canonical conversation messages and their deletion lifecycle. No transcript storage or recap trigger is retired.
- `SqliteSkillRepository` is already separate, but skill experience eligibility and invalidation join stored runs and message citations through `AgentEvidenceSql`. Those provenance links remain.
- Learning consumes `ILearningJournal`; its persisted receipts still refer to run/message ranges, tool audit and source evidence. `AgentMaintenanceService` still resumes Dream through `AgentRunCoordinator`.
- Chat-memory, semantic-index and project-understanding hosts still use coordinator activity to avoid competing with interactive work. No concurrency/admission policy is weakened.
- The retained inference ports remain `IChatModel` and `IEmbeddingModel`; `VerificationModelFactory` still adapts quarantined subscription CLI providers during transition. Removing those providers needs the Praxis replacement gate.
- Chat runtime, model management, native surfaces and outbound MCP relay remain quarantined. No replacement integration or non-synthetic acceptance is inferred from this separation.

## Regression evidence

`AgentMemoryStoreTests` exercises direct memory operations without any backend or conversation configuration, plus cross-path visibility through the legacy facade. It checks approval transitions, duplicate edits, deletion, exact corrections, structured-name updates, conversation detachment and fresh disposable snapshot restore. `MemoryReviewActionsTests` now exercises the retained store directly through existing action names. Existing chat/memory/skills/learning tests continue to exercise the facade and production composition.

The Roslyn architecture fence applies to both new memory-store files without an exemption or new baseline edge. Physical runtime retirement, owner-data preservation, non-synthetic access, Keychain acceptance and the remaining B3 dependencies stay open.
