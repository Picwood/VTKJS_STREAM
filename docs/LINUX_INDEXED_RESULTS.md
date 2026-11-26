# Indexed binary result access

Implemented and validated: 2026-10-15.
Bounded reuse of verified result topology added 2026-11-19.

The second step of the accepted [ccxview recommendation](CCXVIEW_EVALUATION.md)
is implemented in the Linux viewer's result session. Supported PMA-v4 projects
retain a verified binary payload and a field index. Field selection decodes the
selected record, plus its matching displacement record when deformation needs
one. The archive format and production numerical algorithms are unchanged.

## Scope and behavior

The indexed path supports a single binary result set written with version
`2_005_001`, containing static, real fields in `DataState.OK`, positive step and
increment IDs, matching field/metadata names and equal component lengths within
each record. Complex-family names are excluded because the production reader can
synthesize additional fields from real/imaginary pairs. Unsupported versions,
states or layouts fall back to the existing eager reader. FRD remains on the
decoded-session path. Standalone `ProjectResults` operations remain eager and
serve as a differential oracle. `useBinaryIndex: false` explicitly selects the
previous session strategy for controlled comparisons; zero retention budget
uses uncached eager loading.

Cold access hashes and snapshots the source as before, then:

1. Streams every archive entry through its checksum, extracting `model.json`
   and the binary payload. The original archive snapshot is removed afterward.
2. Validates the envelope and scans each independently compressed field. Bounded
   inflation reads metadata and consumes all value bytes without allocating
   nodal arrays. A one-sample metadata projection uses production invariant code
   solely to determine component names and ordering; it supplies no engineering
   values to the viewer.
3. Validates the mesh and history with the production collection reader, using
   the original compressed mesh and history with an empty field list.
4. Retains the field offsets, selections and private payload if metadata fits
   the admission budget. Available budget also admits a projection of the
   verified node coordinates, exterior faces and node-to-field lookup. The
   volume elements, undeformed node copy, mesh adjacency and history go out of
   scope after validation. Public catalog arrays remain independent copies.

Warm catalog access hashes the source and returns metadata. When the topology
fits, a selection reads the requested records by offset from the verified
private payload. Scene requests retain values for the unique exterior nodes
and run the production invariant calculations on those values. The reader
still inflates each selected record sequentially. A scalar requires one record.
Deforming stress also requires the matching `DISP` record, and a deformed
`DISP` selection can use the same single record.

The cold scan checks raw values against a conservative range for vector and
tensor arithmetic. A record outside that range, or a node lookup without full
coverage, uses full-node validation. The surface node index counts against
the topology budget. Full-model fingerprints read all result nodes. With a
metadata-only index, the selection assembles a temporary collection with the
original mesh prefix and requested records.

## Prepared local results

The read-only Chromium companion keeps one prepared result entry under
`$XDG_CACHE_HOME/prepomax/viewer-results/` (`~/.cache/prepomax/viewer-results/`
by default). Eligible archives have an indexed static binary result set and a
surface projection that fits the session budget. The entry includes the original
compressed result payload, its field offsets, result node coordinates, exterior
connectivity and the node-to-value mapping.

The companion binds the entry to the archive SHA-256 and the decoder builds,
checksums the prepared bytes and publishes the file with an atomic rename.
Reopening verifies both hashes and restores the topology within the session
budget. An open reader retains its verified file handle across replacement.
A missing, stale or unreadable cache uses the ordinary validation path.
One writer at a time stages a replacement in the private directory. The next
writer can remove a staging file left by an interrupted process.
The file limit is about 1.26 GiB, including the existing binary payload limit
and up to 512 MiB for the saved index and topology.

