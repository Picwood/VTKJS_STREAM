using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using CaeGlobals;
using CaeMesh;
using CaeModel;
using CaeResults;
using PrePoMax.Application;
using PrePoMax.Persistence;

internal static class M12FatigueChecks
{
    public static void Run(Action<bool, string> check)
    {
        // 1. Fatigue backend validation & setup rules
        var defaultSetup = FatigueSetup.CreateDefault();
        check(defaultSetup.Validate(requireModelContext: false).Length == 0, "M12 default setup is valid");

        var legacySn = FatigueSnCurveSetup.CreateDefault();
        legacySn.CalculationBackend = "FATLAB Runtime";
        check(FatigueBackends.Validate(legacySn).Any(e => e.Contains("interactive Windows application", StringComparison.OrdinalIgnoreCase)),
            "M12 refuses retired FATLAB Runtime backend");

        var fatlabFindley = FatigueSnCurveSetup.CreateDefault();
        fatlabFindley.CalculationBackend = FatigueBackends.FatlabOctave;
        fatlabFindley.FatigueStress = "Critical plane";
        fatlabFindley.MultiaxialCriterion = "Findley";
        check(FatigueBackends.Validate(fatlabFindley).Any(e => e.Contains("Normal stress or Modified shear", StringComparison.OrdinalIgnoreCase)),
            "M12 refuses unsupported FATLAB Findley criterion");

        var fatlabRainflowHalf = FatigueSnCurveSetup.CreateDefault();
        fatlabRainflowHalf.CalculationBackend = FatigueBackends.FatlabOctave;
        fatlabRainflowHalf.CycleCounter = "Rainflow half";
        check(FatigueBackends.Validate(fatlabRainflowHalf).Any(e => e.Contains("MEX", StringComparison.OrdinalIgnoreCase)),
            "M12 refuses Rainflow half on FATLAB (Octave)");

        // 2. Unit load case relationship validation (Linear, Bilinear, Nonlinear, Variable/Brake)
        var bilinearBad = FatigueSetup.CreateDefault();
        bilinearBad.Model.UnitLoadCases =
        [
            new FatigueUnitLoadCaseSetup { LoadName = "Fx", StressFileKind = "positive", LoadValue = -10, ResultStep = 1 },
            new FatigueUnitLoadCaseSetup { LoadName = "Fx", StressFileKind = "negative", LoadValue = 10, ResultStep = 2 },
        ];
        check(bilinearBad.Validate(requireModelContext: false).Length >= 2, "M12 bilinear requires signed positive/negative reference loads");

        var bilinearGood = FatigueSetup.CreateDefault();
        bilinearGood.Model.UnitLoadCases =
        [
            new FatigueUnitLoadCaseSetup { LoadName = "Fx", StressFileKind = "positive", LoadValue = 10, ResultStep = 1 },
            new FatigueUnitLoadCaseSetup { LoadName = "Fx", StressFileKind = "negative", LoadValue = -10, ResultStep = 2 },
        ];
        check(bilinearGood.Validate(requireModelContext: false).Length == 0, "M12 valid bilinear ULC passes validation");

        var nonlinearOnePoint = FatigueSetup.CreateDefault();
        nonlinearOnePoint.Model.UnitLoadCases =
        [
            new FatigueUnitLoadCaseSetup { LoadName = "Fx", StressFileKind = "nonlinear", LoadValue = 10, ResultStep = 1 },
        ];
        check(nonlinearOnePoint.Validate(requireModelContext: false).Any(e => e.Contains("two", StringComparison.OrdinalIgnoreCase)),
            "M12 nonlinear ULC requires at least two points");

        // 3. Survival probability Acklam inverse normal CDF & Ps/Std shift
        double z977 = FatigueSnCurveSetup.InverseNormalCdf(0.977);
        check(Math.Abs(z977 - 1.9953933101678246) < 1e-6, "M12 Acklam inverseNormalCdf(0.977)");
        check(Math.Abs(FatigueSnCurveSetup.InverseNormalCdf(0.5)) < 1e-12, "M12 Acklam inverseNormalCdf(0.5) == 0");

        var snShift = FatigueSnCurveSetup.CreateDefault();
        snShift.Ds1 = 100; snShift.N1 = 2e6; snShift.N2 = 1e7; snShift.M1 = 3; snShift.Gf = 1.0;
        snShift.Ps = 97.7; snShift.Std = 0.2;
        check(Math.Abs(FatigueSnCurveSetup.SurvivalShiftFactor(snShift.M1, snShift.Ps, snShift.Std) - 1.0) < 1e-12, "M12 Ps=97.7% shift factor is unity");
        double ds1At977 = snShift.EffectiveDs1();
        snShift.Ps = 50.0;
        double shift50 = FatigueSnCurveSetup.SurvivalShiftFactor(snShift.M1, snShift.Ps, snShift.Std);
        double expectedShift50 = Math.Pow(10.0, z977 * 0.2 / 3.0);
        check(Math.Abs(shift50 - expectedShift50) < 1e-9, "M12 Ps=50% survival shift matches upstream formula");
        check(snShift.EffectiveDs1() > ds1At977, "M12 lower survival probability raises effective ds1");

        // 4. Load history CSV parsing (comma, semicolon, whitespace, n,<reps>) & invalid refusals
        var csv = FatigueLoadSignalTools.ParseLoadHistoryCsv(
            "n,250\nTime,Fx,Fy\ns,kN,kN\n0,0,0\n0.25,10,-5\n0.5,0,0\n0.75,-10,5\n1.0,0,0\n");
        check(Math.Abs(csv.Repetitions - 250) < 1e-12 && csv.ComponentNames.SequenceEqual(["Fx", "Fy"]) && csv.Time.Length == 5,
            "M12 CSV parser reads repetitions, headers, units, and multi-column signals");

        var semiCsv = FatigueLoadSignalTools.ParseLoadHistoryCsv("0;1\n0.5;2\n1.0;-1\n");
        check(semiCsv.ComponentNames.Length == 1 && Math.Abs(semiCsv.Columns[0][1] - 2.0) < 1e-12,
            "M12 CSV parser supports semicolon delimiter without header");

        bool threwEmpty = false;
        try { FatigueLoadSignalTools.ParseLoadHistoryCsv("   "); } catch (ArgumentException) { threwEmpty = true; }
        check(threwEmpty, "M12 refuses empty CSV load history");

        bool threwBackTime = false;
        try { FatigueLoadSignalTools.ParseLoadHistoryCsv("Time,Fx\n0,0\n1.0,5\n0.5,2\n"); } catch (ArgumentException) { threwBackTime = true; }
        check(threwBackTime, "M12 refuses non-monotonic decreasing timestamps");

        bool threwNan = false;
        try { FatigueLoadSignalTools.ParseLoadHistoryCsv("Time,Fx\n0,0\n1.0,NaN\n"); } catch (ArgumentException) { threwNan = true; }
        check(threwNan, "M12 refuses NaN values in load CSV");

        // 5. Load reduction (Turning points, Race track, DEL) & Radix-2 FFT peak detection
        int nPts = 256;
        double[] tArr = new double[nPts];
        double[] sigArr = new double[nPts];
        for (int i = 0; i < nPts; i++)
        {
            tArr[i] = i / 64.0; // fs = 64 Hz, duration = 255/64 s
            sigArr[i] = 10.0 * Math.Sin(2.0 * Math.PI * 4.0 * tArr[i]) + 0.3 * Math.Sin(2.0 * Math.PI * 12.0 * tArr[i]);
        }
        FatigueLoadSignalTools.ApplyReductionWithTime(tArr, sigArr, "All turning points", 4, 1, out double[] tpT, out double[] tpV);
        check(tpT.Length > 2 && tpT.Length < nPts && tpT.Length == tpV.Length, "M12 turning point reduction shrinks signal");

        FatigueLoadSignalTools.ApplyReductionWithTime(tArr, sigArr, "Race track filter 10%", 4, 1, out double[] rtT, out double[] rtV);
        check(rtT.Length >= 2 && rtT.Length <= tpT.Length, "M12 race track filter preserves major cycles");

        FatigueLoadSignalTools.ApplyReductionWithTime(tArr, sigArr, "Single cycle DEL", 4, 1, out double[] delT, out double[] delV);
        check(delT.Length == 3 && delV.Length == 3 && (delV[1] - delV[0]) > 15.0, "M12 DEL produces equivalent single cycle");

        FatigueLoadSignalTools.ComputeFftSpectrum(tArr, sigArr, out double[] freqs, out double[] amps);
        check(freqs.Length > 10 && freqs.Length == amps.Length, "M12 FFT produces valid frequency bins");
        int peakIdx = 1;
        for (int i = 2; i < amps.Length; i++) if (amps[i] > amps[peakIdx]) peakIdx = i;
        check(Math.Abs(freqs[peakIdx] - 4.0) < 0.3, $"M12 FFT detects dominant 4 Hz sine peak (got {freqs[peakIdx]:F2} Hz)");

        // 6. Durable owner-scoped S-N curve store (presets, CRUD, isolation, restart)
        string root = Path.Combine(Path.GetTempPath(), "prepomax-m12-check-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            Guid alice = Guid.NewGuid();
            Guid bob = Guid.NewGuid();
            var snOpts = new DurableStorageOptions { StorageRoot = Path.Combine(root, "sn-db") };
            var snStore = new DurableFatigueSnCurveStore(snOpts);
            var aliceDefaults = snStore.List(alice);
            check(aliceDefaults.Length >= 6 && aliceDefaults.Any(c => c.Name == "Steel S355 (FKM)") && aliceDefaults.Any(c => c.Name == "Aluminum 7075-T6"),
                "M12 S-N curve store seeds 6 built-in presets");

            var custom = FatigueSnCurveSetup.CreateDefault();
            custom.Name = "Ti-6Al-4V Forged";
            custom.Ds1 = 420; custom.M1 = 5; custom.M2 = 9; custom.Ps = 95;
            snStore.Upsert(alice, custom);
            check(snStore.List(alice).Any(c => c.Name == "Ti-6Al-4V Forged" && Math.Abs(c.Ds1 - 420) < 1e-9),
                "M12 S-N curve store persists custom curve for Alice");
            check(!snStore.List(bob).Any(c => c.Name == "Ti-6Al-4V Forged"),
                "M12 S-N curve store isolates Bob from Alice's custom curve");

            // Restart durability
            var reopenedStore = new DurableFatigueSnCurveStore(snOpts);
            check(reopenedStore.List(alice).Any(c => c.Name == "Ti-6Al-4V Forged"),
                "M12 S-N curve store survives restart");

            bool refusedDefaultDelete = false;
            try { reopenedStore.Delete(alice, "Default"); } catch (ArgumentException) { refusedDefaultDelete = true; }
            check(refusedDefaultDelete, "M12 S-N curve store refuses deleting Default curve");

            reopenedStore.Delete(alice, "Ti-6Al-4V Forged");
            check(!reopenedStore.List(alice).Any(c => c.Name == "Ti-6Al-4V Forged"),
                "M12 S-N curve store deletes custom curve cleanly");

            // 7. Relocatable portable fatigue package export, per-part S-N map, and wrong-mesh / missing-STRESS refusal
            var model = new StaticModelWorkflow(2).Model;
            string frdFixture = Path.Combine(AppContext.BaseDirectory, "fixtures", "archive-cube.frd");
            byte[] frdBytes = File.ReadAllBytes(frdFixture);
            string pmaPath = Path.Combine(root, "cube-two-step.pma");
            StaticProjectArchive.Save(pmaPath, model, frdBytes);
            var reopenedProject = StaticProjectArchive.Open(pmaPath);

            var exportSetup = FatigueSetup.CreateDefault();
            exportSetup.Model.AnalysisName = "Cube_Two_Step";
            exportSetup.Model.ResultStep = 1;
            exportSetup.Loads.GeneratedLoads =
            [
                new FatigueGeneratedLoadSetup { Name = "Fx", Unit = "kN", Waveform = "Sinusoidal", Amplitude = 50, Mean = 0, Frequency = 1, Cycles = 2, SamplesPerSecond = 50, Repetitions = 100, ResultStep = 1 },
                new FatigueGeneratedLoadSetup { Name = "Fy", Unit = "kN", Waveform = "Sinusoidal", Amplitude = 25, Mean = 0, Frequency = 1, Cycles = 2, SamplesPerSecond = 50, Repetitions = 200, ResultStep = 2 },
            ];
            exportSetup.Loads.LoadCases =
            [
                new FatigueLoadCaseSetup { Name = "LC1", Repetitions = 100, ResultStep = 1 },
                new FatigueLoadCaseSetup { Name = "LC2", Repetitions = 200, ResultStep = 2 },
            ];
            exportSetup.Loads.Components =
            [
                new FatigueLoadComponentSetup { Name = "Fx", Unit = "kN" },
                new FatigueLoadComponentSetup { Name = "Fy", Unit = "kN" },
            ];
            exportSetup.Model.UnitLoadCases =
            [
                new FatigueUnitLoadCaseSetup { LoadName = "Fx", LoadValue = 1, ResultStep = 1 },
                new FatigueUnitLoadCaseSetup { LoadName = "Fy", LoadValue = 1, ResultStep = 2 },
            ];

            // Assign a custom per-part S-N override to verify node_sn_ids.bin export
            var rawResults = ProjectResults.ReadRaw(reopenedProject);
            string firstPart = rawResults.Mesh!.Parts.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).First();
            exportSetup.Model.PartSnCurves[firstPart] = "Aluminum 6061-T6";

            string pkgDir = Path.Combine(root, "portable-pkg");
            var exported = ProjectFatigueExporter.ExportPackageDirectory(
                reopenedProject,
                exportSetup,
                pkgDir,
                ownerSnCurveDatabase: reopenedStore.List(alice));

            check(exported.ExportedSteps.SequenceEqual([1, 2]), "M12 exported both result steps 1 and 2");
            check(File.Exists(exported.HandoffFileName) && File.Exists(exported.PackageManifestFileName) && File.Exists(exported.RunScriptFileName),
                "M12 package contains handoff JSON, manifest, and shell runner script");
            check(File.Exists(Path.Combine(pkgDir, "prepomax_fatigue_cuda_runner.py")),
                "M12 package bundles upstream Python fatigue runner");
            check(File.Exists(Path.Combine(pkgDir, "model", "node_sn_ids.bin")),
                "M12 package writes binary node_sn_ids.bin for per-part S-N override");

            // Assert ZERO absolute paths anywhere in handoff JSON & manifest (strict relocatability)
            string handoffJson = File.ReadAllText(exported.HandoffFileName);
            string manifestJson = File.ReadAllText(exported.PackageManifestFileName);
            using (var hdoc = JsonDocument.Parse(handoffJson))
            {
                string inpRel = hdoc.RootElement.GetProperty("model").GetProperty("inpFileName").GetString()!;
                string frdRel = hdoc.RootElement.GetProperty("model").GetProperty("frdFileName").GetString()!;
                string loadsRel = hdoc.RootElement.GetProperty("loads").GetProperty("loadsFileName").GetString()!;
                string mapRel = hdoc.RootElement.GetProperty("model").GetProperty("nodeSnMapFile").GetString()!;
                check(!Path.IsPathRooted(inpRel) && !inpRel.Contains(root, StringComparison.OrdinalIgnoreCase), "M12 handoff INP path is package-relative");
                check(!Path.IsPathRooted(frdRel) && !frdRel.Contains(root, StringComparison.OrdinalIgnoreCase), "M12 handoff FRD path is package-relative");
                check(!Path.IsPathRooted(loadsRel) && !loadsRel.Contains(root, StringComparison.OrdinalIgnoreCase), "M12 handoff loads path is package-relative");
                check(!Path.IsPathRooted(mapRel) && mapRel == "model/node_sn_ids.bin", "M12 handoff nodeSnMapFile is package-relative");
                var caseFiles = hdoc.RootElement.GetProperty("loads").GetProperty("caseFiles");
                check(caseFiles.GetArrayLength() == 2, "M12 handoff writes 2 independent load case entries");
                foreach (var cf in caseFiles.EnumerateArray())
                {
                    string cLoad = cf.GetProperty("loadsFileName").GetString()!;
                    string cStress = cf.GetProperty("stressFileName").GetString()!;
                    check(!Path.IsPathRooted(cLoad) && !Path.IsPathRooted(cStress), "M12 load case paths are package-relative");
                }
            }
            check(!manifestJson.Contains(root, StringComparison.OrdinalIgnoreCase), "M12 manifest contains no absolute host paths");

            // Pack to ZIP and inspect entries
            byte[] zipBytes = ProjectFatigueExporter.PackDirectoryToZipBytes(pkgDir);
            using (var zip = new ZipArchive(new MemoryStream(zipBytes), ZipArchiveMode.Read))
            {
                var names = zip.Entries.Select(e => e.FullName).ToHashSet(StringComparer.Ordinal);
                check(names.Contains("prepomax_fatigue_handoff.json") &&
                      names.Contains("package_manifest.json") &&
                      names.Contains("prepomax_fatigue_cuda_runner.py") &&
                      names.Contains("run_prepomax_fatigue_package.sh") &&
                      names.Contains("model/node_sn_ids.bin"),
                    "M12 ZIP archive contains full relocatable fatigue package");
            }

            // 8. Wrong-mesh refusal (perturb a node coordinate beyond Frd tolerance -> InvalidDataException)
            var perturbedModel = new StaticModelWorkflow(2).Model;
            var firstNodeKey = perturbedModel.Mesh.Nodes.Keys.First();
            var shiftedNode = perturbedModel.Mesh.Nodes[firstNodeKey];
            shiftedNode.X += 0.25;
            perturbedModel.Mesh.Nodes[firstNodeKey] = shiftedNode;
            string badMeshPma = Path.Combine(root, "bad-mesh.pma");
            StaticProjectArchive.Save(badMeshPma, perturbedModel, frdBytes);
            var badMeshProject = StaticProjectArchive.Open(badMeshPma);
            bool refusedWrongMesh = false;
            try
            {
                ProjectFatigueExporter.ExportPackageDirectory(badMeshProject, exportSetup, Path.Combine(root, "bad-mesh-pkg"));
            }
            catch (InvalidDataException ex) when (ex.Message.Contains("not match", StringComparison.OrdinalIgnoreCase))
            {
                refusedWrongMesh = true;
            }
            check(refusedWrongMesh, "M12 refuses mismatched model/result mesh coordinates on export");

            bool refusedValidator = false;
            try
            {
                ProjectFatigueExporter.ValidateSourceMesh(perturbedModel.Mesh, rawResults.Mesh!, [firstPart]);
            }
            catch (InvalidDataException ex) when (ex.Message.Contains("does not match", StringComparison.OrdinalIgnoreCase))
            {
                refusedValidator = true;
            }
            check(refusedValidator, "M12 ValidateSourceMesh refuses mismatched node coordinates directly");

            // 9. Missing STRESS field refusal (project with no FRD results)
            string noResPma = Path.Combine(root, "no-res.pma");
            StaticProjectArchive.Save(noResPma, model);
            var noResProject = StaticProjectArchive.Open(noResPma);
            bool refusedMissingResults = false;
            try
            {
                ProjectFatigueExporter.ExportPackageDirectory(noResProject, exportSetup, Path.Combine(root, "no-res-pkg"));
            }
            catch (InvalidDataException ex) when (ex.Message.Contains("stress result", StringComparison.OrdinalIgnoreCase))
            {
                refusedMissingResults = true;
            }
            check(refusedMissingResults, "M12 refuses fatigue export when STRESS results are missing");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }
}
