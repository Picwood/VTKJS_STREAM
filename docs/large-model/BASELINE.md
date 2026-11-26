# Large-model baseline, 2026-11-19

Linux x64, Intel Core i9-13950HX, 61 GiB system RAM, .NET 10.0.15 runtime,
10.0.115 SDK, Release builds. Files were local. Measurements are stage-specific
and subject to OS caching and workstation load.

## FRD reader memory

The two fixtures have identical geometry with 65,536 nodes and 16,383 connected
hexahedra. The reader now processes input text dataset by dataset. Parsed field
arrays still remain in the result aggregate. For 80 fields, the numbers are
medians from three alternating runs of each build. The 20-field row is a single
paired smoke measurement. These are read times before fingerprinting and process
peak RSS at the end of each read.

| Stress fields | FRD size | Read time before → after | Peak RSS before → after |
| --- | ---: | ---: | ---: |
| 20 | 112 MiB | 2.69 → 2.75 s | 613 → 291 MiB |
| 80 | 435 MiB | 4.72 → 4.70 s | 1,515 → 361 MiB |

The 80-field profile's input SHA-256 was
`de4d73bffc5a9e5da0ac2f9d290163bfc274c5849d07fd070cfd6e23ab65f2d6`.
Its raw reader fingerprint was
`AEC3FFEBE19495E5D4F2F6089773849964759420616A01A0F756B786DD879C41`
in every run. The 20-field fixtures also matched between builds, as did the
repository's `vessel`, `cantilever`, `showcase` and `contact_showcase` FRDs.

From the trial root, generate a fixture and pass it to each Release build of
the characterization tool. Use the same profile harness for both readers.

```bash
python3 scripts/generate-frd-profile-fixture.py /path/to/new/multiframe.frd
dotnet run --project portable/tests/CaeResults.Characterization -c Release -- \
  --profile-frd /path/to/new/multiframe.frd
```

## Real MAG120 geometry

The local `scripts/MAG120-BENDING-BRAKE-V2.pma` has SHA-256
`5acdee5bfa13348255c12f1696261d8e2121c5047784677ccbafad523ba00e77`.
A fresh CLI run generated a 32,837,283-byte surface scene in 10.79 s at
1,849,436 KiB peak RSS reported by GNU `time`. A separate `render-check` run
published 14 actors, 513,064 surface points and 1,026,148 triangles through
the production renderer host in 19.22 s at 1,846,480 KiB reported peak RSS.
The publication probe verifies the renderer manifest. Browser paint and combined
process memory require separate measurements.

## Real brake results

The 736,004,412-byte brake PMA in the local acceptance cache has SHA-256
`3850A004EDCE7D41C97DC1D7138DAAED38E45DEDE9028F2F250A0E4973AC2185`.
The session profiler with its default budget admitted all 16 indexed binary
field records. The process peaked at 3.68 GiB across the full run, which also
included the independent eager comparisons.

| Operation | Elapsed |
| --- | ---: |
| First indexed catalogue | 14.94 s |
| Warm catalogue | 0.49 s |
| Indexed Mises fingerprint, median of three | 7.84 s |
| Independent Mises fingerprint, median of three | 15.68 s |

The indexed and independent paths returned the same fingerprint for Mises,
step 1, increment 1, time 0.2. Each indexed selection decoded a single field
record. The selected decode accounted for 7.16 s of the median indexed run,
including mesh reconstruction and value extraction. The warm catalogue spent
0.49 s rehashing the source. These timings point to reusing verified topology
and reducing selected-field reconstruction before comparing Rust with C#.

Run `MeshIO.Characterization --profile-result-session /path/to/project.pma` on
the Release apphost to repeat the profile. For profiles involving large temporary
files, set `TMPDIR` to a directory on the test storage device you want to measure.

### Software Chromium capture

The existing viewer companion and Chromium 151 with SwiftShader rendered Mises,
step 1, increment 4, time 1, at deformation scale 1. Chromium acknowledged
7 actors, 714,210 surface points and 1,428,456 triangles. The independent
1,775,349-value fingerprint matched the historical reference
`A99283AB16B32876FBD17BA0293CCD9672DCEABDFEA999B4CB259B97F89AC4A2`.
The source archive hash matched before and after capture.

