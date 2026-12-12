# Synthetic conversation, memory and skill preservation

This is synthetic compatibility evidence for #567, based on Logos `main` `4c723bf400704890e1bddaaf06d683fc3cc581bc`. No owner catalog, originals, archive, sync store or credentials were opened. The owner-data and opaque sync-store gates remain open. No originating implementation or migration is retired by this slice.

## Supported preservation path

The production catalog stores these records in `catalog.sqlite`, schema 42. `SqliteAgentRepository` writes conversations, messages, tool-call audit, owner memories and corrections. `SqliteChatMemoryStore` maintains recaps. `SkillLibrary` and `SqliteSkillRepository` preserve reviewed Markdown revisions, parent revisions, decisions, pins, disabled names and experience links. `SqliteAgentRunJournal` preserves requests, message ranges, events and learning receipts. Relevant migrations are V22, V26, V30–V41; all V1–V42 migrations remain present.

`CatalogSnapshots` already backs up all these tables together with original objects, validates SQLite integrity and foreign keys, and restores into a new directory. The worker's existing `recovery backup`, `verify` and `restore` commands expose that path. A coordinated `RecoverySet` additionally preserves the identity registry. Neither mechanism includes the opaque sync store or Keychain secrets.

Before this slice, the bounded runtime readers were the only structured access to these records. They are unsuitable for preservation: message reads cap at 2,000, memory reads at 500, and skill history at 200. There was no versioned category export. Skills already contain portable Markdown, but the catalog had no supported complete export of their revision metadata and approvals.

## Bounded correction

Two offline worker verbs operate on an existing, verified snapshot, without opening or migrating a live catalog:

```sh
dotnet <Logos>/src/Praxis.Worker/bin/Release/net10.0/Praxis.Worker.dll recovery records-export <absolute-snapshot> <new-absolute-export> --max-bytes 20000000
dotnet <Logos>/src/Praxis.Worker/bin/Release/net10.0/Praxis.Worker.dll recovery records-verify <absolute-snapshot> <absolute-export> --max-bytes 20000000
```

The new export directory must have an existing owner-private parent. The output uses owner-private storage on Unix and Windows. Existing destinations, nested destinations, links, exposed files, unsupported formats and incompatible schemas are refused. Failed exports are not published; private `.incomplete-*` staging may remain for diagnosis. No network access or credential lookup is involved.

Format 1 contains `manifest.json`, `conversations.jsonl`, `memories.jsonl` and `skills.jsonl`. Every UTF-8, LF-terminated JSONL record has `table` and `values` fields. `values` contains every stored column, preserving nulls, integers, identifiers, timestamps, JSON strings and Markdown exactly. Consumers must retain 64-bit integers without floating-point conversion. Table and row order is deterministic for the same snapshot; no runtime list limit applies. No inferred memory kind, ownership or scope is manufactured.

- Conversations: backend metadata (no Keychain secrets), conversations, messages, tool audit, proposals, artifacts, recall receipts, runs, events, review cursors, learning attempts and historical capability-request receipts.
- Memories: owner memories including exact owner statements and name corrections, conversation recaps and assistant display identity.
- Skills: all revision states and Markdown, approval metadata, installed pins, disabled names and experience links. Bundled application-owned skill text remains versioned in Git; it is not owner catalog data.

The manifest binds the export to the source snapshot's SHA-256 and schema version, plus each category's row count, byte length and SHA-256. Before projection, export and verification copy the catalog to a fresh owner-private scratch directory and check the copied bytes against the verified snapshot digest. Projection reads only that pinned copy, so replacement or mutation of the source cannot change the rows after binding. The copy is disposed and removed on success or failure. Verification checks the files and independently regenerates each projection from the pinned snapshot. Rewriting a file and its manifest digest cannot substitute different records. Digests establish integrity relative to the snapshot, not authenticity against an attacker who can replace both artifacts.

Limits: schema 42 only; 1,000,000 rows per category; 16 MiB per serialized row; a conservative per-field character bound; explicit total export byte budget including the manifest. The snapshot is separately verified against the same byte budget. A separately budgeted temporary catalog copy is required during export/verification. SQLite interruption and managed cancellation checks apply during projection. Schema-v2+ snapshots retain their existing backup/restore support; the exporter does not upgrade old archives.

Recovery deliberately uses the existing complete snapshot, not an independent JSONL importer. Keep snapshot and export together. Source identities, revisions, original digests and evidence targets live in that snapshot. JSONL alone cannot restore original objects or activate conversations, pending approvals or skill revisions. Standalone JSONL import, human-readable conversation Markdown and per-revision `SKILL.md` convenience files remain unimplemented. This does not pass the later consolidated-memory migration gate or authorize runtime retirement.

## Reproducible synthetic evidence

```sh
dotnet test tests/Praxis.Infrastructure.Tests -c Release --filter FullyQualifiedName~RecordExportTests --logger 'console;verbosity=detailed'
```

The positive test creates records through the existing production services. It captures a synthetic original, appends four Unicode/escaped messages with tool-result citations, saves tool audit, completes a run, records learning, saves four memories (active exact owner statement, proposed preference, rejected observation and name correction), saves a recap, and creates four skill revisions (two accepted, one pending, one rejected), a disabled pin and an experience link. A post-backup memory edit must not enter the export.

The test checks format and schema, stable IDs, message order, exact content and owner statement, citations, skill-parent and run links, revision digests, counts and file hashes. It re-reads every JSONL row, parses every skill revision, restores the snapshot into a fresh disposable instance, verifies recovery through production services, then backs up and exports that instance. All three resulting record files must match the original export byte-for-byte. Pending and rejected states remain pending and rejected; the disabled skill stays disabled.

One observed run produced 12 conversation rows / 5,909 bytes, 5 memory rows / 2,714 bytes and 7 skill rows / 2,963 bytes. Synthetic original SHA-256: `66e36ea878b2b73a222203a03df7ba7de2d6709f64170edfaebcf83ba51ada72`. Revised skill SHA-256: `ea81094a70d0c7c8edf48bbdaf608487160c6e1442d3f5248c55adef24c7fe9d`. IDs, snapshot digests and export digests vary per run; exact manifests are emitted in test output.

Additional regressions preserve historical capability-request receipts without reintroducing their retired writer, assert the pre-edit memory text as well as its owner statement, and replace the source after pinning while confirming that the private copy retains the verified bytes and is cleaned up. Negative coverage includes tampering with a recomputed manifest digest, missing files, unsupported format, wrong snapshot binding, cancellation, low byte budgets, escaped output exceeding its budget, existing/nested destinations and insecure/linked export storage. A 2,001-message fixture demonstrates that export is complete beyond the runtime's 2,000-message read limit.

This establishes a synthetic preservation path, not owner-data preservation, cross-component security acceptance or permission for non-synthetic access. The Keychain gate, owner-data recovery, opaque sync-store backup and applicable replacement gates remain open.
