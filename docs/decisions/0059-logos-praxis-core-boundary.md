# ADR 0059: Logos is the knowledge, memory and learning subsystem of Praxis Core

**Status:** Accepted by the owner (December 11, 2026). Implementation is gated on review of the rebaseline PR and on the Wave A preservation gates. No code, data or deployment change is authorized by this record alone. Responsibility boundaries are accepted; concrete shared-infrastructure designs (transport, identity, provider management, execution) are **not** decided here and remain under investigation in Praxis #3 and Techne #2. The detailed evidence and plans are in the [rebaseline audit](../architecture/rebaseline.md).

## Context

Logos was designed as the entire Praxis AI platform: a local knowledge application with its own chat, agent runtime, model management, CLI relays, native workbench, skills, learning, media, finance and workforce-adjacent workflows. Praxis has since been renamed and re-architected: Techne is the primary user experience, Agora is workforce and organizational operations, and Praxis Core composes shared infrastructure. Logos is a constituent subsystem.

The existing repository contains substantial, verified knowledge infrastructure (immutable originals, stable source identity and revisions, bounded intake, FTS5 and semantic retrieval, reviewable enrichment, a source-linked entity/relation graph, verification, reconsolidation, policy enforcement, recovery and an owner-local security model) as well as a competing assistant platform built on top of it.

## Decision

1. **Logos owns five capability areas:** Knowledge, Memory, Learning, Skills and Access. These are responsibilities, not five services or projects.
2. **Logos is the canonical authority** for ingested sources, immutable originals, source revisions and provenance, derived knowledge and evidence, durable memory, learned procedures and skills, and the contracts through which other Praxis components read or contribute them.
3. **Logos does not own** general chat or conversation UI, agent orchestration or subagents, model/provider discovery and configuration, CLI agent relays, MCP client hosting, capability/package installation, system or computer-use actions, voice interaction, workforce management, general scheduling, or general action approvals. Those belong to Techne, Agora, shared Praxis infrastructure or external runtimes.
4. **Techne provides the user experience and Logos is ultimately headless.** Logos exposes knowledge, memory, learning, skill and intake contracts for Techne; Logos does not maintain a competing product UI, and its native workbench will be removed rather than ported. A transitional diagnostics surface is acceptable, not a second workbench.
5. **Retain the existing technology where it is appropriate:** the .NET 10 layered modular monolith (ADR 0039), SQLite catalog, content-addressed original store and `Praxis.Notes`. Do not rewrite in Python or TypeScript to resemble Hermes, Techne or Agora.
6. **One canonical store per kind of data.** Logos keeps the catalog and originals. Agora's operational wiki, external memory connectors and skills catalog must not become a second canonical knowledge or memory authority; they are scoped to Agora operations or adapted to Logos contracts.
7. **Enforce authorization at the data boundary.** Praxis supplies caller identity, spaces and grants; Logos enforces per-operation capabilities and per-source/per-memory scope on every read, count, snippet, cache and original. Deny by default. Imported content never grants authority.
8. **Memory is typed and governed, not a flat fact list.** Every memory has a kind, scope, provenance, evidence status, timestamps, lifecycle and access scope. Model output is a proposal until reviewed or verified. The owner controls correction and forgetting.
9. **Learning is reviewable and reversible.** No automatic model-weight training and no silent conversion of observations into canonical facts. Skills and memory revisions require provenance, owner review and rollback.
10. **Selectively adopt Hermes design patterns, not its architecture.** Adopt frozen memory snapshots, staged and pinned approvals, content-addressed skill ledger/rollback, no-LLM bounded session recall and default-off curation. Explicitly reject its fail-open approval fallback (`tools/memory_tool.py:87-90`). Preserve MIT attribution.
11. **Preserve before reducing.** No live data migration, table drop, source deletion or repository history rewrite before a verified coordinated backup and a demonstrated fresh-root restore. Retired data remains exported and inert until a later owner-approved cleanup.
12. **Synchronization is split.** Praxis owns device identity, authentication, connection management and synchronization transport. Logos owns the knowledge-specific synchronization contract: stable identities, revisions, tombstones, conflict semantics, cursors, receipts and data integrity. This is a responsibility boundary, not a decision on the transport or identity implementation. The shared transport is not implemented prematurely, and existing security enforcement is not removed.
13. **Finance is a bounded knowledge domain, not a product.** Retain useful financial ingestion, structured records, provenance and query. Retire independent finance experiences and unrelated financial workflow orchestration.
14. **Agora consumes Logos knowledge.** Agora owns operational execution, organization, employees, assignments and execution evidence. Its wiki, memory connectors and skills catalog must not become competing canonical stores; coordinate migration boundaries with Agora and the root Praxis repository.
15. **Techne conversations may feed Logos under governance.** Techne owns interactive conversations and their lifecycle. Logos supports authorized, scoped ingestion of conversation-derived preferences, decisions, observations, experiences and learned knowledge, with provenance, deduplication, retention, correction, deletion, relevance and consolidation. It does not indiscriminately ingest conversations, secrets or sensitive tool output.
16. **Subtraction precedes expansion.** Architectural subtraction and separation of retained knowledge responsibilities from the obsolete assistant platform come before substantial memory, learning, skills or Dream expansion. Where removal depends on replacement functionality not yet accepted in Techne or Praxis, the existing implementation is preserved and quarantined rather than deleted, and no new architecture is introduced merely to relocate complexity.

## Consequences

- The knowledge foundation remains and is strengthened; the assistant platform is extracted or retired in reviewable slices, with subtraction and separation before consolidation.
- Techne and Agora gain clear consumers; Logos stops duplicating their runtime, UI, provider and workforce responsibilities.
- Shared identity, provider management, synchronization transport and execution infrastructure are coordinated through Praxis; this record does not select their designs.
- The Logos test suite shrinks with removed code but the retained knowledge, security, migration and recovery coverage remains a release gate.
- Cross-repository work increases in the short term (Techne UI, shared providers, Agora wiki/skills reconciliation), but authority becomes unambiguous.
- Open issues, roadmap files and project fields must be reconciled with owner approval; no issue is auto-closed.

## Rejected alternatives

- **Keep Logos as a full assistant platform.** Rejected: duplicates Techne and Agora, violates the Praxis composition and multiplies security and maintenance surface.
- **Rewrite Logos to mirror Hermes.** Rejected: discards a working .NET/SQLite foundation and its provenance/security model; Hermes uses plain-text memory with a fail-open approval path.
- **Merge Logos, Agora and Techne into one backend.** Rejected: each has different data, runtime and trust needs; composition over merger.
- **Keep a second knowledge store in Agora.** Rejected: two authorities for the same records.
- **Delete the old chat/model/UI code and tables immediately.** Rejected: violates data preservation and old-backup restore requirements.
- **Add a vector database, graph database or message bus.** Rejected: no measured requirement; SQLite, FTS5 and exact vectors are sufficient until benchmarks say otherwise.

## Follow-up

The ordered slices, acceptance evidence and owner decisions are in [§12–§14 of the rebaseline audit](../architecture/rebaseline.md).
