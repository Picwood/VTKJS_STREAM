# M12 Fatigue Analysis Verification Report (2026-12-02)

- **Milestone:** `M12` (`M12-T01`, `M12-T02`, `M12-T03`)
- **Status:** `in_progress` (all Linux/Web CPU, FATLAB Octave, portable package relocation, cancellation, source-stress preservation, CUDA-unavailable fallback, and 3D WebGL2 contour gates verified; live Windows/macOS desktop-oracle side-by-side comparison and physical CUDA GPU / licensed MATLAB runs remain open per `M12-T03`).

## Verification Matrix

| Suite | Command / Target | Result |
|---|---|---|
| Backend Build | `dotnet build portable/PrePoMax.Web/PrePoMax.Web.csproj -c Release --no-restore -m:1` | **PASS** (0 warnings, 0 errors) |
| Bundled Asset Parity | `cmp` runner + `diff -qr` `fatlab/` vs upstream `PrePoMax/ExternalTools/Fatigue/` | **PASS** (byte-identical) |
| Upstream Oracle + FATLAB Octave | `PREPOMAX_FATLAB_DIR=/home/flopipo/prepomac/FATLAB python3 macOS/verify-fatigue-backend.py` | **PASS** (`30/30` tests: 24 `FatigueBackendChecks` + 5 `FatlabEngineParity` + 1 `OctaveFatlabDriverIntegration`) |
| `.NET` Characterization (`en-US`) | `MeshIO.Characterization` (includes `M12FatigueChecks`) | **PASS** (`5,006` checks) |
| `.NET` Characterization (`it-IT`) | `LC_ALL=it_IT.UTF-8 MeshIO.Characterization` | **PASS** (`5,006` checks) |
| `.NET` Characterization (`PATH=/nonexistent`) | `PATH=/nonexistent MeshIO.Characterization` | **PASS** (`4,896` checks) |
| `CaeResults` Characterization | `CaeResults.Characterization` | **PASS** (`358` checks) |
| Client Unit Tests & Build | `npm test && npm run build` (includes `fatigueEditor.test.ts`) | **PASS** (`40/40` files, `164/164` tests) |
| Live HTTP + Relocation + Octave + Restart | `python3 scripts/test-m12-fatigue.py` | **PASS** (`44/44` checks) |
| Chromium WebGL2 E2E | Playwright `m12-fatigue.spec.mts` + `m08`–`m10` regressions + `test-m11-plugins-mcp.py` (`37/37`) | **PASS** (4 M12 screenshots visually verified) |

## Key Numerical & Parity Highlights

1. **Two-Step Independent Load Cases (`cube-two-step.inp`):**
   - Analytical reference damage (`Step 1` 5 cycles @ `Δσ = 100 MPa`, `Step 2` 10 cycles @ `Δσ = 100 MPa`, `N1 = 1e6`): `15e-6` (`1.49982001e-5` accounting for `0.99996` FRD stress).
   - Relocated Unicode package (`portable fatigue ü/run_prepomax_fatigue_package.sh --backend cpu`): `1.49982001e-5` (zero host absolute paths in JSON/manifest).
   - Hosted `Python CPU` over HTTP: `1.49982001e-5` (matches relocated package to `1e-9`).
   - Hosted `Python CUDA` while active result set is `FATIGUE`: preserved original `STRESS` result set ID, reported `cudaFallbackUsed: true`, `effectiveBackend: "NumPy/CPU"`, damage `1.49982001e-5` (exact `1e-9` match).
   - Hosted `FATLAB (Octave)` over HTTP: `1.49982011e-5` (matches Python CPU within `1e-6` relative).
2. **Controlled Operations & Isolation:**
   - Invalid CSV (non-monotonic time), missing `STRESS` results, wrong-mesh coordinates, retired `FATLAB Runtime`, and unsupported FATLAB Findley / Rainflow-half options are all explicitly refused.
   - Heavy critical-plane job cancellation transitions cleanly to `Cancelled` with `canOpenResults: false`.
   - Multi-owner isolation (Alice vs Bob) and full server restart durability verified across custom S-N curves, saved fatigue setup, fatigue job history, and opened `FATIGUE` result set.
3. **Visual Inspection (Chromium WebGL2):**
   - Verified `Loads` subtab with inline SVG Time History + FFT preview and copy-on-edit bar.
   - Verified `S-N Curve` subtab with live `Ps=50%` effective `Δσ₁`/`Δσ₂` shift readout.
   - Verified `Run & Export` subtab with honest backend status pills (`Qualified`, `CPU Fallback`, `Unavailable`) and amber `CUDA unavailable — executed on NumPy/CPU fallback.` callout.
   - Verified 1-click **Open 3D contours** rendering 3D `FATIGUE: DAMAGE` hotspot gradient on the 2-step cantilever beam while keeping `RESULTS EXPLORER` + `Fields & Post | Fatigue` scrolled cleanly to the top.
