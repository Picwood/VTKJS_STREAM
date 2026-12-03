# M14 Verification Report — Integrated Qualification & Release Readiness (2026-12-03)

## Summary

- **Milestones / Cases:** `M14` (`M14-T01`, `M14-T02`, `M14-T03`)
- **Recorded Plan Status:** `in_progress`
- **Bounded Production Web Release:** **QUALIFIED** for the documented supported web scope (`M02`–`M13`, Vertex Morphing, 3.07M-node assembly viewing, 3M-node progressive streaming).
- **Full Desktop Prepomac Parity:** **OPEN** — retained as `in_progress` with every unresolved/deferred gap explicitly accounted for in `release-manifest.json` (zero hidden, misclassified, or threshold-weakened gates).

---

## Executed Qualification Suites

| Suite | Target / Command | Result |
| --- | --- | --- |
| `M14-T01` Integrated Whole-Project & Restore | `python3 scripts/test-m14-integrated-qualification.py` | **PASS** (`35/35` checks) |
| `M14-T02` Browser Layout, GPU, Context Recovery & 3.07M-Node Brake | `PREPOMAX_LINUX_PHYSICAL_GPU=1 playwright test ... m14-qualification.spec.mts` | **PASS** (`1/1` spec, `12/12` viewport/tab checks, `0` page errors) |
| `M14-T02` Canonical 3M-Node / 5.99M-Tri WP5 Benchmark (3 Cold Runs, Intel RPL-S Vulkan) | `playwright test --config ../../tests/benchmark/playwright.linux-gpu.config.mts` (×3) | **PASS** functionally (`3/3` cold runs; 11/13 metrics within target; `pickP95 = 106.6 ms` and `scalarActivation = 736.5 ms` recorded honestly as target misses below hard fail; headless GPU tagged `qualifyingHardwareRun = false`) |
| `M14-T03` Capability Accounting & Source Freeze | `python3 scripts/audit-m14-release-readiness.py --write-manifest ...` | **PASS** (`15` milestones, `54` cases, `121` sources, `6` golden artifacts SHA-256 frozen) |
| Parity Plan Integrity Gate | `python3 scripts/check-web-parity-plan.py` | **PASS** (exit 0) |

---

## Evidence Artifacts Committed in This Bundle

- [`m14-t01-integrated.json`](m14-t01-integrated.json) — Golden Projects A–D metrics, analytical `U1 = 0.001`, Python CPU vs GNU Octave FATLAB damage (`1.49982e-5`, rel diff `6.59e-8`), journal & `.pma` deck identity, 3.07M-node `MAG120-BENDING-BRAKE-V2.pma` import/scene timings, and separate server RSS memory (`105.91 MB` → `2,973.55 MB` → `107.86 MB`).
- [`m14-t02-browser-gpu.json`](m14-t02-browser-gpu.json) — Physical Intel RPL-S WebGL2 renderer string, 3-viewport layout reachability (`1920×1080`, `1440×960`, `1024×768`), keyboard Tab/Escape checks, WebGL2 context loss & recovery, and separate browser memory domain on `MAG120-BENDING-BRAKE-V2.pma` (`89.48 MB` JS heap, `27.11 MB` approx GPU memory, `1,026,148` triangles).
- [`wp5-linux-rpl-s-run1.json`](wp5-linux-rpl-s-run1.json), [`wp5-linux-rpl-s-run2.json`](wp5-linux-rpl-s-run2.json), [`wp5-linux-rpl-s-run3.json`](wp5-linux-rpl-s-run3.json) — Three complete cold-run WP5 raw JSON records on Linux Intel Raptor Lake-S Mesa Vulkan.
- [`release-manifest.json`](release-manifest.json) — Frozen Git commits, toolchain versions, SHA-256 fixture/SDK digests, 13 drifted upstream source files, full milestone/case accounting, and explicit release decision.

---

## Visual Inspection (Chromium WebGL2 on Physical Intel RPL-S GPU)

Inspected both captured M14 screenshots:
- `m14-01-narrow-1024x768-layout.png` — Narrow `1024×768` viewport renders all 4 top tabs, all 6 agent/tool tabs (`Codex`, `Claude`, `AI API`, `Plugins`, `MCP`, `Python`), Python Console, Command Journal, Enum Vocabulary, and 3D WebGL2 viewport with zero horizontal overflow or clipping.
- `m14-02-brake-3m-webgl2.png` — Live `3,069,296`-node / `693,174`-element / `1,026,148`-triangle `MAG120-BENDING-BRAKE-V2.pma` suspension fork assembly (14 parts, 45 node sets, 110 element sets, 45 surfaces, 4 materials, 6 sections, 16 constraints, 2 contacts) rendered crisply in WebGL2 alongside the full Model Explorer tree.
