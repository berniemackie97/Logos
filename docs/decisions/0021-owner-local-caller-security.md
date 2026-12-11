# ADR 0021: Owner-local caller and integration security

**Status:** Owner-approved local caller policy, merged in PR #139 / closed #129. **Local caller controls and cross-platform/GUI denial tests remain separately gated** by #107/#112/#117/#215 and actual CI (#137). This ADR does not authorize enabling an integration or remotely reachable private-data service.

**Amendment 1 (2026-12-11):** adds a `component` grant for first-party Praxis components. See [Amendment 1](#amendment-1-component-grants-for-praxis-components). Where it differs from the text below, the amendment applies to `component` grants only; the rest of this ADR is unchanged.

## Scope and evidence

Praxis's first-party application will serve one logged-in OS owner using owner-private local data. At the audited baseline, `src/Praxis.Api/Program.cs` registers only `/health/live`; it has no private-data route, authentication middleware, paired integration, IPC endpoint or user interface. `Praxis.Storage` offers an explicitly called plaintext local catalog with immutable originals and processing results; its caller-supplied paths, source IDs and idempotency keys **are not identities or authorization grants**. Therefore existing tests can establish that the current API has no private routes, not that future identity, network or OS isolation is implemented.

The selected design avoids creating an HTTP authority for the first-party UI merely to support later extensions or agents. Security work on future interfaces must not silently change this default. Remote hosting/placement, user sharing and confidentiality classes are approved **product requirements** in completed #50 and [ADR 0003](0003-processing-trust-boundaries.md); their actual remote identity, key custody, authorized processing, implementation and recovery remain gated by #13/#15/#19/#40/#41. Owner-local scopes do not automatically become remote user scopes.

## Approved product decisions (binding)

1. **Hybrid application:** first-party UI calls trusted application services **in-process** or through protected OS IPC; optional external integrations use a separate authenticated **loopback-only** interface. External callers never inherit the UI's authority.
2. **No browser access initially:** ordinary websites, browser extensions, embedded web content, CORS, cookies and privileged browser bridges are not routes into private APIs. The listener for external source operations remains disabled until separately authorized.
3. **Future extension capture-only:** explicitly paired per installation. May submit authorized new captures, not list/search/retrieve/modify/delete, manage grants or access other browser profiles. Page JavaScript never receives credentials.
4. **Future MCP read-only:** independently authorized per agent, source-scoped search/list/retrieve only. No capture, write or deletion tools. MCP transport, SDK compatibility and authorization standards remain owned by #117.
5. **Renewable limited credentials:** per integration, short-lived (15 minutes as the initial access-token ceiling), individually scoped, renewable, rotated and immediately revocable. No indefinite access credentials, secrets in URLs or logs, or cross-integration escalation.
6. **Per-OS-user isolation:** a separate private process and store per logged-in user. Never use loopback, an advisory lock or ownership of a request key as evidence of user identity. No household or multi-account sharing.

## First-party execution and OS trust

**First-party trust intent:** no first-party private-data HTTP authority. The initial plan proposed one in-process OS-user application host, but the implemented native macOS UI is SwiftUI and launches a **separate .NET worker via inherited pipes** (ADR 0036, #215). This makes the protected child-process boundary the actual architecture to validate, not an assumption that SwiftUI can call C# in-process. The app/worker must remain bound to the selected logged-in OS user and explicitly approved data root; verify worker executable/path integrity, inherited pipe ownership/lifetime, child execution rights, lack of an exposed private listener, and impersonation/failure scenarios in #215/#107 before claiming the local IPC security contract complete. Inherited pipes limit ordinary unrelated access but are not a cryptographic guarantee against same-user malware. This does **not** authorize a privileged bridge to ordinary websites, extensions or another OS-user session.

**Protected IPC, only if later needed:** on macOS/Linux, place Unix-domain sockets under a verified owner-only directory (`0700`) and independently validate peer identity/permissions; on Windows, use a named pipe with an explicit current-user SID ACL and verified peer identity. Resolve the per-OS peer-check API and exercise real process impersonation tests before shipping, rather than assuming socket-path permissions or a file lock alone authenticate the peer. A service in a different OS session is not a trusted UI process. A shared service account or privileged system daemon is not part of the initial release.

**Storage:** local catalog, originals, derivatives, grants, discovery metadata and backups must use an owner-private root. POSIX `0700` directories/`0600` files and absence of symlink traversal are necessary checks, not complete protection from same-user malware. On Windows, verify the effective ACL excludes other ordinary users rather than accepting inherited broad access. On removable/unsupported filesystems, refuse sensitive runtime and credential placement if ownership/security semantics cannot be verified; do not silently weaken checks. Validate parents, link/reparse traversal and changes after verification where applicable. macOS APFS, Windows NTFS and Linux owner-private roots require negative tests with separate OS accounts; filesystem-specific behavior remains unverified in the present spike. Do not place pairing secrets on an unverified external volume.

## Separately enabled owner-local HTTP interface

**Initial state:** no source-bearing routes or integration credentials; `/health/live` remains content-free. The present generic web host can be configured via host settings, so no claim is made that its existing liveness-only listener rejects all nonloopback configurations. Before #107 adds any private endpoint, it must enforce the following:

- Bind **only** the literal IPv4 loopback address `127.0.0.1` with a selected port. With Kestrel, `Listen(IPAddress.Loopback, 0)` supports an OS-assigned port; **`ListenLocalhost(0)` does not**. Explicit IPv6 `::1` support needs its own validated binding; no wildcard, LAN, reverse-proxy, named-host or fallback binding. Ignore/reject `ASPNETCORE_URLS`, `--urls` and other configuration capable of broadening the sensitive listener. Fail startup if binding or address inspection fails. Separate liveness-only configuration must not be reused to bypass this check.
- Discover the assigned port via an atomically published, owner-private file with strict permission, lifetime and process validation. The file locates a service; it is **not** a bearer credential or permission grant. Remove stale discovery records and prove an unrelated process cannot impersonate an authorized service without the independently verified caller credential.
- On **every** request, before route execution, reject a `Host` other than the exact configured numeric loopback host and actual port. Reject proxy/forwarded-host shortcuts and DNS-rebinding aliases. Host validation is independent of socket binding: Kestrel does not generally enforce arbitrary request Host headers.
- Deny `Origin`-bearing requests in the initial external policy, including `OPTIONS` preflight. No wildcard CORS, cookies, cross-site bearer bootstrap, CSRF-exempt state-changing routes or automatic redirect to a credential exchange. Absence of `Origin` does **not** authenticate a CLI/local process. Future extension origins require a separately reviewed #112 policy and paired identity; ordinary web origins remain denied.
- Authenticate all source-bearing operations using explicitly issued integration credentials; then authorize the operation and **every returned source** against a source-scoped grant, including counts, snippets, search results, caches and originals. Deny-by-default before parsing any private payload. Each route must require a precise capability; possession of a valid token never implies another operation or source scope.
- Do not expose a private route when credential verification, store protection, audit recording or resource limits cannot be enforced. No unauthenticated local diagnostic endpoints may return private state.

The present route catalog contains only `/health/live` (registered through ASP.NET Core `MapHealthChecks`), with no private source operations; the current mapping is not an authorization mechanism. Future route names in the test plan are **fixtures**, not published endpoints.

## Credential and grant lifecycle (future integration contract)

**First-party UI:** no HTTP token bootstrap or refresh grant. Trusted in-process calls use current OS-session ownership and application-level confirmation for destructive operations.

**External grant model:** grant ID, independent integration/install ID, kind (`extension` or `mcp`), allowed operation set, explicit source-ID allowlist (or a separately approved capture-only destination), issued/expiry/revoked timestamps and credential-family/version. Grants are not inferred from source paths, identical digests, browser tabs, MCP prompts or caller-provided metadata. The authoritative grant registry is owner-private and consulted on every protected operation.

**Access credential:** opaque CSPRNG token with at least 256 bits of entropy, audience-bound to one local Praxis runtime and one integration grant. Its 15-minute maximum lifetime is checked against server time, along with token version, source grants and immediate server-side revocation. Persist only a cryptographic token verifier, not reusable plaintext, in the owner-private grant registry; compare verifiers using a timing-safe operation. The exact issuance transport and wire format must be reviewed against #107/#112/#117 interoperability before implementation. Rotated/revoked access tokens are rejected even before natural expiry.

**Renewable pairing authorization:** a distinct high-entropy, per-installation secret stored in the OS-protected credential facility (macOS Keychain, Windows per-user credential protection, or an appropriately secured Linux secret service); the registry stores a nonreversible verifier. The owner explicitly pairs and approves capabilities using the first-party UI. A successful renewal atomically rotates the refresh secret and invalidates its predecessor. A replayed, already consumed renewal secret revokes that credential family and requires fresh owner pairing. Do not store renewal secrets in ordinary local files, browser page storage or logs. If a needed secure store/permission boundary cannot be validated, **disable the integration** rather than fall back to plaintext secrets. Extension storage and host-assisted renewal feasibility are separate #112 acceptance requirements, not assumed available here.

**Bearer limitation:** a stolen unexpired bearer credential may still be replayed **within its own scope** until revoked or expired. Short TTL, audience isolation, host/origin validation, renewal replay detection, idempotent captures and explicit revocation narrow this window; they are not a same-user-malware sandbox. No custom cryptographic algorithm, home-grown OAuth replacement or indefinite refresh token is approved. For HTTP-based MCP, #117 must conform to the applicable MCP authorization standard and select a compatible server rather than copying this provisional opaque-token exchange into an incompatible protocol.

## Permission matrix

| Operation | First-party trusted UI | Future paired extension | Future authorized MCP agent | Ordinary website |
| --- | --- | --- | --- | --- |
| Search/list library | Permitted | Denied | Source-scoped read-only | Denied |
| Retrieve original/derived text | Permitted | Denied | Source-scoped read-only | Denied |
| Submit a new source | Permitted after owner selection | Capture-only grant | Denied | Denied |
| Modify/delete source or derived data | Application confirmation and policies | Denied | Denied | Denied |
| Pair, rotate or revoke integrations | Owner UI only | Denied | Denied | Denied |
| Use a remotely reachable service | Not approved | Not approved | Not approved | Not approved |

Neither an extension nor an MCP endpoint is enabled by this ADR. An extension must not be allowed to read back newly submitted private content merely because the capture succeeded. Future multi-user authorization is determined by independent **security-space/source grants**, not the existing many-to-many owner-authored organizational `source_collections` memberships (ADRs 0003/0023). A collection view never delegates permission to an integration, another household member or a remote agent.

## Errors, quotas, and audit contract

Security checks occur before any private lookup or mutation. Host or forbidden Origin: `403` with generic body; missing/malformed/expired/revoked credential: `401` with a generic error; valid credential lacking operation scope: `403`; unknown **or unauthorized** source ID: identical `404` responses to avoid existence disclosure. No redirect, stack trace, token echo, user ID, source path or debug details on denial. Future HTTP MCP challenges must additionally satisfy its standards-mandated `WWW-Authenticate` behavior (#117). An excessive body returns `413`, a bounded concurrency/rate refusal returns `429`, and exceeded deadlines cancel work and avoid committing a false success. Failure must not leave an authorized partial mutation or leaked response.

**Proposed starting upper bounds for #107 validation, not implemented runtime guarantees:** `16 KiB` aggregate request headers; `256 KiB` structured JSON; `16 MiB` streamed capture per request (subject to the tighter per-source catalog cap); `100` list/search results per page; `4 KiB` maximum text excerpt; `8` concurrent requests per grant and `30 s` operation deadline. The first-party app has separate bounded ingest budgets. Exact defaults require representative workload and cross-platform negative tests; larger originals should use later bounded streaming/range contracts, not unrestricted buffering. The secure default is no external source API until these are enforced.

Audit records contain UTC time, event type, opaque correlation/grant identifier, capability name, result and bounded enumerated denial reason; optionally a protected source identifier only when necessary for incident review. **Never** record content, locators, request bodies, credentials, refresh handles, full URL query strings or unsafe Host/Origin values. Store records in an owner-private store; initial retention target 30 days with owner-accessible deletion, size cap, and no network export. A failure to persist a required security event prevents the corresponding privilege grant/change; high-volume denial events use bounded counters without unbounded log growth. Values and actual retention enforcement are owned by the implementing issue.

## Alternatives considered

| Approach | Decision and consequences |
| --- | --- |
| Hybrid in-process UI plus separately authenticated loopback integrations | **Selected.** Keeps owner UI authority out of the network API; distinct lifecycle and threat models add some integration work. |
| One authenticated loopback HTTP API shared by UI and integrations | Rejected initially: would require granting a renderer/browser or unrelated local process a high-privilege token and securing an unnecessary first-party network hop. Could be viable with a well-designed trusted client in another product. |
| OS IPC exclusively for every caller | Rejected as the sole integration approach: strong local identity opportunities, but external extensions and heterogeneous MCP clients lack a universal portable OS IPC surface. |
| Ordinary browser-origin access | Not approved. CORS does not authenticate callers; hostile websites and rebinding must remain denied. |
| Broad MCP write tools | Not approved initially; independent #32 authorization/approval is required before any future expansion. |
| Indefinite bearer credentials | Rejected: difficult to revoke and high exposure on leakage; short-lived, renewable, isolated credentials chosen. |
| Privileged system daemon with a separate OS service identity | Not selected initially; adds installation, privilege and multi-session complexity to a one-owner local application. |

## Feasibility evidence and unresolved implementation validation

- The actual `Praxis.Api` host registers **only liveness**, so current integration denial can be exercised without introducing a token service. Added in-process endpoint tests under #129 show that representative private route fixtures have no handler; they cannot test socket binding, OS ownership or future authenticated routes.
- Microsoft Kestrel endpoint documentation confirms explicit IP binding and OS-assigned port `0`, but excludes `ListenLocalhost(0)`. Microsoft also documents that host prefixes and request `Host` validation are separate concerns. See [Kestrel endpoint configuration](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/servers/kestrel/endpoints?view=aspnetcore-10.0) and [Kestrel host filtering](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/servers/kestrel?view=aspnetcore-10.0).
- Microsoft documents CORS as a browser relaxation mechanism, **not** API authentication: [ASP.NET Core CORS](https://learn.microsoft.com/en-us/aspnet/core/security/cors?view=aspnetcore-10.0).
- The [current MCP 2026-07-28 transport specification](https://modelcontextprotocol.io/specification/2026-07-28/basic/transports/streamable-http) uses stateless request-scoped Streamable HTTP POST with mandatory Origin verification; it no longer specifies the earlier GET stream and requires per-request version/capability metadata. [HTTP authorization](https://modelcontextprotocol.io/specification/2026-07-28/basic/authorization) specifies OAuth-compatible authorization-server discovery, audience binding and token enforcement. #117 must test the target clients' actual protocol-era compatibility, including clients using the older initialization/GET-stream behavior, before choosing a transport or shipping an MCP listener.
- A SwiftUI first-party application and inherited-pipe .NET worker now exist, but verified OS peer/ACL isolation, independent secure integration credentials, owner-only port discovery and hostile-origin enforcement remain **open test gates**. The approved product modes in #50 do not authorize automatically exposing remote private routes or external inference.

## Implementation handoff and closure gates

- **#107:** select an owner-local UI package supporting in-process application calls; keep source HTTP routes absent until the authenticated loopback listener, startup bind checks, Host/Origin/CSRF denial, grant enforcement, bounded request handling, safe errors and audit tests pass. This issue must test real TCP binding, not merely `WebApplicationFactory`.
- **#112:** only if scheduled after #107, develop explicit per-install pairing, isolated capture-only credential storage/renewal, extension-vs-page separation and strict upload/consent limits. No search or retrieval grants.
- **#117:** choose an MCP-spec-compatible client/server transport and authorization mechanism, with read-only source-scoped access. Do not enable or advertise MCP tool endpoints before #106 and #107 gates pass.
- **#13/#50:** owner product choices for remote hosting, household sharing and privacy classes are now recorded in completed #50 and ADR 0003; this document remains the narrower owner-local caller policy. Real remote authentication/key custody and backup/recovery are unimplemented and belong to #13/#15/#19/#40/#41.
- **#129:** the owner merged PR #139 and closed the decision spike. That merge accepted the **policy**, not passing CI, protected-IPC implementation or OS-account isolation; the latter tests remain in #107/#215 and the [owner-local verification matrix](../testing/owner-local-caller-security.md). No other security issue becomes Done because the decision was merged.

See [executable security verification plan](../testing/owner-local-caller-security.md).

## Amendment 1: component grants for Praxis components

**Status:** approved in principle by the owner for synthetic data only (Praxis decision register A27–A34). Tracked by #573 and #574 (parts of #107). Merging this authorizes no use with owner data; the Keychain same-user test and a separate owner decision are required first.

### Why

[ADR 0059](0059-logos-praxis-core-boundary.md) makes Logos the knowledge authority that other Praxis components consume, and retires the native first-party UI. One component, the Praxis user experience, needs source-scoped read access on the same machine. This ADR anticipated only `extension` and `mcp` integrations, and pairing through the first-party UI.

### Grant and transport

| Concern | Rule for `component` grants |
| --- | --- |
| Grant kind | `component`, alongside `extension` and `mcp`. Operations: search and open cited text. Read-only; no capture, write, delete, delegation or model call. |
| Issuer and authority | Logos issues, verifies and revokes its own grants because it is the resource and authorization authority. This does not make Logos a platform identity provider, and there is no separate Praxis credential store. |
| Trust bootstrap | The owner runs a Logos command in their OS session, confirms each source id by title and sets an expiry. No wildcard, no automatic additions, at most 100 sources, no grant without expiry. |
| Server authentication | TLS using the platform's libraries, with a certificate for `127.0.0.1` pinned by the client at pairing. Validation is never disabled and there is no plaintext fallback. |
| Client authentication | A single-use pairing code (5 minutes, rate limited, consumed atomically) yields a renewal secret; renewal rotates it and yields an access token of at most 15 minutes. Reuse of a consumed secret revokes the family. |
| Why not inherited pipes | Trusting a process because it spawned or was spawned by Logos would decide cross-component trust by parentage. Internal Logos IPC is unaffected. |
| Listener | A TLS endpoint separate from the health listener, bound only to `127.0.0.1`. Private routes are unreachable on any other endpoint. The Host and Origin rules above apply. |

Credential entropy, verifier storage, audit content, quotas and error rules are those already stated above.

### Execution gate

This replaces "no source-bearing routes" only as follows. The listener is **off by default** and starts only with an explicit enable setting and data root. It serves only a fixture root that a Logos command created in an empty, owner-only directory, whose recorded canonical path, filesystem identity and random id match both a marker file and the catalog. Symlinked, traversing, existing-catalog and owner-data paths are refused. These checks reduce mistakes; they cannot prove content is synthetic, and putting real data into a fixture root is prohibited.

### Effective view

The effective set is the grant's source allowlist, intersected with active sources, their latest revision with completed text extraction, and the policies below. The grant only narrows. A source that cannot be evaluated is excluded.

- Every catalog source belongs to the single owner-local security space until Logos implements more.
- A source the owner pinned local-only (`source_categories.local_only`) is excluded from component grants. A later, separately reviewed policy may authorize local-only processing.

A response depends only on the query and the effective set. Ranking uses each hit's own text and the query, not corpus-wide statistics such as `bm25()`. Matching uses extracted text, never file names or paths. A query with no searchable term returns no hits; more than 16 terms, or a term over 64 code points, is `invalid_request`. Unknown, ungranted, excluded, revoked and stale references return the same `404`. Owner-facing search is unchanged.

### Grant store and live administration

The catalog and the security registry each hold an exclusive lease for as long as they are open, so neither can be administered by a second process while the listener runs. The security registry is also the device and space identity store, with its own snapshot semantics.

Component grants therefore live in one small store of their own, `integration.sqlite`, in an owner-private directory outside the catalog and identity directories. For fixtures it is inside the fixture root.

- **No session lock.** Every operation, by the listener or by an owner command, is one SQLite transaction; writes take the write lock when they begin. SQLite is the only serialization point: no lock service, IPC administration surface or in-memory copy of grant state.
- **Atomicity.** A pairing code is consumed by a conditional update. Renewal swaps the verifier by compare-and-swap and replies only after commit. Verifiers of consumed renewal secrets are retained, and presenting one revokes the family in the same transaction.
- **Immediate revocation.** For each request the order is: authenticate and read grant state; do the work against one catalog snapshot; check the request deadline; read grant state again; write the audit record; write the response. If the final read finds the grant revoked or expired the result is discarded with `401`; if its source list changed it is discarded with `503` so the client asks again. A revoke, expiry or source-removal that is committed before the final read therefore stops that response; one committed after it does not recall a response whose final check has already passed, and the audit write and serialization happen after that check. The next request is refused. No stronger ordering is claimed, and the 10-second clearing target in the slice-1 spec is met by the client's own polling, not by this check.
- **Supported while the listener runs:** grant creation, source removal, revocation, listing, pairing, renewal and replay handling.
- **Titles at grant creation.** The listener publishes the grantable source ids and titles into the grant store when it starts; the catalog cannot change while it holds it. With the listener stopped, the command reads the catalog and refreshes that list. The list is only what the owner is shown: access is always computed from the catalog.
- **Source changes are different.** Adding, editing or revoking catalog sources needs the catalog lease, so fixtures stop the listener for them. This is not evidence of live source revocation, which is out of scope for this slice.
- **Failure** to read or write the store denies the request.

### Authorization revision

`authorizationRevision` is HMAC-SHA256 under a Logos-held key over the effective view only, encoded as 43 characters of unpadded base64url. Excluded sources never influence it.

The message is, with integers big-endian and `str(x)` meaning a 4-byte length followed by UTF-8:

```
"logos.authorization-view" 0x00 0x01
uint32 source count
per source, in ascending order of the 16-byte source id:
  sourceId (16 bytes, RFC 4122 order) · itemId (16) · uint32 revision ·
  sourceDigest (32) · str(processorKey) · textDigest (32) · str(title)
```

`processorKey` and `textDigest` (SHA-256 of the stored extracted bytes) are the identity of the extracted text, as in citations, so re-extraction under an unchanged revision changes the value. `title` is the title as displayed. The value and the data it describes are read in one catalog transaction.

**Key custody.** 32 bytes from the OS CSPRNG, created once when the grant store is initialized and kept in that store (`0600` in a `0700` directory). It is never logged, returned, exported or included in diagnostics. It persists across restarts. The listener refuses to start if the store lacks a valid key; it never creates one implicitly. The TLS private key is held under the same rules.

**Rotation** is an explicit owner command. Every revision value changes, so clients clear what they show; grants are unaffected. Certificate rotation requires pairing again.

**Loss and recovery.** The grant store is not part of catalog snapshots or recovery sets and must not be restored from a copy, because that could revive revoked grants or consumed secrets. If it is lost or damaged, the listener fails closed; the owner initializes a new one, which has a new key and certificate and no grants, and pairs again. The catalog is unaffected.

### Bounds and measured limits (slice 1)

- **Owner-only storage.** Every fixture directory (root, `catalog`, `integration`, `sources`) is `0700` on Unix and owned by the current user (checked, not only the mode bits). On Windows each is created with a protected DACL (nothing inherited) granting only the current user, SYSTEM and Administrators, and the owner and entries are checked again. Files (marker, catalog and grant databases and their `-wal`/`-shm`/`-journal` sidecars, the listener's record) are checked for links, group/other access and, on Unix, ownership before they are trusted, at every start and every grant-store open. Anything unexpected is refused before it is used. Tested on Linux and macOS; the Windows path is exercised by the hosted Windows run only, and there is no negative test with a second OS account.
- **Request deadline.** 30 seconds of elapsed time, cooperative with a SQLite interrupt; it is not a hard CPU or wall-clock guarantee. Each search or open has its own read-only connection, and the deadline calls `sqlite3_interrupt` on it, so a statement that is running stops. An interrupt aimed at a connection with no running statement is lost, and it cannot land inside one SQLite function call, so the token is also checked in managed code: between documents, between terms, before each statement of the auxiliary tokenizer connection (which is a separate in-memory connection the interrupt does not reach), and every 1,024 characters of the position scan. A test starts a deadline of 150 ms against a document of about 196,000 distinct code points the tokenizer has never classified (about 4-5 s uncancelled on the measuring machine); it is refused after about 150 ms. What remains uninterruptible is one SQLite statement that does not poll for interrupts and one linear pass over a single document, so a refusal can arrive late: measured overshoot under a 3 s deadline was 6-190 ms. The deadline is also checked before the final grant check, so a late result is `503`, never answered.
- **Search work** is linear in the text read. Occurrences and the first position of a term come from the index's own instance list (`fts5vocab`, one pass over a term's occurrences for all visible documents), and the byte offset comes from tokenizing the stored text with SQLite's own character classes; SQLite's `highlight()` (quadratic in the hits per document) remains only for terms that do not fold to one token, capped at 2000 hits per document. A test checks both give identical counts and offsets over accents, CJK, emoji, combining marks and repeated text, and that none of the corpus needs the fallback. A slow search does not block authorization polls or grant administration (separate connections; the grant store is a separate database).
- **Remaining timing limits.** There is no CPU budget: a request is bounded by the 30 s deadline, not by a work quota. The term's occurrences are read from the index's whole instance list, which cannot be narrowed to the visible documents before it is read, so a query's cost grows with how often the term occurs across every indexed document, including documents the grant cannot see. Latency therefore reflects corpus-wide term frequency, and zero timing leakage about hidden sources is not claimed; only results, ranking and revision values are independent of hidden sources. The tokenizer's per-code-point class cache is process-wide and bounded only by the Unicode code space.
- **Response size.** Bodies are serialized before sending and refused above 512 KiB. Largest valid responses, measured with the real serializer: Logos search 127,000 bytes, open 396,393 bytes; the schema alone would allow a search response of 560,920 bytes, so the bound is enforced, not assumed.
- **Measured** on 100 synthetic documents of 1 MiB each (macOS, local, latest run at the head that records it): authorization poll 71-78 ms, search 78-516 ms, open 73-83 ms, managed heap peak 108 MiB, working set 155 MiB. The earlier worst case, a term occurring about 14,000 times in each document (`marker`), took 92 s with `highlight()` and now takes 0.5 s. A harsher corpus of 100 documents of one repeated token (about 524,000 hits each) takes 11.5 s for one search and 14.5 s for four at once; polls during them took 75-218 ms and none was refused; heap peaked at 210 MiB and the working set at 538 MiB. Under a 3 s deadline the three refusals were 5-135 ms late, and afterwards the heap was 9 MiB and the working set 393 MiB (the allocator had not yet returned it). A query that needs more than 30 s (several such terms, or more load) is refused at the deadline; refused requests are kept in the measurement.
- **Grant creation** is two steps. `grant review` shows each source id and title and prints a confirmation that binds the sources, the titles, the lifetime, a 10-minute validity and the number of grants that existed; `grant create` refuses without the matching confirmation and re-checks the grant count inside its transaction. So an unreviewed or renamed source, a different lifetime, a stale review, or a second use is refused. There is no "all", and at most 100 distinct sources. This is a review step against mistakes and automation, not protection against other software running as the same user, which can read the grant store. The fixture driver's `grant` verb is test automation for fixture roots only and is not the owner's confirmation.
- **Listener ownership.** The discovery record belongs to the wire contract and names no owner. The listener writes its own owner-private record (process id, start time, a per-start instance id) and is stopped by asking it, through a stop file for that instance. A process is signalled only if that fails and the process is proved to be the listener (start time, and on Unix a command line carrying the instance and root); on Windows no process is signalled from a record. A start that fails or is cancelled ends the child it started, through its handle. A catalog lock shows only that something holds the fixture.
- **Discovery.** The record is always the fixture's own `integration/logos.json`; a record left by a crash does not block start.
- **Wire.** Success is `application/json; charset=utf-8`, errors `application/problem+json`; the Praxis transport rules (Praxis #12) permit exactly these.

### Residual risks

A stolen unexpired bearer token works within its scope until expiry or revocation. Response time may depend on total index size. Same-user code is not defended against, as stated above; this includes reading the grant store. A request that passed its final check just before a revocation may still be delivered.

### Verification before the gate is lifted

Real-socket tests for binding, Host and Origin refusal, TLS pinning against an impostor, pairing races, renewal replay, expiry, and revocation and source removal by a second process while the listener runs and with a request in flight; fixture-root refusals; a differential test showing hidden-source changes leave responses unchanged; identical denial bodies; key persistence across restart; and the dependency fence showing no new coupling to quarantined code.
