# M12 — Fatigue Analysis, Portable Packages & Controlled Execution

**Status:** Implemented and verified for Linux/Web (`in_progress` in `docs/parity/plan.json` pending live Windows/macOS desktop-oracle side-by-side comparison and real CUDA GPU / licensed MATLAB hardware qualification per `M12-T03`).

## 1. Architecture Summary

M12 brings PrePoMax's full fatigue engineering workflow into the browser workspace without modifying upstream WinForms desktop code:

| Layer | Implementation | Key Capabilities |
|---|---|---|
| **Portable FRD Exporter** | `portable/CaeResults/CaeResults.csproj` (`FrdFileWriter.cs`) | Exports displayed parts across all steps and per-step FRD stress fields (`STRESS`, `DISP`, `TOSTRAIN`, `FORC`, `CONTACT`). |
| **Portable Fatigue Domain** | `portable/PrePoMax.Application/ProjectFatigue.cs` | `FatigueSetup`, `FatigueModelSetup`, `FatigueUnitLoadCaseSetup` (`standard`, `positive`, `negative`, `nonlinear`, `variable`/`brake`), `FatigueLoadsSetup`, `FatigueSnCurveSetup` (Acklam `InverseNormalCdf` & `Ps`/`Std` shift), `FatigueLoadSignalTools` (CSV parser, turning points, race-track filter, reservoir counting, DEL, radix-2 FFT), `DurableFatigueSnCurveStore` (6 built-in presets + owner CRUD), `ProjectFatigueExporter` (strict mesh check `5e-6` rel + `1e-10` abs, relocatable `.zip` package with relative-only paths, `node_sn_ids.bin` per-part S-N maps). |
| **Bundled Numerical Engine** | `portable/PrePoMax.Web/ExternalTools/Fatigue/` | Verbatim byte-identical copy of upstream `prepomax_fatigue_cuda_runner.py` + `fatlab/` headless GNU Octave / MATLAB shims. |
| **Controlled Web Host** | `portable/PrePoMax.Web/FatigueJobManager.cs`, `Workspace.cs`, `Program.cs` | Honest backend probing (`Python CPU`, `Python CUDA`, `FATLAB (Octave)`, `FATLAB (MATLAB)`), per-project durable `fatigue-setup.json` & `fatigue-jobs.json`, managed CSV uploads, signal/FFT preview, bounded concurrent execution, live `FATIGUE_PROGRESS` tracking, controlled cancellation, explicit `CUDA unavailable -> NumPy/CPU` fallback reporting, and **preserved source `STRESS` result association** across repeated fatigue runs even while viewing `FATIGUE` contours. |
| **Browser UI** | `prototypes/VtkJsStreaming/src/client/src/fatigueEditor.ts`, `workspace.html`, `workspace.ts`, `workspace.css` | Clean 2-mode switcher (`Fields & Post` \| `Fatigue`) inside `02 Results` with 4 upstream-parity subtabs (**Loads**, **Model**, **S-N Curve**, **Run & Export**), copy-on-edit Save/Cancel bar, inline SVG Time History + FFT charts, live effective `Δσ₁`/`Δσ₂` survival-shift readout, honest backend capability badges, `.zip` relocatable package download, and 1-click **Open 3D contours** (`FATIGUE / DAMAGE`, `UR`, `LIFE`, `DSEQ`, `CP`, etc.). |

## 2. HTTP Endpoints

- `GET /api/fatigue/capabilities` — Probes Python/NumPy, CuPy/CUDA device, GNU Octave, MATLAB, and `PREPOMAX_FATLAB_DIR` honestly.
- `GET/POST/DELETE /api/fatigue/sn-curves` — Owner-scoped durable S-N curve preset library (6 built-in presets; refuses deleting `Default`).
- `GET /api/workspace/fatigue` — Fatigue overview (saved setup, preserved STRESS source, available steps, visible parts, uploaded loads, job history).
- `PUT /api/workspace/fatigue/setup` — Persists fatigue setup with strict domain validation.
- `POST /api/workspace/fatigue/loads/upload` — Validates & stores managed CSV load histories (`n,<reps>`, comma/semicolon/whitespace delimiters, monotonic finite checks).
- `POST /api/workspace/fatigue/loads/preview` — Returns original + reduced time series and radix-2 FFT spectrum.
- `GET/POST /api/workspace/fatigue/package` — Exports relocatable `.zip` package (`prepomax_fatigue_handoff.json`, `package_manifest.json`, `model/*.inp`, optional `model/node_sn_ids.bin`, `results/*.frd`, `loads/*.csv`, bundled `prepomax_fatigue_cuda_runner.py`, `fatlab/`, `run_prepomax_fatigue_package.{sh,bat}`).
- `GET/POST /api/workspace/fatigue/jobs`, `GET .../jobs/{id}`, `POST .../cancel`, `POST .../open-results`, `GET .../package` — Controlled job lifecycle, cancellation, `FATIGUE` FRD result-set attachment, and job package download.

## 3. Qualification Status (Honest M12-T03 Discipline)

| Backend | Availability on Linux Host | Qualification Status | Notes |
|---|---|---|---|
| **Python CPU (NumPy 2.3.5)** | Available | **Qualified (CPU)** | Passed all 24 upstream `FatigueBackendChecks` (`rtol=1e-9, atol=1e-10`), relocated Unicode package run, and live hosted HTTP runs. |
| **FATLAB (GNU Octave)** | Available (`octave-cli` + `FATLAB`) | **Qualified (Octave)** | Passed all 5 upstream `FatlabEngineParity` tests, `OctaveFatlabDriverIntegration`, and live hosted HTTP Octave run matching Python CPU (`1.49982011e-5` vs `1.49982001e-5`). |
| **Python CUDA (CuPy)** | Unavailable (no `cupy`/GPU) | **Unqualified (CPU fallback verified)** | Reported honestly as `fallback_cpu` (`qualified: false`); requests automatically execute on `NumPy/CPU` with explicit `cudaFallbackUsed: true` diagnostic banner. |
| **FATLAB (MATLAB)** | Unavailable (no license) | **Unqualified** | Reported honestly as `unavailable` (`qualified: false`) until run on licensed MATLAB + matching reference hardware. |
| **FATLAB Runtime** | Retired | **Explicitly Refused** | Rejected by validation with upstream guidance (`Fatlab.exe` is interactive Windows-only). |

## 4. Verification Suites

- **Upstream Oracle (`verify-fatigue-backend.py` + `PREPOMAX_FATLAB_DIR`)**: `30/30` passed (`17.36s`), bundled `prepomax_fatigue_cuda_runner.py` & `fatlab/` verified byte-identical (`cmp` / `diff -qr`).
- **`.NET` Characterization (`M12FatigueChecks.cs`)**: `5,006` checks under `en-US`, `5,006` under `LC_ALL=it_IT.UTF-8`, `4,896` under `PATH=/nonexistent`, plus `358` `CaeResults.Characterization` checks (`0` warnings/errors).
- **Client Vitest (`fatigueEditor.test.ts` + full suite)**: `40/40` files, `164/164` tests passed.
- **Live HTTP + Relocation + Octave + Restart Durability (`scripts/test-m12-fatigue.py`)**: `44/44` checks passed.
- **Chromium WebGL2 Playwright (`m12-fatigue.spec.mts`) + Regressions (`M08`–`M10` + `test-m11-plugins-mcp.py`)**: All passed; 4 M12 UI screenshots visually inspected (`Loads/FFT`, `S-N Curve`, `Run & CUDA fallback`, `3D WebGL2 FATIGUE/DAMAGE contours`).
