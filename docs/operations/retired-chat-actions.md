# Retired chat actions

Logos no longer runs terminal commands, opens browser addresses or installs software for a chat, and no longer discovers installed programs or delegates work to helper models. Interactive engineering workflows belong to Techne and workforce delegation to Agora; nothing replaces these inside Logos.

## What an older app does

An app build from before the retirement still asks for `capabilityRequests` and `capabilityDecide`. Logos answers each with the ordinary refusal `The desktop action is not supported.` There is no executor left, so an old client cannot run, approve or reject anything, and its Approvals screen shows an error for that part. Update the app.

## Existing data

Nothing is deleted or migrated. The `agent_capability_requests` table stays in the catalog, unread, with every row exactly as it was, including requests that were still pending. They are preserved in backups and recovery sets and restore as before. A request that was pending when the feature was retired is simply never decided; it cannot run later.

Historical conversations that recorded a delegation or an installation request still show that record.

## What is unchanged

Knowledge extraction, OCR, transcription, media processing, local model inference, authorized web-content intake, embeddings and retrieval, memory and proposal approvals, disclosure approvals, recovery and export.

## Not retired yet

The outbound relay that lets Claude Code and Codex chat sessions call Logos' knowledge tools stays, quarantined, until those chat workflows are retired or replaced in Techne. It is not extended.
