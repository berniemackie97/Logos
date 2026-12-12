# Grant-review command capture isolation

Investigation of #592, hosted Linux run 48913100118, reviewed head `8ed55e3a6b659a4da8cdbdc04c73d470fbbfabad`.

The hosted failure was JSON parsing at the first byte (`'i'`), after the test discarded the command status and stderr. Those discarded values cannot be recovered from that run. The memory-store changes do not alter IntegrationCommands, grant confirmation validation or grant persistence.

A controlled reproduction used a real WebApplicationFactory health host and its asynchronous Microsoft console logger while the same process redirected Console.Out for a synthetic grant review. The command returned 0, the captured stream started with `info:`, and parsing failed at the same first byte. The diagnostic emitted only these classifications, never the captured confirmation or other command contents. This identifies a pre-existing test-fixture concurrency defect: `[Collection("Console")]` serialized capture tests with each other, but did not prevent other collections' health-host logging from overlapping. GrantReviewTests' capture implementation predates #592 (introduced before this separation in d9fada34 / #585).

The correction defines the Console collection as nonparallel with other collections. It does not disable parallel execution among the other test collections or change production logging, authorization, clocks, storage, confirmation lifetime or single-use checks. No independent production correction was necessary.

Every review now checks status before parsing and preserves stderr for classified diagnostics. Failure messages report exit status, output/error classifications, lengths and JSON position. Raw streams and arguments are omitted because successful command output can contain confirmation, pairing and renewal secrets. Two regression cases check that neither success-status malformed output nor failure-status output exposes a synthetic credential sentinel in diagnostics.

The original source/title binding, wrong lifetime, single use, grant-count binding and expiry assertions remain. Synthetic fixtures only. The owner-data, Keychain and integrated security gates remain open.
