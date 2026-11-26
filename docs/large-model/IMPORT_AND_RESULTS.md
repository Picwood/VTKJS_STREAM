# Large-model import and result access

## Intake

1. Stream supported project, mesh and result files into private, disk-backed
   staging. Track received bytes and check the actual expanded size while
   decoding archives. Qualify multi-GiB inputs against a storage budget before
   allowing them through the browser's current upload route.
2. Validate one complete candidate before publishing it. Preserve the existing
   PMA format and checksum checks. A cancelled, malformed, oversized or stale
   import removes staging data and leaves the active revision usable.
3. Keep immutable mesh topology and source results as separate artifacts
   referenced by the project revision. Include the source content hash and index
   version in the cache identity. Publish the index atomically with the verified
   artifacts so retries can reuse them and a partial index cannot appear valid.
4. Compare attached FRD node IDs, coordinates, element types and connectivity
   with the model as today. Keep the modeled solver-input revision and the result
   source association visible according to the existing external solver workflow.

The local web pilot now streams large PMAs into a private workspace directory.
It validates each payload, prepares an isolated geometry scene, and retains the
verified binary index and compressed payload for that workspace before accepting
the new revision. The browser offers upload progress and cancellation. The host
checks cancellation during byte reads and before accepting the candidate.
Geometry decode has synchronous stages. The previous revision and scene remain
available after cancellation or a failed import.

The local web host stores one prepared result entry after accepting an
eligible read-only revision. A re-upload of the same archive can restore
the result index after workspace cleanup or a server restart. The
[web reopen benchmark](BASELINE.md#prepared-results-in-the-web-workspace)
measures that path.

The [web pilot limits](../ONLINE_PRE_POST.md) describe the measured read-only
path. Multi-GiB intake, large editable projects, and large external FRD attachment
have separate gates.

## Storage and query behavior

- Store original IDs and map them to compact internal indices. Keep mesh
  coordinates, connectivity and field data independent on disk. Index fields by
  result set, step, increment, time and component. Support access by region or
  render chunk when records exceed the working-memory budget.
- Open the field catalogue without allocating nodal values. Read the requested
  scalar and matching displacement components for deformation. Reuse a verified
  mesh across frame and scale changes, with eviction under a byte budget.
- Preserve missing samples, units, component order, numerical tolerances and
  current format behavior. Prefer extending the existing
  [binary result session](../LINUX_INDEXED_RESULTS.md) before introducing a
  distinct result-store format. Treat an index as rebuildable from its source.
- Time input verification, index preparation, mesh reads, field decode and scene
  preparation separately. Record peak RSS, working disk, decoded records and
  bytes read. Measure prepared reopen and field switches as well as first ingest.

## First implementation and Rust decision

The initial C# change limits raw FRD text retention to individual datasets and
uses the current mesh and field decoders. Parsed field arrays still accumulate
in the current result aggregate. An on-disk index and selected-field reader are
required for result sets larger than RAM. Compare raw mesh, metadata and value
fingerprints with the prior reader and exercise the existing FRD regression suite.

The binary result index now reuses verified exterior topology and the node
lookup within its existing session budget. A selection reads only its own
record and matching displacement when needed. The
[brake result profile](BASELINE.md#bounded-result-topology-reuse) measures the
gain before renderer publication.

The local read-only viewer also reuses an exact exterior scene on reopen. The
[prepared surface benchmark](BASELINE.md#prepared-exterior-surface) measures
this independently of result reads. For eligible indexed results, scene
requests now keep and evaluate values only for nodes on the exterior. The
compressed record still inflates sequentially. Full-model fingerprints use
every result node. The [surface result benchmark](BASELINE.md#surface-only-result-values)
measures field extraction and viewer latency.

The local read-only viewer prepares a disk entry for eligible PMA binary
results. It keeps the validated compressed payload and field offsets with the
exterior result topology and node mapping. Reopening verifies the current
archive hash and the cache checksum before restoring those artifacts. See the
[prepared result benchmark](BASELINE.md#prepared-result-reopen).

The [Rust result-worker pilot](BASELINE.md#rust-result-worker-pilot) compares
the same staged binary result records and exterior node map in C# and Rust.
The benchmark validates exact CLI outputs with `rust-anything` and compares
surface values with the production C# reader. The
[integrated worker test](BASELINE.md#integrated-rust-field-transfer) measures
the opt-in local companion through archive preparation and scene publication.
C# verifies the archive, indexes it and supplies the surface mapping. Rust
decodes the selected Mises and displacement records and returns values to the
existing scene exporter. The optional process path has a C# fallback.

## Acceptance cases

| Case | Pass condition |
| --- | --- |
| FRD compatibility | Existing fixtures match node IDs, connectivity, step and field metadata, sparse values and continuations in both tested locales |
| Input scaling | Two fixtures with comparable mesh sizes and different frame counts show the memory impact of added result data. The indexed path stays within its stated working-memory budget |
| Hot access | Repeated scalar and deformed-frame requests reuse topology and read the necessary records. A scale-only change reuses the selected data |
| Validation and recovery | Input-limit, truncation, checksum mismatch, incompatible connectivity and cancellation cases preserve the active revision and release staging resources |
| Result equivalence | All supported selected fields and deformation values on the real results fixture match the production reference in the declared tolerances |