The initial attempt reached the existing 45-second companion startup deadline.
The [capture tool](../LINUX_RESULT_REFERENCE_CAPTURE.md) now allows 120 seconds
for startup. The successful run took 100.54 s including initial editable
inspection, geometry publication, browser load, field selection, screenshot and
the independent fingerprint. GNU `time` reported 8,748,912 KiB peak RSS for
the command.

### Read-only geometry startup

The local Chromium launcher now calls the companion's read-only entry point.
The geometry path still verifies each declared payload. It uses the model and
mesh to render the first view and leaves the model-to-deck comparison to the
editable open path. The external-mesh reader now consumes the staged file
directly. For this archive that avoids allocating a second, 181.4 MiB input
buffer in addition to the decoded mesh.

| Brake capture path | Full capture | Reported peak RSS |
| --- | ---: | ---: |
| Editable startup | 100.54 s | 8,748,912 KiB |
| Read-only startup and streamed mesh | 76.10 s | 3,272,744 KiB |

The read-only capture with the initial streamed reader acknowledged first geometry
after 29.29 s, listed the result
catalogue in 14.10 s and acknowledged the first selected result view 12.68 s
after the field request. These are single local software Chromium runs. The
historical Mises fingerprint and the surface counts matched again. The prepared
surface and topology reuse measurements below cover the subsequent changes.

Isolated geometry exports produced the same 47,388,937 bytes in all three
builds. The archive parser now reads fixed-width node records and ID arrays
in batches.

| Mesh read path | Geometry export | Peak RSS |
| --- | ---: | ---: |
| Copy mesh into memory | 12.62 s | 2,530,680 KiB |
| Read fields individually from disk | 16.13 s | 2,315,040 KiB |
| Read nodes and IDs in batches from disk | 14.02 s | 2,328,340 KiB |

These are single local samples of the CLI export, independent of browser startup.

### Bounded result topology reuse

The indexed result session reused the verified exterior mesh and node lookup
on the same brake archive. It estimated 256,588,028 bytes (245 MiB) of retained
topology, within the 512 MiB metadata and topology budget. All three warm
lookups selected the same single Mises record. The independent and indexed
fingerprints matched the reference above.

| Operation | Earlier index | Topology reuse |
| --- | ---: | ---: |
| Indexed Mises fingerprint, median of three | 7.84 s | 0.99 s |
| Selected-field decode and value extraction, median | 7.16 s | 0.49 s |

These runs used the existing profile command and identical source content.
The new profiler reported 4.05 GiB cumulative process peak across both indexed
lookups and full independent loads. The retained-size estimate applies only to
the cached projection. The renderer and browser timings are separate.

On the same software Chromium deformation capture, the field-request-to-frame
time was 3.17 s, compared with 12.68 s in the earlier run. The Mises and matching
displacement records took 0.98 s to decode and extract. The renderer published
a 45,710,422-byte scene. The viewer acknowledged the same 7 actors, 714,210
surface points and 1,428,456 triangles, and the independent field fingerprint
matches the previous capture. The complete capture took 53.47 s at 3.31 GiB
reported peak RSS, compared with 76.10 s and 3.12 GiB in the earlier capture.
Each browser timing represents a single local software Chromium sample. The
complete scene was published on each result change in that capture.

### Scalar-only field changes

The web workspace and read-only Chromium viewer reuse a result scene when the
verified archive and displayed geometry match. The first result frame was
published at deformation scale 1. The capture then alternated two stress
components in step 1, increment 4, using the same displacement frame and
scale for all 20 switches.

| Measurement | Result |
| --- | ---: |
| Warm field switch, median | 1.50 s |
| Warm field switch, p95 | 1.62 s |
| Warm field switch, slowest | 1.65 s |
| Host payload per switch | 2,857,082 bytes |
| Browser scalar resources per switch | 2,856,840 bytes |
| Prior complete host scene | 45,710,422 bytes |

Each switch reused the same scene ID and browser geometry and decoded one
selected field record. The final Mises fingerprint was unchanged. This run
met the 2-second warm-switch target for same-geometry changes in software
Chromium. Cold geometry, changes that move the mesh, the large-file web import
path and physical-GPU qualification have separate gates.

