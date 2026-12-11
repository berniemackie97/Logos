# Praxis

Praxis is a local-first, independent Second Brain for preserving and using owner-approved knowledge. Obsidian is an optional editor and derived-knowledge destination, not Praxis's canonical store. The first product MVP is an **integrated, source-grounded, permissioned assistant**; a working Inbox/Library/Search app is its necessary foundation, not the release itself.

## Current state

**Execution focus (November 23):** stabilize existing intake, retrieval, graph, Dream and learning before expanding capabilities. See the [reproduced failures, reference standards and acceptance order](docs/delivery/hardening.md). This work does not certify universal file support or measured model improvement.

**Canonical owner-local foundation:** SQLite catalog and immutable originals with source identity/revision/receipt history; supervised watched-folder intake, bounded segmentation, FTS5/hybrid search, collections, owner corrections and verified export/backup/restore contracts. Obsidian is **not** required to ingest, explore, search or preserve knowledge.

**Integrated intelligence:** [ADR 0044](docs/decisions/0044-generic-intake-engine.md) (merged #377) provides one bounded intake engine with format readers for supported text/code, Office files, PDFs, on-device OCR, HTML/email, delimited data and bank export formats. Local triage and explicitly governed strong/strongest understanding produce evidence-linked summaries, entities, relations and typed records. The financial projection and exact query/aggregate tools were delivered by #368/#377. Scripted tests do not prove universal format support or live provider quality.

**Reusable skills:** Praxis discovers starter and owner-approved procedures from metadata and opens the relevant `SKILL.md` only when needed. Teach it in local Chat or import text for review in the Skills workspace. See [Skills in Praxis](docs/skills.md).

**Living memory and maintenance:** `/dream` inspects knowledge with the selected local, Codex or Claude Chat model and stages reviewable repairs. Durable local run receipts support bounded retrospective skill drafts and versioned improvements. Activity exposes role/model assignments, learning budgets, optional idle Dream, and persistent processor pause/drain/resume. Local recap recall and incremental embeddings keep retrieval bounded. Opt-in saved-video study adds local speech, sampled OCR and optional local vision with honest coverage and provenance. See [implementation, acceptance and limits](docs/delivery/living-brain.md).

**Agent and first-party macOS workbench:** #373–#377 deliver persisted tool-calling conversations, a private CLI relay and native Chat, Approvals, Knowledge, Collections and settings. #434/#435/#438/#450/#458/#474/#475 add Chat recovery, lifecycle controls, model/effort pinning, bounded CLI context, capability handling, local evidence recall and private recaps. #476 adds owner-reviewed text-only Skills and schema-v35 persistence. All provider/source permissions remain enforced outside prompts; full owner-provider smoke is pending #431.

**Native living knowledge:** merged #401/#402/#411 and #457/#459/#460/#465–#468/#473 introduced bounded source-backed graph reads, evidence review, dynamic region projection and selectable **Cellular Atlas**, **Knowledge Cosmos** and an initial **Living Cortex**. #455/#463 remain open for trustworthy evolving concept/classification revisions and governed source provenance; #456/#428/#388 remain open for anatomical visual quality, usability, performance, accessibility and owner-Mac acceptance. Obsidian desktop/mobile plugin extensions #22/#23 were discontinued; optional Markdown/vault exchange remains #25/#57/#171, not an MVP dependency.

## Product direction and delivery status

The [product experience](docs/product/second-brain-experience.md) defines the intended first release; [foundation and intelligent MVP delivery](docs/delivery/standalone-mvp.md) tracks the independent acceptance gates.

**Foundation #130 remains open** for mixed-source lifecycle, original recovery, denial/security, OS failure cases and broader real-device acceptance; the native development app #215 was already accepted. **Intelligent MVP #170 remains open** for evaluated cited technical answers, playable source-linked video excerpts, reconciled editable budgeting through the assistant, governed agent tasks, native evidence-graph exploration (#383/#388) and measured routing. Initial caption evidence, media-header inspection and single-source financial analysis are not substitutes for those complete workflows. URL/browser capture, speech, agent/MCP access, remote sync and production distribution remain separately gated.

**Verification status (November 15):** owner-reported local validation on a checkout labeled `main` passed 1,154 .NET and 66 native tests and built an unsigned macOS development app, without printing the local exact SHA. The `CI` workflow on merge `18fed5a` is [still queued for Linux, Windows and macOS](https://github.com/berniemackie97/Praxis/actions/runs/43774017700), while recent green workflows were Dependabot maintenance. Keep #137 open. Merged implementation, local tests, exact-head hosted CI, first-party live provider/UX acceptance and product release readiness are separate evidence gates. [Project #3](https://github.com/users/berniemackie97/projects/3) uses the versioned [repository issue plan](scripts/github/roadmap.json); custom board fields require a separate authenticated owner-side reconciliation.

## Approved deployment direction

[ADR 0041](docs/decisions/0041-hybrid-local-first-deployment.md) selects **hybrid local-first**: the first certifiable class is a macOS desktop using the existing private-pipe .NET worker; an optional owner-managed private-network host follows, and user-selected remote/cloud hosting remains a later, separately certified option. This is a product decision, **not** a claim that the current development app is release-certified or that a private-data listener exists. #41 tracks owner-local operations acceptance; parent #65 tracks broader hosted and encrypted-recovery operations.

**Local-first is not local-LLM-only.** Offline capture/search and supported local inference must work without an external model. When online, the owner can approve scoped disclosure to supported remote models and tools (including existing bounded Codex/Claude CLI verification), or later providers such as DeepSeek and Grok under independently tested integrations. Approval, source security class, routing, cost and tool permissions are separate; no silent source upload or assumption that a consumer subscription includes API credentials.

## Development

Requires the .NET 10 SDK.

```sh
dotnet restore Praxis.slnx --locked-mode
dotnet build Praxis.slnx -c Release
dotnet test Praxis.slnx -c Release
dotnet format Praxis.slnx --verify-no-changes
dotnet run --project src/Praxis.Api
```

`GET /health/live` checks only that the process responds. It does not validate readiness, databases, or external services.

### Native macOS app in Xcode

The macOS front end is a **version-controlled Xcode Application target**, not a Swift Package executable. Only the app and native tests are Swift; the canonical intake, storage, inference, knowledge processing and desktop worker remain **.NET 10**. Open `apps/macos/Praxis.xcodeproj`, select the shared **Praxis** scheme and **My Mac**, then use **Run (⌘R)** or **Test (⌘U)**.

The Xcode app target publishes the .NET worker into `Praxis.app/Contents/Resources/worker` as part of its build. A local .NET 10 SDK is required **to build**, and the framework-dependent worker requires a .NET 10 runtime **to run**. If Finder-launched Xcode cannot locate your SDK, set the user-defined target build setting `PRAXIS_DOTNET_EXECUTABLE` to its absolute path. The first-run UI separately locates the installed runtime used to execute the worker. No .NET application is rewritten in Swift.

For a command-line build of the **same Xcode app**, use `bash scripts/macos/build-desktop.sh`. To run the hosted Swift tests, including the published worker connection, use `bash scripts/macos/test-worker-session.sh` after packaging. Existing `.artifacts/Praxis.app` is intentionally not overwritten; move it aside before rebuilding. See [the Xcode workflow and acceptance guide](docs/delivery/macos-workbench.md) and [ADR 0036](docs/decisions/0036-native-macos-xcode-application.md).

### Local note archive

`NoteRecord.Create(path, markdown)` creates a stable UUID and first revision. `record.Revise(newPath, markdown)` creates the next immutable revision, keeping the original snapshot. `NoteArchive.Write(stream, records)` exports a versioned ZIP with JSON manifest and separate Markdown revision entries; `NoteArchive.Read(stream)` validates and restores the records.

`AttachmentRecord.Create(path, bytes)` creates a stable binary identity; `Rename` preserves its original bytes and ID. A `KnowledgeCollection` combines note histories, binary attachments and explicit note/attachment references. `NoteArchive.WriteCollection` and `ReadCollection` round-trip a version-two archive containing all of them, while the version-one note-only APIs remain compatible.

The [note archive contract](docs/decisions/0004-portable-note-archive.md) and [attachment contract](docs/decisions/0005-attachment-collection-archive.md) document formats, integrity checks and capacity limits. These are local interchange operations, not an Obsidian vault adapter, a live backup service or multi-device synchronization.

### Local attachment transfer

`LocalAttachmentTransferStore` can resume a bounded on-disk upload using its transfer ID, expected SHA-256 and current offset. `Commit` publishes only verified original bytes under their digest; `IsCommitted` verifies a previously published blob after an ambiguous acknowledgment. The storage root is chosen and protected by the caller. This is local **plaintext staging**, not an authenticated network service or an encrypted backup. See [ADR 0007](docs/decisions/0007-local-attachment-staging.md) for failure handling, limits and unimplemented cleanup/retention requirements.

## Project direction

1. Preserve portable canonical records and recoverable original attachments.
2. Provide authorized, versioned sync with offline edits and explicit conflict handling.
3. Deliver an independent, local-only file/folder Inbox and first-party Praxis Library/Search interface—no Obsidian required.
4. Add intentional voice dictation, browser capture, source-grounded enrichment and scoped MCP access.
5. Validate native evidence-graph interaction and source provenance (#383/#388) as part of integrated MVP; optional Markdown/vault export, multi-device sync, broader clients and operational recovery have their own independent gates.

See [architecture](docs/architecture.md), [roadmap](docs/roadmap.md), [engineering workflow](docs/engineering.md), and [tracking conventions](docs/tracking.md). GitHub [roadmap issue #1](https://github.com/berniemackie97/Praxis/issues/1) is the work-item index.

## Offline note journal

`LocalNoteJournal` is a bounded, local-only checkpoint for multiple pending Markdown edits, conflict resolution, accepted-change receipts and a durable applied cursor. It survives ordinary process restarts and verifies echoed events without losing queued content. It is not encrypted storage, a complete vault backup or an authenticated synchronization service. See [ADR 0008](docs/decisions/0008-durable-offline-note-journal.md) for the owner-controlled directory, limits, and unimplemented integration gates.

## Local catalog backup and restore

Use the [offline recovery commands](docs/delivery/macos-workbench.md#offline-catalog-recovery) to back up the Praxis catalog and preserved originals together, verify the snapshot, and restore into a new directory.

## Local vault capture and restore

`LocalVaultExchange.CaptureArchive(sourceDirectory, archivePath)` captures a local Markdown folder, binary originals and hidden files into a validated collection ZIP. `LocalVaultExchange.RestoreArchive(archivePath, newDirectory)` restores the latest Markdown files and original attachments into a **new** directory, never overwriting a vault. Links are preserved as written; their meaning and target identity are not inferred. Empty nested directories, invalid UTF-8, and symbolic links fail explicitly.

Use the local command-line tool (requires the repository's exact .NET SDK):

```sh
dotnet run --project tools/Praxis.VaultCli -- capture /path/to/vault /path/to/new-backup.zip
dotnet run --project tools/Praxis.VaultCli -- verify /path/to/new-backup.zip
dotnet run --project tools/Praxis.VaultCli -- restore /path/to/new-backup.zip /path/to/new-restored-vault
dotnet run --project tools/Praxis.VaultCli -- compare /path/to/new-backup.zip /path/to/new-restored-vault
```

Paths must point to an existing source/parent directory; archive and restore destinations must not already exist. The read-only `compare` command reports current-file byte/path mismatches and fails on any missing, extra or changed file without modifying the archive or folder. It does not verify permissions, timestamps or empty directories. The ZIP includes original content and potentially private hidden configuration files, all **unencrypted**. This CLI does not modify an existing vault.

After the first archive, use an existing snapshot as the baseline for an identity-preserving incremental update:

```sh
dotnet run --project tools/Praxis.VaultCli -- plan /path/to/vault /backups/previous.zip
dotnet run --project tools/Praxis.VaultCli -- update /path/to/vault /backups/previous.zip /backups/next.zip
```

Unchanged records keep their IDs, changed Markdown appends history, updated binary attachments preserve attachment IDs, and existing explicit references remain attached to those IDs. **Missing prior files stop the update** rather than being silently discarded. Renames require an explicit JSON file passed as `--renames /path/to/mapping.json`; both input and output archives must live outside the vault. See [ADR 0010](docs/decisions/0010-incremental-vault-reconciliation.md) for the mapping format, rules and unresolved semantic-link/deletion limitations.

Before wiring Markdown embeds into stored identity references, inspect a captured or updated collection archive:

```sh
dotnet run --project tools/Praxis.VaultCli -- links /backups/next.zip
```

The read-only link audit resolves the supported local Markdown image and Obsidian embedded wikilink forms to attachment IDs. It reports missing, escaping and ambiguous targets with a nonzero exit code, without modifying the archive or source vault. This is **not** a complete Markdown/Obsidian parser: reference-definition links, advanced nested Markdown syntax, aliases, editor metadata and automatic link repair are not supported. The standalone `links` command stays read-only. Tracked capture and update optionally persist these **vault-derived** pairs separately from manually asserted references, using the backward-compatible [version-three collection archive](docs/decisions/0012-vault-reference-provenance.md). The scanner is intentionally incomplete: a successful audit is not proof that all Obsidian references resolve. See [ADR 0011](docs/decisions/0011-vault-attachment-link-audit.md).

To begin tracking supported embeds, capture with `--track-links`, or opt into tracking while updating an existing version-two archive. Once enabled, every subsequent update re-evaluates tracked references without repeating the option:

```sh
dotnet run --project tools/Praxis.VaultCli -- capture /path/to/vault /backups/first.zip --track-links
dotnet run --project tools/Praxis.VaultCli -- plan /path/to/vault /backups/first.zip
dotnet run --project tools/Praxis.VaultCli -- update /path/to/vault /backups/first.zip /backups/next.zip
```

Unresolved or ambiguous supported embeds block publication. Disappearing tracked links are listed by exact note/attachment IDs in a read-only `plan`, while explicit stored references remain untouched. To approve a removal, create a UTF-8 JSON file outside the vault containing an array of `{"noteId":"<uuid>","attachmentId":"<uuid>"}` pairs copied from the plan, then run `update ... --approve-unlinks /path/to/approved.json`. The approval must match the complete set of removed pairs; extra, duplicate or stale approvals fail without publishing. Paths and Markdown text are never rewritten. The scanner recognizes only the subset documented in [ADR 0011](docs/decisions/0011-vault-attachment-link-audit.md).

See [ADR 0009](docs/decisions/0009-local-vault-capture-restore.md) for size limits, and filesystem failure boundaries.

## Retired Obsidian desktop adapter

The historical Obsidian desktop plugin and CLI bridge were retired from this repository on 2026-12-11 as part of the Wave B legacy retirement. Full Obsidian desktop/mobile plugin parity is **not planned** (#22/#23), and real desktop event and device validation was never completed. The design history remains in [ADR 0013](docs/decisions/0013-obsidian-desktop-local-adapter.md), [ADR 0014](docs/decisions/0014-obsidian-package-and-lifecycle.md) and [ADR 0015](docs/decisions/0015-obsidian-local-trial.md), and the source remains in Git history. Portable Markdown/vault import and export through `Praxis.VaultCli` remain supported; no Obsidian plugin is an MVP dependency. If you used the plugin, see [what remains on your machine and how to recover it](docs/operations/retired-obsidian-adapter.md).

## Release verification

The repository uses an exact .NET SDK and locked NuGet package graph. GitHub Actions is configured for Linux, macOS and Windows backend verification; the Linux workflow also checks API liveness and the [dependency inventory](docs/dependencies/README.md). **Current workflows are queued without eligible runners (#137), not verified green.** See [release verification](docs/release-verification.md) for commands, evidence and release limitations.

## Owner-authored organization

First-use collections are persisted in the same source catalog (schema v6) and remain distinct from watched folder paths and machine-generated proposals. See the [macOS workbench verification guide](docs/delivery/macos-workbench.md) and [collection storage decision](docs/decisions/0023-owner-authored-collections.md). This implementation must pass migration, original-preservation and actual GUI tests before it is considered ready for use.

## Direct thoughts and paste capture

Merged #148 implements first-party Quick note capture (#113) through the existing authorized Inbox/original/indexing path. It writes an explicitly authored Markdown note with an idempotent receipt; intentional paste is not a background clipboard watcher, and a pasted URL is not automatically fetched. #113 remains open for actual keyboard, failure, duplicate/restart and native-app acceptance.

## Reviewable enrichment (development)

The heading-only schema-v7 proposal lifecycle (#165) is a historical foundation. Merged #205–#212 add loopback Ollama, versioned quoted topic/entity/relation proposals, cross-source entity identities, owner correction, flagged-evidence withholding and approved redactable stronger-model CLI verification. These remain **unverified inferred knowledge** until separately reviewed or corroborated; a quote is not proof of truth. #115/#116/#31 remain open for quality, revocation and current-app acceptance. No external agent or model acquires new rights from imported text.

## Exporting preserved originals (L0 development)

Merged #167/#192 implement owner-selected, integrity-verified **Export original…** for the active source version, independent of the watched input file. Output is staged and published without overwriting an existing destination, and source revocation invalidates access. The path does not authorize remote/agent reads or replace coherent catalog backup. #166 remains open for current native Save dialog, physical/symlinked destinations and race/security acceptance.

## Observed file moves (development)

Merged #169 preserves stable source identity for verified observed file renames inside the approved Inbox, and #213 canonicalizes alternate path spellings. Copies or unobserved moves are not guessed to be the same source; prior locators remain traceable. Physical watch notifications, unplug/reattach, missed events, restart and security acceptance are still open under #105/#130.

### Multidomain MVP direction

Praxis aims to answer questions and carry out authorized tasks across multiple domains. Creating a budget is one example of a future assistant request using permitted Second Brain sources and, where needed, scoped MCP tools. The current workbench supports digest-bound caption search and media-header inspection. Integrated assistant tasks and in-chat playback are tracked under [#170](https://github.com/berniemackie97/Praxis/issues/170) and [#177](https://github.com/berniemackie97/Praxis/issues/177).
