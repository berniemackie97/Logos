# B3 increment: read-only activity for background processing

For #570. Baseline: merged main `8f334d904bf2163cfb362b9667e8999c2bfce091`, after #590, #591 and #592. This slice changes no persistent data, migration or integration contract.

Recap maintenance, semantic indexing and project understanding needed only `AgentRunCoordinator.HasActiveRuns`, but depended directly on the quarantined execution class. They now consume `Processing.IRunActivity`, a read-only boolean signal. The existing coordinator implements it with its unchanged `HasActiveRuns` property. Worker composition aliases the existing singleton; no second counter, activity cache, scheduler, queue, persistence store or execution engine is created.

Learning/Dream coordination reads the same port for activity checks. The existing `AgentMaintenanceService` retains its execution dependency for durable Dream recovery and scheduling. Its order remains: refuse while a run or model call is active; restore pending work; recheck activity; review learning; recheck run and model activity; consider idle Dream. Startup still recovers interrupted work before starting the existing loop. Dream permissions, interval, limits, proposals, receipts and resume policy stay unchanged.

| Background operation | Existing guard retained |
| --- | --- |
| Conversation recap | No active admitted run |
| Project understanding | No active admitted run |
| Semantic indexing | No active admitted run and no model call |
| Learning and idle Dream | Existing run/model guards and restore-before-learning order |

The signal covers whole admitted runs, including tools and terminal persistence, not just model calls. Queued work remains distinct from admitted work. This is the same check-before-start policy as before, not a new atomic reservation. An already admitted bounded batch still drains when interactive work starts; cancellation and deadlines remain owned by the existing use cases. Poll periods, first delays, logging and exception handling are unchanged. Extracted internal `RunPassAsync` methods are the existing timer bodies, enabling deterministic tests without extra timers.

Dependency evidence: the exact Roslyn quarantine baseline shrinks from **232 to 229** edges. Removed edges are `ChatMemoryService`, `ProjectUnderstandingService` and `SemanticIndexService` to `AgentRunCoordinator`. No platform exemption or new baseline edge is added. The learning/Dream host still needs the coordinator for execution, and the current full worker still composes the runtime; this boundary does not claim runtime retirement or a fully headless knowledge-only composition.

Regression coverage:

- Worker composition returns the same coordinator for the read-only port.
- Real worker passes skip recap/store reads, semantic profile reads, project detection and learning claims while busy, then resume when idle.
- Semantic and learning passes retain their independent model-call guard.
- A pending synthetic Dream is restored before learning; the activity signal stays active, learning is not claimed, and shutdown leaves the Dream recoverable.
- Coordinator tests observe the port during two concurrent conversations, one conversation finishing while another remains active, per-conversation/two-run admission rejection, completion, failure, cancellation and shutdown. Existing durable Dream completion/replacement tests also check the signal returns idle.

`Praxis.Worker.Tests` uses disposable synthetic catalogs and fake model/backend connectors. It contacts no model service, credentials or external runtime. Its locked dependencies are existing repository test packages; the dependency inventory includes the new test project.

Transcript-dependent recaps, citation/evidence relationships, skill experience links, learning budgets and historical run data remain intact. Owner-data preservation, opaque sync-store recovery, standalone migration compatibility, Keychain acceptance and integrated security remain open. Non-synthetic use stays prohibited; the outbound MCP relay stays quarantined.