See the [brake benchmark](large-model/BASELINE.md#prepared-result-reopen) for the
catalog time and disk tradeoff.

The Linux loopback web workspace uses the same prepared format in its own
`$XDG_CACHE_HOME/prepomax/web-results/` directory
(`~/.cache/prepomax/web-results/` by default). It stores the result after
accepting the read-only revision. A fresh workspace can upload the same PMA
and use the entry after verifying the archive and cache hashes. The entry is
independent of the browser session and temporary workspace directory.
It has one named cache file and one staging file. Active readers can retain
an open handle to a prior generation until the workspace releases it.
See the [web reopen benchmark](large-model/BASELINE.md#prepared-results-in-the-web-workspace).

## Session lifetime

The session remains serial and retains at most one entry. Clear, replacement,
geometry reset/reopen, solver start and disposal release the active result index.
Temporary payloads are removed. The prepared cache remains available to a
fresh read-only session. Failed index builds and non-admitted accesses remove
temporary data. Cancellation is
checked during source hashing/copying, archive streaming, field scanning and
slice copying. Production mesh/history and selected-field decoding still have
synchronous sections without internal cancellation checks.

## Bounds and tradeoffs

The default 512 MiB admission budget covers the estimated retained metadata and
topology. The metadata has a separate 128 MiB cap. A topology estimate uses the
actual dictionary capacities and array lengths. Metadata-only caching remains
available when the geometry estimate exceeds the remaining allowance. Eager
entries use loading allocations for admission. An archive larger than the budget
can retain an index, and transient mesh decoding can exceed the budget.

Existing source (2 GiB), binary payload (768 MiB plus envelope), compressed block
(512 MiB), inflated block (1 GiB), field-count (100,000) and component-value-count
(100 million) bounds still apply. The metadata projection also limits strings to
4,096 encoded bytes and components to 1,024 per field. It rejects malformed
lengths, truncated metadata and duplicate components/fields. Archive checksums
cover unused entries; cold indexing also reads unselected field records and
validates mesh/history before admitting anything.

Disk use includes a source snapshot during opening and one extracted payload.
The metadata-only fallback also writes a temporary selected collection of at
most the size of the raw binary payload. A memory-backed temporary directory
counts against system memory.

Repeated scale changes decode the selected records again. Every hit reads the
entire source for its content hash. Same-geometry scalar changes in the web
workspace and read-only Chromium viewer publish only the new field. The
[brake benchmark](large-model/BASELINE.md#scalar-only-field-changes) tracks this
path separately from full scene publication.

## Validation and evidence

The latest portable checks total **5,141**, including **2,126 mesh I/O checks**
across English and Italian cultures. Indexed checks cover every raw and derived
component in the two-step fixture, exact fingerprints/statistics/units, scene
bytes at zero/positive/negative scale, selected-record counts, admission bounds,
content identity across paths, eviction and cleanup. Rechecksummed corrupt mesh,
unselected-field and history payloads fail; unknown versions, non-static and
complex fields exercise eager fallback.

Both FRD and binary fixtures pass the real renderer transport/lifecycle test.
Native CalculiX lifecycle acceptance from the binary project passes, including
solver-start session eviction, cancellation, failure/retry and source preservation.
Commands and results: [validation log](evidence/result-index-validation-2026-10-15.txt).

The [profiling record](evidence/result-index-binary-2026-10-15.json) contains an
eight-node, two-step archive with **8 indexed records** and **13,720 estimated
metadata bytes**. Warm catalog access decodes zero field records; each MISES
fingerprint decodes one. All session fingerprints equal independent eager reads.
Warm fingerprint allocations were about 614 KB versus 1,098 KB for independent
eager reads. These tiny-fixture, process-allocation figures include transient
objects; timings include JIT, cache/order and workstation scheduling effects.
They do not predict a large-model speedup or measure browser paint/GPU work.

Reproduce with the existing characterization executable:

```bash
dotnet portable/tests/MeshIO.Characterization/bin/Release/net10.0/MeshIO.Characterization.dll \
  --write-binary-result-project /tmp/index-binary.pma
dotnet portable/tests/MeshIO.Characterization/bin/Release/net10.0/MeshIO.Characterization.dll \
  --profile-result-session /tmp/index-binary.pma
```

Replies include `Indexed`, `IndexedFieldRecords`, `IndexMetadataBytes`,
`IndexTopologyBytes`, `ReusedTopology`, `DecodedFieldRecords` and
`SelectedDecodeMilliseconds` in `resultAccess`.
`Load.DecodeMilliseconds` measures cold index scanning/mesh/history validation
or eager loading; it is zero on hits. `SelectedDecodeMilliseconds` separately
includes selected field decoding and value extraction, and mesh decoding when
using the metadata-only fallback.
`SelectedAllocatedBytes` reports process allocations during that step.
`ProjectedNodeCount` reports the number of unique nodes materialized by the
surface path. A value of zero indicates full-node access or a catalog request.
`UsedPreparedResults` identifies a session restored from the local cache.
`PreparedWriteMilliseconds` records the cache write attempt on initial
preparation.

## Next gate

The [large-model benchmark](large-model/BASELINE.md#real-brake-results) tracks the
representative brake PMA. Retained displacement across geometry changes and
broader quadratic, shell and sparse-field fixtures need separate qualification.

Implementation: [index](../portable/PrePoMax.Application/BinaryResultIndex.cs),
[session](../portable/PrePoMax.Application/ProjectResultSession.cs),
[differential tests](../portable/tests/MeshIO.Characterization/IndexedResultChecks.cs).
