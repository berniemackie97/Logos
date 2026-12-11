# Wave A evidence: preservation and recovery rehearsal

**Status:** Evidence record for slice A1 of the [rebaseline](rebaseline.md). Isolated synthetic data only; no live owner data was read, copied, migrated or modified.

**Revision:** Logos `b435c8fa099c` on `main`, clean working tree except the rebaseline documents.

**Environment:** macOS (darwin), .NET SDK `10.0.403` (the exact SDK in `global.json`), Release configuration.

## Gate status

| Gate | Status |
| --- | --- |
| Synthetic coordinated recovery, portable archive round-trip and baseline tests | **Complete in this rehearsal** |
| Owner-data preservation (actual catalog, originals, identity registry, archives) | **Outstanding** — requires the owner's configured paths, an approved destination and owner participation |
| Opaque sync-store backup (outside the coordinated `RecoverySet`) | **Outstanding** |
| Conversation, memory and skill export compatibility before retirement | **Outstanding** — no export contract is implemented or demonstrated |

This document is evidence for the first row only. It does not satisfy the owner-data, sync-store or export gates.

## Commands and results

| Step | Command | Result |
| --- | --- | --- |
| Restore | `dotnet restore Praxis.slnx --locked-mode` | Pass |
| Build | `dotnet build Praxis.slnx -c Release --no-restore` | **Pass: 0 warnings, 0 errors** (15.7 s) |
| Baseline tests | `dotnet test Praxis.slnx -c Release --no-build --no-restore` | **Pass: 1,335 executed cases, 0 failed, 0 skipped** |
| Format | `dotnet format Praxis.slnx --no-restore --verify-no-changes` | **Pre-existing failure:** `tests/Praxis.Infrastructure.Tests/Intake/IntakeHealthTests.cs(1,1): error IMPORTS: Fix imports ordering.` Not caused by this change; left untouched to keep the PR focused. |
| Coordinated recovery rehearsal | `Praxis.RecoveryCheck --set-create <private-scratch>` then `--set-verify <workspace>` | **Pass:** "Independent coordinated recovery verification passed." |
| Portable export round-trip | `Praxis.VaultCli capture --track-links`, `verify`, `restore`, `compare` | **Pass:** 2 notes, 2 attachments, 1 tracked link; restore matched 4 files with 0 differences |
| Incremental export compatibility | `Praxis.VaultCli plan`, `update`, `restore`, `compare` | **Pass:** 1 added note; 3 notes, 2 attachments, 1 tracked link; restore matched 5 files with 0 differences |
| Migration/recovery safeguards | `dotnet test ... --filter "FullyQualifiedName~Catalog\|FullyQualifiedName~Recovery"` | **Pass: 77 tests** |

## Baseline test breakdown

| Test project | Passed |
| --- | --- |
| `Praxis.Infrastructure.Tests` | 981 |
| `Praxis.Notes.Tests` | 252 |
| `Praxis.Domain.Tests` | 64 |
| `Praxis.SyncHost.Tests` | 18 |
| `Praxis.Api.Tests` | 12 |
| `Praxis.Architecture.Tests` | 8 |
| **Total** | **1,335** |

These are executed cases; the source contains 1,046 `[Fact]`/`[Theory]` declarations, with theory rows accounting for the difference. The README's older figures (1,154 .NET, 66 native) are stale; the native suite is not run in this rehearsal and currently has 82 `@Test` cases.

## Recovery rehearsal detail

`Praxis.RecoveryCheck --set-create` builds an isolated catalog and security registry, captures an original, enrolls a device and space, grants a member read access, publishes a space key, takes a coordinated `RecoverySet` backup, then mutates both the catalog (a second source revision) and the registry (revokes the member grant) before restoring into a fresh destination. It verifies that the restored set equals the backup report, that the independently held recovery factors unlock the restored key epoch, and that an incorrect recovery secret fails. It then exercises and reports these failure boundaries:

- Incorrect recovery secret
- Insufficient budget
- Active catalog lease
- Existing restore destination
- Cancellation
- Exposed backup permissions
- Missing security registry
- Truncated registry

The workspace is a disposable private directory outside the repository. It contains synthetic data and no live keys, credentials or owner content; it is not committed.

## Migration safeguards observed

The focused catalog/recovery tests include, among others:

- `LegacyVersionOneCatalogUpgradesAndPreservesExistingHistory`
- `LegacyCatalogSchemaIsPreservedInBackupAndUpgradedOnlyDuringRestore`
- `OfflineBackupPreservesTheOriginalSchemaAndRestoresIntoTheCurrentSchema`
- `PriorSchemaReceiptsUpgradeWithoutManufacturingAuthorization`
- `OpenWalCatalogRestoresExactHistoryAndHistoricalReceipts`
- `PendingRequestsRemainInertAfterRestore`
- `VersionThirtyChatMigrationPinsExistingModelAndEffort`
- `VersionThirtyFourChatMemoryUpgradesToSkillsWithoutLosingExistingData`
- `SnapshotDestinationsRejectAliasedPathsInsideTheSource`
- `SnapshotExcludesUncommittedPublishedObjects`
- `CorruptObjectAndTruncatedDatabasePreventRestore`
- `DamagedIncompleteOrUnexpectedComponentCannotProduceRestoredSet`

This is evidence that the current restore path upgrades old snapshots without manufacturing authorization or losing history. Future schema slices must keep this suite green and must not remove migrations `Catalog.V1.sql`–`V42.sql`.

## Known limitations

- The rehearsal used synthetic isolated data, not the owner's live catalog, identity registry, sync store or archives. A real owner-data recovery rehearsal still requires the owner's configured paths and an approved destination.
- The opaque sync store is **not** part of the coordinated `RecoverySet` (ADR 0042); it needs a separate verified backup.
- Physical removable-media, >2 GiB, disk-full, unplug/reconnect and power-loss acceptance (#128) were not performed.
- The native SwiftUI tests and owner-Mac app workflows were not run; the app is a retirement candidate.
- Hosted CI is restricted (#137); these results are local.
- `dotnet format --verify-no-changes` fails on a pre-existing import-order issue in `IntakeHealthTests.cs`. It should be fixed in its own small change, not folded into the rebaseline.

## Gate conclusion

The preservation baseline is established: the solution builds cleanly, 1,335 tests pass, coordinated catalog-plus-identity recovery restores and verifies into a fresh root with failure boundaries, portable archives round-trip including an incremental update, and legacy-schema restore tests pass. No production functionality was removed and no owner data was touched.