Use [`--warm-scalar`](../LINUX_RESULT_REFERENCE_CAPTURE.md) to reproduce the
20-switch capture on an existing archive.

### Prepared exterior surface

The local read-only Chromium viewer stores the exact exterior faces already
drawn for each part. A prepared reopen hashes the source archive and verifies
the saved scene, then publishes that scene directly. The initial open includes
archive validation, geometry generation and the cache write.

The measured runs used headed Chromium 151.0.7922.34, ANGLE on Mesa Intel
Graphics (RPL-S), and a 1920×1080 viewport. Each pair started a new viewer and
renderer process. The unprepared open used an empty private cache and the
prepared open reused the entry it wrote. Values are medians of three pairs per
project. Orbit used 60 one-degree camera steps per open.

| Project | First usable geometry, unprepared | First usable geometry, prepared | Orbit, unprepared | Orbit, prepared |
| --- | ---: | ---: | ---: | ---: |
| Brake with results, 4,592,568 model nodes | 26.10 s | 4.55 s | 60.1 FPS | 59.9 FPS |
| MAG120, 3,069,296 model nodes | 21.49 s | 4.05 s | 59.9 FPS | 59.9 FPS |

The brake-with-results opens published the same 14 parts, 740,429 surface
points, 1,480,898 triangles and 47,388,937 scene bytes. The MAG120 opens
published the same 14 parts, 513,064 surface points, 1,026,148 triangles and
32,837,283 scene bytes. For both projects, the browser manifests matched by
resource hash for coordinates, triangle connectivity and original node and
element IDs. Both source archives kept the same SHA-256. The prepared opens
met the 15-second first-geometry target and the 20 FPS orbit target on this
device. Exact picking, browser memory and large-file web intake have separate
acceptance checks.

With the builds and paths in the [Chromium launcher instructions](../LINUX_VIEWER_SPIKE.md),
run the paired benchmark on an existing PMA archive.

```bash
node scripts/benchmark-prepared-surface.mjs "$dotnet" "$project" "$renderer" "$client" \
  /path/to/new/surface-benchmark.json --hardware
```

### Surface-only result values

The same brake archive has 1,775,349 result nodes. Its deformed stress scene uses
714,210 of those nodes. The indexed viewer now retains only those values and
runs the existing stress invariants on that subset. Each selected record still
inflates sequentially. The full-model fingerprint visits all 1,775,349 nodes.

Each Release build ran one software Chromium capture. Both started with Mises
stress at step 1, increment 4, time 1 and deformation scale 1. Each then alternated
between Mises and the same second stress component for 20 switches on the same
geometry.

| Measurement | Full result nodes | Surface nodes |
| --- | ---: | ---: |
| Warm switch, median | 1.52 s | 0.96 s |
| Warm switch, p95 | 1.57 s | 1.07 s |
| Warm selected-field decode and extraction, median | 655 ms | 283 ms |
| First deformed field decode and extraction | 1.41 s | 0.50 s |
| First deformed field request to paint | 4.16 s | 4.33 s |
| Initial catalog request | 8.96 s | 10.10 s |

The catalog and first deformed field timings are single samples. The cold scan
also checks value ranges and builds the surface-to-result index. That index
adds about 5.45 MiB to retained topology. The archive checksum, full Mises
fingerprint, viewport resource hashes and screenshot checksum matched across
both captures. Scalar transfer remained 2,856,840 browser bytes per switch.
Use the [warm scalar capture](../LINUX_RESULT_REFERENCE_CAPTURE.md) to reproduce
the comparison on the corresponding builds.

A separate C# profile alternated full Mises fingerprints with Mises scene
exports in the same indexed session. Over three pairs, median process allocations
inside field decode and extraction fell from 335 MiB to 84 MiB. These figures
come from `SelectedAllocatedBytes` and exclude scene serialization and the
fingerprint calculation. Peak memory is a separate acceptance check.

### Prepared result reopen

The local read-only companion can restore an eligible binary catalog and
result topology from a verified disk entry. The entry also contains the
compressed result payload, so field requests can seek directly to its
records after reopen.

The 4.59-million-node brake archive ran in three software Chromium pairs.
Each capture started a fresh browser and companion process. Both sides used
prepared geometry. The first side validated and prepared the result entry.
The second side reused it. Both captures displayed Mises stress at step 1,
increment 4, time 1 and deformation scale 1.

