# Recovering state from the retired Obsidian adapter

The Obsidian desktop plugin and CLI bridge were removed from this repository on 2026-12-11. Removing the source does not change any machine: nothing here uninstalls a plugin or deletes archives, and `Praxis.VaultCli` keeps the same commands and archive format. An installed copy of the plugin is self-contained and still calls whichever published CLI it was configured with, but it is no longer built, tested or fixed.

## What may exist on your machine

| Location | Content |
| --- | --- |
| `<vault>/<config folder>/plugins/praxis-vault/` | The installed plugin; `data.json` holds the archive, CLI and `dotnet` paths |
| `<archive folder>/praxis-<timestamp>-<id>.zip` | Archives. Each is complete and readable without the plugin |
| `<archive folder>/.praxis-vault-session.json` | `current` (latest adopted archive) and `renames` (moves recorded since then) |
| `<archive folder>/.praxis-vault-session.lock` | Present while an operation runs, or left behind by a crash |

Without the session file, renames recorded since the last archive would have to be reconstructed by hand. Keep it.

## Continue with the CLI

Disable the plugin first so it cannot write while you work, and copy the archive folder somewhere safe. Then extract the recorded renames and use `current` as the baseline:

```sh
ARCHIVES=/absolute/path/to/archive-folder
python3 -c 'import json,sys; s=json.load(open(sys.argv[1])); json.dump(s["renames"], open(sys.argv[2], "w")); print(s["current"])' \
  "$ARCHIVES/.praxis-vault-session.json" "$ARCHIVES/pending-renames.json"

dotnet run --project tools/Praxis.VaultCli -- plan /path/to/vault "$ARCHIVES/<current>" --renames "$ARCHIVES/pending-renames.json"
dotnet run --project tools/Praxis.VaultCli -- update /path/to/vault "$ARCHIVES/<current>" "$ARCHIVES/<new>.zip" --renames "$ARCHIVES/pending-renames.json"
dotnet run --project tools/Praxis.VaultCli -- verify "$ARCHIVES/<new>.zip"
```

`<current>` is the name the first command prints. If it prints `None`, no archive was ever adopted: use `capture <vault> <new>.zip --track-links` instead. `plan` is read-only. If it reports a missing file, a move happened that the plugin did not see; add it to the rename file. The session file and earlier archives are not modified.

This path was exercised on a disposable vault on 2026-12-11 with a folder move and a file rename left pending by the adapter's own session code.

## Rebuild the plugin

The last revision containing it is `aa388407`:

```sh
git archive aa388407 integrations/obsidian | tar -x -C /path/to/empty-directory
node /path/to/empty-directory/integrations/obsidian/scripts/package.js /path/to/new/praxis-vault
```
