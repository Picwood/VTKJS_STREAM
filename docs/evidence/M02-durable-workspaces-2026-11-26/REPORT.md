# M02 Durable owned workspaces and artifact lifecycle qualification

Date: 2026-11-26. Covers `M02-T01`, `M02-T02`, and `M02-T03`.

## Scope and verified behaviors

### M02-T01 — Durable revisions, restart and artifact recovery
- Two saved projects with typed command revisions (`material.elastic.patch/1`, `material.rename/1`), sanitized managed source `.inp` and result `.frd` artifacts (Windows & POSIX desktop paths stripped to basenames), and persisted tree selection (`selectedKey`).
- Graceful `SIGTERM` restart and abrupt `SIGKILL` crash recovery on the same `PREPOMAX_WEB_WORK_ROOT`:
  - Restores active session cookie, active project, last committed revision, model edits, attached result fields, `selectedKey`, command receipts and verified artifacts.
  - Cleans interrupted `manifest.json.*.tmp`, stale `scratch/` uploads and unreferenced orphan blobs on startup.
  - Replaying a committed `operationId` after server restart returns the exact original receipt without double-mutation; modifying its payload returns `409`.
  - Deleting one project runs GC without deleting blobs still referenced by another project's history or artifacts.
  - Corrupting a committed blob on disk is detected on startup by SHA-256 verification.

### M02-T02 — Ownership and every artifact/resource access boundary
- Two password-backed authenticated owners (`PBKDF2-SHA256`, 100,000 iterations; hashed session tokens on disk), two projects per owner, anonymous callers, revoked sessions after logout and expired sessions under a 2-second TTL.
- Cross-owner project enumeration, select, rename, delete, artifact listing/download, scene manifest/resource reads and parity snapshots are denied (`401`/`404`) without disclosing protected project content.
- Missing `X-Workspace-Request`, wrong `Origin`, wrong `Host` and stale `If-Match` fail (`403`/`409`) without mutating state.
- Audited all success and error HTTP payloads to verify absence of storage root paths, `/home/`, `blobs/`, renderer host tokens, internal renderer binaries and raw session tokens.

### M02-T03 — Admission, cancellation and cleanup
- Verified configurable quotas before commit: compressed upload limit (`413`), expanded zip limit (`400`), per-owner disk quota (`413` preserving previous revision and reclaiming staging), max projects per owner (`409`), active session pool (`503`, freed on logout/expiry), `HistoryLimit=1`/`2` never discarding current revision, and `MaxActiveRenderers=1` LRU eviction with zero leaked `PrePoMax.Render.Server` child processes after logout/shutdown.
- Verified mid-stream aborted upload preserves committed revision and leaves empty `scratch/`.
- Verified authenticated/isolated projects use per-project `result-cache/` directories rather than shared global `web-results`.
- Disabled unused ASP.NET Core appsettings hot-reload inotify watchers in `PrePoMax.Web` and `RendererHost` to prevent exhausting Linux's default per-user inotify instance limit under multi-server/multi-renderer load.

## Test runs

- Portable .NET 10 characterization suites: **7,289 checks passed** (60 STL, 178 NCalc, 794 CaeGlobals, 1,600 CaeMesh, 4,274 MeshIO including 54 new `DurableWorkspaceStoreChecks` across `en-US` and `it-IT`, 29 CaeJob, 354 CaeResults).
- Dedicated M02 HTTP/restart/ownership/quota suite (`scripts/test-m02-durable-workspaces.py`): **passed** (`M02-T01`, `M02-T02`, `M02-T03`).
- Existing web workspace HTTP regression suite (`scripts/test-web-workspace.py`): **passed**.
- VTK.js client unit tests (`npm test`): **28 files / 107 tests passed**; TypeScript + Vite production build (`npm run build`): **passed**.
- Playwright Chromium browser workflows (`npm run test:web`): **12 passed, 1 skipped** (optional large-brake fixture), including new `m02-durable.spec.mts` covering browser registration, tree selection persistence across page reload, managed artifact listing, multi-project creation/switching, logout, second-owner isolation and 390px narrow-viewport overflow check.
