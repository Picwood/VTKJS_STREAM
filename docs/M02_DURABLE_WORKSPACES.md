# Durable owned workspaces and artifact lifecycle (M02)

Implemented 2026-11-26 for [M02](PREPOMAC_IMPLEMENTATION_ROADMAP.md#m02--durable-owned-workspaces-and-artifact-lifecycle) (`M02-T01`, `M02-T02`, `M02-T03`). See the [qualification report](evidence/M02-durable-workspaces-2026-11-26/REPORT.md).

## Storage layout and atomicity

All durable state is stored under `PREPOMAX_WEB_WORK_ROOT` (defaulting to `$XDG_CACHE_HOME/prepomax/web-work` or `~/.cache/prepomax/web-work`) with private user-only permissions (`0700` directories, `0600` files on POSIX):

- `auth/owners.json` — registered owner accounts (PBKDF2-SHA256 salted password hashes, 100,000 iterations) and local-pilot owners.
- `auth/sessions.json` — durable sessions keyed by **SHA-256 hash of the session cookie token** (raw tokens are never written to disk), storing `OwnerId`, `ActiveProjectId`, `CreatedUtc` and `ExpiresUtc`.
- `blobs/<2-hex>/<sha256>.blob` — content-addressed immutable store for PMA revision snapshots and managed artifacts (`source-import`, `result-frd`, etc.). Blobs are staged to `staging/*.tmp`, fsynced, and promoted via atomic `File.Move`.
- `projects/<projectId>/manifest.json` — versioned project manifest (`Version = 1`) recording owner, project name, active revision/history position, persisted tree selection key (`SelectedTreeKey`), retained revision entries (including read-only summaries/fields), serialized typed command receipts for cross-restart idempotent retries, and managed artifact metadata. Updated via `manifest.json.<guid>.tmp` → `fsync` → atomic `File.Move(overwrite: true)`.
- `projects/<projectId>/scratch/` — transient upload/edit staging cleaned on startup, shutdown and failure.
- `projects/<projectId>/result-cache/` — project-isolated prepared binary result cache for authenticated accounts (or when `PREPOMAX_WEB_ISOLATE_RESULT_CACHE=1`).

Graceful server shutdown retires active `PrePoMax.Render.Server` child processes and clears `scratch/`, leaving all committed owners, sessions, manifests and blobs intact. On startup, `DurableProjectStore` removes interrupted `*.tmp` manifests and stale scratch files, verifies every committed blob by SHA-256, and garbage-collects unreferenced blobs. Garbage collection never deletes a blob referenced by any project's retained history or managed artifacts.

Managed artifact filenames are sanitized to basenames (`DurableArtifactStore.SanitizeFileName`), stripping Windows and POSIX desktop directory paths before persistence.

## Ownership, sessions and endpoints

Every mutating request requires `X-Workspace-Request: 1`, same-origin `Origin`, and loopback `Host`. Session cookies are `HttpOnly`, `SameSite=Strict`, and `Secure` over HTTPS.

| Endpoint | Behavior |
| --- | --- |
| `POST /api/auth/register` | Creates a password-backed owner account, initializes a default project, and issues a durable session cookie. |
| `POST /api/auth/login` | Verifies credentials in constant time and restores the owner's active project. |
| `POST /api/auth/logout` | Revokes the session immediately, retires idle owner renderers, and clears the cookie. |
| `GET /api/auth/me` | Returns authenticated owner summary, active project, quotas and disk/renderer usage. |
| `GET /api/projects` | Lists only projects owned by the caller. |
| `POST /api/projects` | Creates a new owned project (enforcing `PREPOMAX_WEB_MAX_PROJECTS_PER_OWNER`). |
| `POST /api/projects/{id}/select` | Switches active project for the session (retires previous project's renderer; `404` for other owners). |
| `POST /api/projects/{id}/rename` | Renames an owned project atomically (`404` for other owners). |
| `DELETE /api/projects/{id}` | Deletes an owned project, retires its renderer, and runs safe GC (`404` for other owners). |
| `GET /api/projects/{id}/artifacts` | Lists managed source/result artifacts for an owned project (no filesystem paths). |
| `GET /api/projects/{id}/artifacts/{artifactId}` | Streams a SHA-256-verified managed artifact with `X-Artifact-Sha256` (`404` for other owners). |
| `POST /api/workspace/selection-state` | Persists the active tree `selectedKey` without bumping model revision or invalidating results. |

In default local-pilot mode (`PREPOMAX_WEB_REQUIRE_AUTH=0`), `POST /api/workspace` continues to auto-issue an isolated durable local owner session for zero-friction local usage and existing parity/browser suites. Setting `PREPOMAX_WEB_REQUIRE_AUTH=1` enforces explicit authentication before any workspace access.

## Quotas and environment configuration

| Variable | Default | Purpose |
| --- | --- | --- |
| `PREPOMAX_WEB_WORK_ROOT` | `~/.cache/prepomax/web-work` | Durable storage root |
| `PREPOMAX_WEB_REQUIRE_AUTH` | `0` | Require `/api/auth/register` or `/api/auth/login` (`1`) |
| `PREPOMAX_WEB_ISOLATE_RESULT_CACHE` | `0` | Force per-project result cache even for local-pilot sessions (authenticated accounts always isolate) |
| `PREPOMAX_WEB_SESSION_TTL_SECONDS` | `28800` (8 h) | Session lifetime |
| `PREPOMAX_WEB_OPERATION_TIMEOUT_SECONDS` | `120` | Linked timeout for imports, result attachment and rendering (`504` on timeout) |
| `PREPOMAX_WEB_MAX_WORKSPACES` | `8` | Maximum concurrent active sessions (`503` when full) |
| `PREPOMAX_WEB_MAX_PROJECTS_PER_OWNER` | `16` | Maximum projects per owner (`409` when full) |
| `PREPOMAX_WEB_MAX_RENDERERS` | `8` | Bounded concurrent `PrePoMax.Render.Server` child processes (LRU idle eviction before `503`) |
| `PREPOMAX_WEB_HISTORY_LIMIT` | `21` | Snapshot retention depth (minimum `1`, so current revision is never discarded) |
| `PREPOMAX_WEB_MAX_UPLOAD_BYTES` | `64 MiB` | Ordinary upload limit (`.inp`, `.frd`, `.mesh`, `.msh`) |
| `PREPOMAX_WEB_MAX_ARCHIVE_UPLOAD_BYTES` | `1 GiB` | PMA upload limit |
| `PREPOMAX_WEB_MAX_EXPANDED_BYTES` | `~1.5 GiB` | Expanded PMA payload limit |
| `PREPOMAX_WEB_MAX_OWNER_DISK_BYTES` | `2 GiB` | Per-owner deduplicated blob storage quota checked before commit (`413`) |
| `PREPOMAX_WEB_MAX_TOTAL_DISK_BYTES` | `16 GiB` | Server-wide blob storage quota (`507`) |

## Qualification and remaining hosting boundaries

Reproduce from `VTKJS_STREAM` after building the web host, renderer and browser client:

```bash
cd portable && dotnet run --no-build --project tests/MeshIO.Characterization/MeshIO.Characterization.csproj -c Release
python3 scripts/test-m02-durable-workspaces.py
python3 scripts/test-web-workspace.py
(cd prototypes/VtkJsStreaming/src/client && npm test && npm run test:web)
```

Public internet deployment still requires external HTTPS/TLS termination, reverse-proxy host allowlisting and operational backups outside this loopback workstation host.
