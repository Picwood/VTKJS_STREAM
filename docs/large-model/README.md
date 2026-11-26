# Large-model capacity and delivery

Draft acceptance targets, 2026-11-19. This work supports the browser pre- and
post-processing workflow in the [Prepomac roadmap](../PREPOMAC_IMPLEMENTATION_ROADMAP.md).
The first user-visible deliverable is opening a real multi-million-node project
and inspecting stress and deformation with bounded memory. Editing and exporting
large models have their own acceptance tests. The workflow uses external CalculiX.

## Qualification fixtures

| Fixture | Role | Evidence and availability |
| --- | --- | --- |
| MAG120 brake geometry, 3,069,296 nodes, 693,174 elements, 14 parts | Available real fixture for cold geometry, first view, selecting a part, navigation, then edits and deck export | `scripts/MAG120-BENDING-BRAKE-V2.pma` in this checkout, about 115 MiB compressed and 370 MiB expanded, with model data |
| Brake project with results, 4,592,568 nodes and 960,847 quadratic elements | Real qualification for stress and deformed view, including numerical comparison with the existing reader | [Recorded project and results](../LINUX_PMX_CONVERSION.md#supplied-project-evidence). The converted archive is in the local `~/.cache/prepomax/wayland-acceptance/` acceptance cache |
| Generated multi-frame FRD | Repeatable ingestion and memory comparison | `scripts/generate-frd-profile-fixture.py` creates a 65,536-node mesh and 80 static stress records by default. Use other sizes to distinguish scaling with mesh size from scaling with frame count |
| Existing analytic, sparse-node and multi-step fixtures | Numerical and format regressions | [FRD evidence and fixtures](../FRD_IMPORT_EVIDENCE.md), [Prepomac parity tests](../PREPOMAC_PARITY_TESTS.md) |

For storage sizing, 5 million nodes × 100 frames × nine 32-bit nodal values
(six stress and three displacement) is 18 GB of raw values before compression,
mesh data or FRD text overhead. Treat this as a sizing example. Size import
quotas from actual input bytes, expanded bytes and available working storage.

## Implementation order

| Work | Completion evidence | State |
| --- | --- | --- |
| Capacity baseline and initial FRD reader change | Reproducible before/after timings, peak working set and matching raw result checksum. Real geometry scene baseline with its own timing and memory measurement | Complete. See [first measurements](BASELINE.md) |
| [Disk-backed intake and result access](IMPORT_AND_RESULTS.md) | Real project and results ingest, reusable topology, bounded selected-field reads, cancellation and failure cleanup | The local web workspace opened the 702 MiB brake PMA and reused prepared results after a host restart. Multi-GiB intake and FRD indexing are open |
| [Progressive browser viewing](VIEWPORT_AND_EDITING.md#viewport) | Real brake viewport on a physical GPU, accurate picking, stress and displacement, warm field changes without geometry transfer | The prepared brake reopen and orbit met their targets at 1920×1080 on the local Intel GPU. The read-only web workspace displayed matching Mises geometry and scalars. Initial preparation, picking and browser memory have open checks |
| [Large-model authoring and export](VIEWPORT_AND_EDITING.md#editing-and-export) | Exact region edits and history, stable identity, equivalent deck output and restart/reopen on a qualified fixture | Planned |

## Initial acceptance targets

Use a single local workspace on a documented Linux reference workstation, with
SSD storage, a physical GPU and a 1920×1080 viewport. Record the CPU, RAM, GPU,
browser, runtime versions, fixture hashes, buffer budgets and cache state. Use
three fresh cold runs for the median and at least 20 warm operations for p95.
For hosted service qualification, repeat with concurrent workspaces and document
aggregate RAM, disk and browser transfer separately.

| Metric | Provisional qualification target |
| --- | --- |
| Open a qualified brake project after initial ingest | First usable geometry within 15 seconds from open on loopback |
| Change a displayed field or frame with loaded geometry | p95 within 2 seconds, including transfer and paint |
| Orbit and selection | At least 20 FPS median during orbit. Compare exact picks and region membership with the reference |
| Peak memory | At most 6 GiB combined server-process RSS for one workspace and 1 GiB each for browser JS/array buffers and estimated GPU allocation above baseline |
| Initial import and preparation | Report bytes per second, stage timings and temporary disk high-water mark. Show progress, allow cancellation and enforce configured quotas |
| Engineering correctness | Match source node and element IDs, connectivity, units and field metadata. Compare numerical values against the existing oracle and explicit fixture tolerances |

The thresholds are proposed for the brake fixtures. Review them after the first
complete run on the reference hardware. Keep cold ingest, prepared reopen,
first paint, field changes and editing as separate measurements.