| Measurement, median of three | Initial preparation | Prepared reopen |
| --- | ---: | ---: |
| Field catalog request | 10.49 s | 1.61 s |
| Field request after catalog to first stress paint | 2.30 s | 2.84 s |
| Catalog request through first stress paint | 12.80 s | 4.54 s |
| Peak RSS reported for the companion command | 1,372 MiB | 416 MiB |
| Sampled staging and local cache high-water mark | 1,333 MiB | 684 MiB |

The companion memory measurement excludes Chromium and the independent
fingerprint process. Disk sampling covers the companion's temporary directory
and the isolated local cache, including prepared geometry and excluding the
source PMA. The brake's prepared result entry occupied 588 MiB and took 0.57 s
median to write. The archive checksum, numerical fingerprint, screenshot
checksum and rendered resource hashes matched in each pair.

To repeat the comparison, use a fresh `XDG_CACHE_HOME`, open and close the
[Chromium launcher](../LINUX_VIEWER_SPIKE.md) to seed geometry, and run the
[result capture](../LINUX_RESULT_REFERENCE_CAPTURE.md) twice with the same
cache and different output directories. Set `PLAYWRIGHT_BROWSERS_PATH` to the
installed browser directory when using an isolated cache. Check
`CatalogAccess.UsedPreparedResults` on each capture.

### Large PMA web intake

The local web workspace opened the 702 MiB brake PMA with 4,592,568 model
nodes. The browser uploaded the file through Open / import. The server
prepared the geometry and result catalog before accepting the revision.
The test then selected Mises at step 1, increment 4 and deformation scale 1.

| Measurement | Software Chromium run |
| --- | ---: |
| Submit import through accepted revision | 17.68 s |
| Submit import through first usable geometry | 18.52 s |
| First stress request through scene publication | 2.06 s |
| First stress request through displayed field | 10.14 s |
| Peak web host RSS | 2.44 GiB |
| Sampled workspace disk high-water mark | 1.94 GiB |

This is one instrumented browser run after a cancelled import in the same
workspace. The memory figure covers the web host process. Disk sampling
covers workspace files, including the accepted PMA and scratch payloads.
A separate successful browser run reached first geometry in 18.54 seconds.
The selected result used 714,210 rendered nodes and 1,428,456 triangles.
Its resource hashes matched the local reference, and the retained PMA
matched the source SHA-256. The 3.07-million-node MAG120 archive also
passed the large geometry-only import path.

The browser test cancelled during validation with a cube already open. The
cube kept its revision and viewport, then Undo restored it after the
successful brake import. HTTP checks covered an oversized upload, a stale
revision and a bad checksum in a large expanded archive. Graceful shutdown
removed the pilot's working directories.

Build the workspace using the [launcher instructions](../ONLINE_PRE_POST.md).
Then run the optional browser acceptance from the repository root.

```bash
export PREPOMAX_BRAKE_PMA=/path/to/brake.pma
export PREPOMAX_BRAKE_REFERENCE=/path/to/reference.json
npm --prefix prototypes/VtkJsStreaming/src/client run test:web -- large-pma.spec.mts --project=workflows
```

`PREPOMAX_BRAKE_REFERENCE` points to the existing
[local reference capture](../LINUX_RESULT_REFERENCE_CAPTURE.md) for the same
field and scale and enables the resource comparison.

### Prepared results in the web workspace

On 2026-11-20, the local web host opened the 702 MiB brake PMA in two paired
software Chromium runs. Each side started a fresh host process and browser
context. Both sides uploaded the same archive. The first import verified and
prepared the binary result index. Its paired reopen reused the verified disk
entry after the host had removed the old workspace. Every timed import followed
a cancelled upload.

| Measurement, median of two pairs | Initial import | Reopen with prepared results |
| --- | ---: | ---: |
| Result preparation during import | 7.60 s | 0.84 s |
| Submit import through accepted revision | 17.01 s | 10.40 s |
| Submit import through usable geometry | 17.85 s | 11.27 s |
| Peak web host RSS | 2.37 GiB | 2.41 GiB |

