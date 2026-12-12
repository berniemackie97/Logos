# B4 finance narrowing

Scope: #571, source baseline Logos `4c723bf400704890e1bddaaf06d683fc3cc581bc`. This slice removes one independently packaged budget-drafting recipe from automatic bundled-skill discovery. Its exact text remains in `docs/history/skills/budget-review/SKILL.md` and repository history. No catalog row or migration changes.

The consumer audit found no dedicated finance view in `apps/macos`, bank connector, payment executor, budget store or finance scheduler. There is no standalone finance application to delete. The only bundled product behavior beyond financial knowledge review was `budget-review`, which offered budget drafting and projections. `BundledSkills.Load` discovers embedded Markdown resources; no production code or test invokes that skill name directly. Removing its embedded resource does not remove a service, action, tool or scheduled workflow. General assistance and budget planning belong to Techne and execution consumers.

Retained consumers and implementations:

| Capability | Implementation and consumers | Disposition |
| --- | --- | --- |
| Ingestion | `Application/Finance` readers and transaction profile; `CatalogProcessing` intake handlers | Retain typed OFX/QIF/delimited/PDF parsing, verification and disclosure controls. |
| Canonical ledger | `SqliteFinancialLedgerRepository`, generic intake records and finance tables from V21 onward | Retain data, source/revision digests, annotations, deterministic reconciliation and exact arithmetic. |
| Retrieval | `FinancialLedger`, four read-only `FinanceActions`, Accounts/Transactions/FinancialDocuments datasets, knowledge timeline and intake-status tools | Retain active knowledge workflows. These neither draft budgets nor move money. |
| Recovery | `CatalogSnapshots` / `RecoverySet`, originals and all historical migrations | Retain unchanged. |
| Owner skills | `SkillLibrary` and `SqliteSkillRepository` | Retain owner-imported/learned revisions, decisions, pins and disabled names, including an owner skill named `budget-review`. |

`RetiringBundledBudgetDraftingPreservesFinancialKnowledgeAndOwnerSkillsAcrossRecovery` ingests an exclusively synthetic OFX source through the production intake pipeline with scripted model responses. It snapshots and restores a fresh disposable catalog, checks exact serialized transactions, accounts, documents and grouped totals, verifies source/revision evidence and original bytes, and confirms an accepted but disabled owner skill remains accepted and disabled. Existing finance parsing, disclosure and query tests remain applicable.

No active ledger or intake workflow was removed. Further removal of finance actions, datasets or processing would require replacement evidence or an owner decision, so those consumers stay. This slice does not close #571's separate historical training-issue triage. No owner data, credentials or non-synthetic integration were accessed.