Result preparation includes archive identity verification and any snapshot,
index load, or cache write reported by the result session. The prepared
reopens preserved the 588 MiB cache file across host shutdown and reused it
without replacing it. Every run displayed deformed Mises with the same
coordinates, connectivity, source IDs and scalar resource hashes as the
local reference.

A separate prepared run used headed Chromium with the physical Intel RPL-S
GPU. Both browser configurations used a 1440×960 viewport, with 35 resources
totalling 35.42 MiB for the result scene.

| First deformed stress view | Software Chromium, median of two prepared runs | Intel GPU, one prepared run |
| --- | ---: | ---: |
| Field request through displayed result | 10.02 s | 2.21 s |
| Scene publication to last resource response | 7.65 s | 0.38 s |
| Last resource response to settled frame | 0.36 s | 0.52 s |

Resource delivery overlaps verification, decoding and incremental drawing.
These measurements mark milestones in that pipeline. Independent CPU decode
and GPU draw timings remain open.

Run the [large PMA browser acceptance](#large-pma-web-intake) twice with the
same fresh `XDG_CACHE_HOME` and `PLAYWRIGHT_BROWSERS_PATH` set to the installed
browser directory. Set `PREPOMAX_BRAKE_EXPECT_PREPARED=0` on the first run and
`PREPOMAX_BRAKE_EXPECT_PREPARED=1` on the second. Set
`PREPOMAX_BRAKE_HARDWARE=1` for a headed run against the physical GPU.

### Rust result-worker pilot

On 2026-11-20, the standalone Rust worker and the C# characterization runner
opened the same verified `results.bin` and surface-node map. Each process
scanned all field records to build a raw catalog, then read the selected
stress and displacement records to compute Mises and U1/U2/U3 on the exterior.
The brake selection used step 1, increment 4 at time 1.

| Brake worker measurement | C# | Rust |
| --- | ---: | ---: |
| Wall time, median of five | 2.25 s | 1.35 s |
| Peak RSS, median of five | 86.6 MiB | 37.5 MiB |

The two Release builds ran in alternating order with fresh processes and
locally cached input files. Times include process startup, disk reads and the
compact JSON report. Each worker uses the same 519.2 MiB result payload and
5.45 MiB node map. Both read those files in place. The report contains the
record index and a digest of the numerical output. The comparison ends at
the worker process boundary.

The complete raw catalogs matched, including all 16 brake records and their
offsets, component order, step and time. The SHA-256 over node IDs and Mises,
U1, U2 and U3 values matched the production C# oracle for all 714,210 surface
nodes. The indexed cube also matched. `rust-anything` 2.1.0 recorded the two
C# CLI cases and replayed both successfully against the Rust executable.

C# still verifies the PMA, reads the mesh and history, and builds the node map
used by the pilot. Staging the brake inputs and running the production oracle
took 8.82 s with 1.42 GiB peak RSS in one run. Production integration and
browser timing have separate acceptance checks.

```bash
dotnet build portable/tests/MeshIO.Characterization -c Release
cargo build --locked --release --manifest-path prototypes/RustResultWorker/Cargo.toml
meshio=portable/tests/MeshIO.Characterization/bin/Release/net10.0/MeshIO.Characterization
"$meshio" --stage-result-pilot /path/to/brake.pma /path/to/new-staged-brake 1 4
python3 scripts/benchmark-rust-results.py "$meshio" \
  prototypes/RustResultWorker/target/release/prepomax-result-worker /path/to/new-staged-brake
```

Pass `--rust-anything /path/to/rust-anything` to record and replay the same cases.
Use `--write-binary-result-project /path/to/new-cube.pma` on the characterization
runner to generate the cube, then stage it with step 1 and increment 1.

### Integrated Rust field transfer

The local read-only companion can opt into Rust for Mises on a fresh,
projectable binary index. C# verifies the archive, builds the catalog,
validates mesh and history, and chooses the field records and surface nodes.
The verifier obtains units from the original field metadata. Rust reads the
same indexed payload in place and returns actual values to the existing scene
exporter. Prepared result reopens, other components and full-model fingerprints
use the regular C# reader.

On the brake, each worker call transferred a 5.45 MiB node map and a
13.62 MiB response containing node IDs, Mises and U1/U2/U3. These private
files are removed when the selection completes or is cancelled. The host
checks the response size, framing, node order and finite values. An unavailable
worker, a timeout or rejected output falls back to the C# selection path.

Three paired software Chromium runs used the same prepared geometry and
fresh result caches. Each displayed the same deformed Mises frame. Each pair
used independent companion and browser processes and alternated launch order.

| Measurement, median of three | C# selection | Rust selection |
| --- | ---: | ---: |
| Selected-field decode and transfer into C# | 410 ms | 319 ms |
| Field request through renderer publication | 1.43 s | 1.43 s |
| Field request through browser paint | 2.25 s | 2.34 s |
| Catalog request through first stress paint | 12.74 s | 12.77 s |
| Peak RSS reported by the companion command | 1.34 GiB | 1.34 GiB |

All three pairs had matching renderer resource hashes, screenshots and full
Mises fingerprints. The Rust path saved time in selected-field processing
in each pair. The full result path showed no repeatable time savings.
The companion keeps this integration opt-in.

To reproduce, build the worker and companion and seed the same prepared
geometry in two isolated `XDG_CACHE_HOME` directories. Leave the result
caches empty. Run the [result capture](../LINUX_RESULT_REFERENCE_CAPTURE.md)
with Mises, step 1, increment 4, time 1 and scale 1. Use
`PREPOMAX_EXPERIMENTAL_RESULT_WORKER=/absolute/path/to/prepomax-result-worker`
on the worker side. Check `ResultAccess.RustWorker.Used` and compare
`RenderedResources` and `ResultFingerprint`.

## Regression checks

The Linux portable solution built and all seven portable characterization
suites passed (6,859 checks). The HTTP browser workspace suite also passed,
including its existing solver-result attachment and renderer resource checks.

For the read-only startup and mesh-stream changes, the portable solution built
again. All 3,840 mesh I/O checks, the Chromium viewer test, editable field and
project-switch tests and the web workspace HTTP suite passed. A targeted probe
showed that the editable path rejects a rechecksummed deck mismatch. Both
modes rejected a bad deck checksum and a malformed external mesh.

With topology reuse, all 3,844 mesh I/O checks passed. These include byte-exact
scene exports at zero, positive and negative deformation scales and the
metadata-only fallback when topology exceeds the admission budget.
The renderer field workflow passed with both binary and FRD fixtures, and the
browser workspace HTTP suite passed.

For scalar-only updates, 71 renderer tests passed on .NET 8, 107 client unit
tests passed, and all 11 Playwright web workflows and 3,844 mesh I/O checks
passed. The workspace test verified that a field change keeps the same canvas
and fetches one scalar resource for the cube. Transport checks covered
replacement on scale or displacement-frame changes and exact nodal values.

The prepared surface characterization passed on the multipart fixture. It
covered a cold open and reuse, rebuild after a corrupt cache entry, and
invalidation when the source archive changes. The Chromium viewer smoke test
passed through first render, reload, camera controls, resize and shutdown.
All 3,844 mesh I/O checks passed, and the result-reference harness captured
the cube's Mises field and its numerical fingerprint.

For surface-only fields, all 4,184 mesh I/O checks passed. These cover exact
scene bytes for raw and derived components, positive and negative deformation,
full-model fingerprints and fallback validation for unusual values. The
renderer field workflow passed with both FRD and binary results in editable
and read-only modes.

For prepared results, all 4,204 mesh I/O checks passed. A fresh reader
reproduced the catalog, deformed scene bytes and full-result fingerprint.
The checks cover changed archive content, corrupt cache bytes, interrupted
staging, a concurrent writer, a reader held open across replacement and a
smaller session budget.

For large-PMA web intake, the portable solution and production browser client
built. All 4,204 mesh I/O checks, 107 client tests, the HTTP acceptance and
11 ordinary browser workflows passed. The separate large-brake browser test
passed with the reference resource comparison enabled.

The opt-in worker suite passed 4,220 mesh I/O checks. It exercised exact scene
exports at zero, positive and negative deformation scales, unusable worker
responses, a missing executable, and cancellation with private file cleanup.

For prepared web reopens, 4,214 mesh I/O checks, the HTTP acceptance and all
11 ordinary browser workflows passed. The large-brake acceptance passed in
both restart pairs and on the physical GPU.
