using System.IO.Compression;
using System.Text;
using System.Text.Json;
using CaeGlobals;
using CaeMesh;
using CaeModel;
using PrePoMax.Application;
using PrePoMax.Persistence;

internal static class M08AnalysisTypesChecks
{
    private static FeModel BuildBarModel(int nx = 4, double length = 4.0)
    {
        var model = new FeModel("M08 Bar", null, false);
        model.Properties.ModelSpace = ModelSpaceEnum.ThreeD;
        var nodes = new Dictionary<int, FeNode>();
        var elements = new Dictionary<int, FeElement>();
        double dx = length / nx;
        int NodeId(int ix, int iy, int iz) => ix * 4 + iz * 2 + iy + 1;
        for (int ix = 0; ix <= nx; ix++)
        {
            double x = ix * dx;
            // Match CalculiX C3D8 local order: (0,0,0),(dx,0,0),(dx,1,0),(0,1,0),(0,0,1),(dx,0,1),(dx,1,1),(0,1,1)
            nodes[NodeId(ix, 0, 0)] = new FeNode(NodeId(ix, 0, 0), x, 0, 0);
            nodes[NodeId(ix, 1, 0)] = new FeNode(NodeId(ix, 1, 0), x, 1, 0);
            nodes[NodeId(ix, 0, 1)] = new FeNode(NodeId(ix, 0, 1), x, 0, 1);
            nodes[NodeId(ix, 1, 1)] = new FeNode(NodeId(ix, 1, 1), x, 1, 1);
        }
        for (int ix = 0; ix < nx; ix++)
        {
            int[] conn =
            [
                NodeId(ix, 0, 0), NodeId(ix + 1, 0, 0), NodeId(ix + 1, 1, 0), NodeId(ix, 1, 0),
                NodeId(ix, 0, 1), NodeId(ix + 1, 0, 1), NodeId(ix + 1, 1, 1), NodeId(ix, 1, 1)
            ];
            elements[ix + 1] = new LinearHexaElement(ix + 1, conn);
        }
        var mesh = new FeMesh(nodes, elements, MeshRepresentation.Mesh);
        mesh.NodeSets.Add("LEFT", new FeNodeSet("LEFT", [NodeId(0, 0, 0), NodeId(0, 1, 0), NodeId(0, 0, 1), NodeId(0, 1, 1)]));
        mesh.NodeSets.Add("RIGHT", new FeNodeSet("RIGHT", [NodeId(nx, 0, 0), NodeId(nx, 1, 0), NodeId(nx, 0, 1), NodeId(nx, 1, 1)]));
        mesh.NodeSets.Add("ALLNODES", new FeNodeSet("ALLNODES", nodes.Keys.Order().ToArray()));
        mesh.ElementSets.Add("SOLID", new FeElementSet("SOLID", elements.Keys.Order().ToArray()));
        mesh.ElementSets.Add("RIGHT_ELEM", new FeElementSet("RIGHT_ELEM", [nx]));
        var rightSurf = new FeSurface("RIGHT_FACE", "RIGHT");
        rightSurf.AddElementFace(FeFaceName.S4, "RIGHT_ELEM");
        mesh.Surfaces.Add(rightSurf.Name, rightSurf);
        model.SetMesh(mesh);

        var mat = new Material("STEEL");
        mat.AddProperty(new Elastic([[210000d, 0.3d, 0d]]));
        mat.AddProperty(new Density([[7.85e-9d, 0d]]));
        model.Materials.Add(mat.Name, mat);
        model.Sections.Add("SolidSec", new SolidSection("SolidSec", mat.Name, "SOLID", RegionTypeEnum.ElementSetName, 1, false));
        return model;
    }

    private static async Task<string> RunSolveAndAttach(string pmaPath, string workRoot, Action<bool, string> check, string label)
    {
        var job = ProjectService.PrepareSolve(pmaPath, workRoot, timeout: TimeSpan.FromSeconds(60));
        var run = await job.RunAsync();
        check(run.Status == ProjectSolveStatus.Succeeded && run.ArchivePath != null && File.Exists(run.ArchivePath),
            $"M08 {label}: CalculiX solve succeeded with FRD (status={run.Status}, solver={run.Solver?.Status}, err={run.Error?.Message})");
        return run.ArchivePath ?? pmaPath;
    }

    public static async Task Run(Action<bool, string> check)
    {
        string root = Path.Combine(Path.GetTempPath(), "m08-checks-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            // 1. Backward compatibility: static-only project stays below v35
            var staticModel = new StaticModelWorkflow(1).Model;
            byte[] staticMeta = StaticModelMetadata.Serialize(staticModel);
            using (var doc = JsonDocument.Parse(staticMeta))
            {
                int ver = doc.RootElement.GetProperty("Version").GetInt32();
                check(ver == 27, $"M08 schema guard: static-only project stays at metadata v27 (got v{ver})");
                check(!doc.RootElement.TryGetProperty("InitialConditions", out _),
                    "M08 schema guard: static-only JSON omits InitialConditions");
            }

            // 2. M08-T01: Temperature-dependent material tables + thermal properties + physical constants
            string basePma = Path.Combine(root, "base.pma");
            var baseModel = BuildBarModel(4, 4.0);
            baseModel.StepCollection.AddStep(new StaticStep("Static-1"));
            StaticProjectArchive.Save(basePma, baseModel);

            string matPma = Path.Combine(root, "mat.pma");
            ProjectMaterialProperties.SavePropertiesCopy(basePma, matPma, "STEEL", new MaterialPropertyBundle(
                TemperatureDependent: true,
                Elastic: [[210000, 0.3, 20], [190000, 0.31, 300]],
                Density: [[7.85e-9, 20], [7.80e-9, 300]],
                ThermalConductivity: [[50, 20], [45, 300]],
                SpecificHeat: [[460e6, 20], [480e6, 300]],
                ThermalExpansion: new ThermalExpansionData(20, [[1.2e-5, 20], [1.3e-5, 300]]),
                PlasticHardening: PlasticHardening.Isotropic,
                Plastic: [[250, 0, 20], [320, 0.05, 20], [200, 0, 300], [260, 0.05, 300]]));

            var matList = ProjectMaterialProperties.ListAll(matPma);
            check(matList.Length == 1 && matList[0].TemperatureDependent &&
                  matList[0].Elastic.Length == 2 && matList[0].ThermalConductivity.Length == 2 &&
                  matList[0].SpecificHeat.Length == 2 && matList[0].ThermalExpansion?.ZeroTemperature == 20 &&
                  matList[0].Plastic.Length == 4,
                  "M08-T01: temperature-dependent elastic/density/thermal/plastic material tables persist cleanly");

            string propsPma = Path.Combine(root, "props.pma");
            ProjectMaterialProperties.SaveModelPropertiesCopy(matPma, propsPma, -273.15, 5.670374e-8, null);
            var phys = ProjectMaterialProperties.ReadModelProperties(propsPma);
            check(phys.AbsoluteZero == -273.15 && Math.Abs((phys.StefanBoltzmann ?? 0) - 5.670374e-8) < 1e-15 && phys.NewtonGravity == null,
                "M08-T01: physical constants AbsoluteZero and StefanBoltzmann round-trip");
            string propsInp = Path.Combine(root, "props.inp");
            ProjectService.Export(propsPma, propsInp);
            string propsDeck = File.ReadAllText(propsInp);
            check(propsDeck.Contains("*Physical constants", StringComparison.OrdinalIgnoreCase) &&
                  propsDeck.Contains("Absolute zero=-273.15", StringComparison.OrdinalIgnoreCase) &&
                  propsDeck.Contains("*Conductivity", StringComparison.OrdinalIgnoreCase) &&
                  propsDeck.Contains("*Expansion", StringComparison.OrdinalIgnoreCase),
                  "M08-T01: physical constants and thermal material keywords export cleanly");

            // 3. M08-T02: Steady-state 1D heat conduction (analytic T(x) = 100*(1 - x/4))
            string htBase = Path.Combine(root, "ht-base.pma");
            var htModel = BuildBarModel(4, 4.0);
            StaticProjectArchive.Save(htBase, htModel);
            string htMat = Path.Combine(root, "ht-mat.pma");
            ProjectMaterialProperties.SavePropertiesCopy(htBase, htMat, "STEEL", new MaterialPropertyBundle(
                TemperatureDependent: false,
                Elastic: [[210000, 0.3]],
                Density: [[7.85e-9]],
                ThermalConductivity: [[50]],
                SpecificHeat: [[460e6]],
                ThermalExpansion: new ThermalExpansionData(20, [[1.2e-5]])));
            string htStep = Path.Combine(root, "ht-step.pma");
            ProjectAnalysisDefinitions.AddStepCopy(htMat, htStep, new AnalysisStepSettings("Heat-1", AnalysisStepKind.HeatTransfer, SteadyState: true));
            string htBc1 = Path.Combine(root, "ht-bc1.pma");
            ProjectAnalysisDefinitions.AddTemperatureBCCopy(htStep, htBc1, "Heat-1", "HotLeft", "LEFT", "NodeSetName", 100);
            string htBc2 = Path.Combine(root, "ht-bc2.pma");
            ProjectAnalysisDefinitions.AddTemperatureBCCopy(htBc1, htBc2, "Heat-1", "ColdRight", "RIGHT", "NodeSetName", 0);

            var caps = ProjectSolverAdapters.ProbeCapabilities();
            var ccxCap = caps.Solvers.Single(s => s.Id == ProjectSolverAdapters.CalculixId);
            var asterCap = caps.Solvers.Single(s => s.Id == ProjectSolverAdapters.CodeAsterId);
            bool ccxAvailable = ccxCap.Available && ccxCap.CanExecuteHosted;

            static string ExportDeck(string pma, string outDir, string name)
            {
                string inp = Path.Combine(outDir, name + ".inp");
                ProjectService.Export(pma, inp);
                return File.ReadAllText(inp);
            }

            // Verify schema v35 inline / v36 archive & downgrade rejection
            var htReopened = StaticProjectArchive.Open(htBc2);
            byte[] htMetaBytes = StaticModelMetadata.Serialize(htReopened.Model);
            using (var doc = JsonDocument.Parse(htMetaBytes))
            {
                check(doc.RootElement.GetProperty("Version").GetInt32() == 35, "M08 schema: thermal model serializes at inline v35");
            }
            string downgradedJson = Encoding.UTF8.GetString(htMetaBytes).Replace("\"Version\":35", "\"Version\":34");
            bool downgradeRejected = false;
            try { StaticModelMetadata.Deserialize(Encoding.UTF8.GetBytes(downgradedJson)); }
            catch (InvalidDataException) { downgradeRejected = true; }
            check(downgradeRejected, "M08 schema: v34 refuses M08 thermal step and defined fields");
            check(ExportDeck(htBc2, root, "ht-cond").Contains("*Heat transfer", StringComparison.OrdinalIgnoreCase),
                "M08-T02 heat conduction: exports *Heat transfer keyword");

            if (ccxAvailable)
            {
                string htSolved = await RunSolveAndAttach(htBc2, root, check, "steady-state heat conduction");
                var htFields = ProjectResults.List(htSolved);
                var ndtemp = htFields.FirstOrDefault(f => f.Name == "NDTEMP");
                check(ndtemp != null, "M08-T02 heat conduction: NDTEMP nodal temperature field present");
                if (ndtemp != null)
                {
                    var fp = ProjectResults.Fingerprint(htSolved, ndtemp);
                    check(Math.Abs(fp.Minimum - 0f) < 1e-3f && Math.Abs(fp.Maximum - 100f) < 1e-3f,
                        $"M08-T02 heat conduction: min={fp.Minimum:F3}, max={fp.Maximum:F3} match [0, 100]");
                    // Midplane x=2 (node 9 = NodeId(2,0,0)) must be exactly 50.0
                    var midProbe = ProjectResults.ProbeNode(htSolved, ndtemp, 9, 0);
                    check(Math.Abs(midProbe.Value - 50f) < 1e-2f,
                        $"M08-T02 heat conduction: mid-bar T(x=2)={midProbe.Value:F3} matches analytic 50.0");
                }
            }

            // 4. M08-T02: Convective film heat transfer (analytic T(L) = (100 + Bi*20)/(1+Bi), Bi = 25*4/50 = 2 -> 46.6667)
            string filmPma = Path.Combine(root, "ht-film.pma");
            ProjectAnalysisDefinitions.AddThermalLoadCopy(htBc1, filmPma, "Heat-1", new ThermalLoadSettings(
                Name: "ConvRight", Kind: ThermalLoadKind.FilmHeatTransfer, Region: "RIGHT_FACE", RegionType: "SurfaceName",
                SinkTemperature: 20, FilmCoefficient: 25));
            check(ExportDeck(filmPma, root, "ht-film").Contains("*Film", StringComparison.OrdinalIgnoreCase),
                "M08-T02 film convection: exports *Film keyword");
            if (ccxAvailable)
            {
                string filmSolved = await RunSolveAndAttach(filmPma, root, check, "convective film heat transfer");
                var filmTempField = ProjectResults.List(filmSolved).FirstOrDefault(f => f.Name == "NDTEMP");
                check(filmTempField != null, "M08-T02 film convection: NDTEMP field present");
                if (filmTempField != null)
                {
                    var rightProbe = ProjectResults.ProbeNode(filmSolved, filmTempField, 17, 0); // x = 4
                    double expectedTip = (100.0 + 2.0 * 20.0) / 3.0; // 46.6667
                    check(Math.Abs(rightProbe.Value - expectedTip) < 0.1,
                        $"M08-T02 film convection: tip T={rightProbe.Value:F3} matches analytic {expectedTip:F3}");
                }
            }

            // 5. M08-T02: Thermal-expansion stress (Static + InitialTemperature + DefinedTemperature + ThermalExpansion)
            string te1 = Path.Combine(root, "te1.pma");
            ProjectAnalysisDefinitions.AddStepCopy(htMat, te1, new AnalysisStepSettings("ThermalStress-1", AnalysisStepKind.Static));
            string te2 = Path.Combine(root, "te2.pma");
            ProjectAnalysisDefinitions.AddInitialTemperatureCopy(te1, te2, "InitT", "ALLNODES", "NodeSetName", 20);
            string te3 = Path.Combine(root, "te3.pma");
            ProjectAnalysisDefinitions.AddDefinedTemperatureCopy(te2, te3, "ThermalStress-1", "HeatUp", "ALLNODES", "NodeSetName", 120);
            string te4 = Path.Combine(root, "te4.pma");
            ProjectMaterialProperties.SavePropertiesCopy(te3, te4, "STEEL", new MaterialPropertyBundle(
                TemperatureDependent: false,
                Elastic: [[210000, 0.0]],
                Density: [[7.85e-9]],
                ThermalConductivity: [[50]],
                ThermalExpansion: new ThermalExpansionData(20, [[1.2e-5]])));
            string te5 = Path.Combine(root, "te5.pma");
            ProjectSupportEditing.AddCopy(te4, te5, "ThermalStress-1", new SupportSettings("FixLeft", "LEFT", "Fixed"));
            string teDeck = ExportDeck(te5, root, "te5");
            check(teDeck.Contains("*Initial conditions", StringComparison.OrdinalIgnoreCase) &&
                  teDeck.Contains("*Temperature", StringComparison.OrdinalIgnoreCase),
                "M08-T02 thermal expansion: exports *Initial conditions and *Temperature keywords");
            if (ccxAvailable)
            {
                string teSolved = await RunSolveAndAttach(te5, root, check, "thermal expansion (InitialTemp + DefinedTemp)");
                var teU1 = ProjectResults.List(teSolved).FirstOrDefault(f => f.Name == "DISP" && f.Component == "U1");
                check(teU1 != null, "M08-T02 thermal expansion: DISP U1 present");
                if (teU1 != null)
                {
                    var tip = ProjectResults.ProbeNode(teSolved, teU1, 17, 0);
                    double expectedU1 = 1.2e-5 * 100.0 * 4.0; // 0.0048
                    check(Math.Abs(tip.Value - expectedU1) < 1e-5,
                        $"M08-T02 thermal expansion: tip U1={tip.Value:F6} matches analytic α·ΔT·L={expectedU1:F6}");
                }
            }

            // 6. M08-T02: Coupled Temperature-Displacement step
            string ctd1 = Path.Combine(root, "ctd1.pma");
            ProjectAnalysisDefinitions.AddStepCopy(htMat, ctd1, new AnalysisStepSettings("Coupled-1", AnalysisStepKind.CoupledTempDisp, SteadyState: true));
            string ctd2 = Path.Combine(root, "ctd2.pma");
            ProjectAnalysisDefinitions.AddInitialTemperatureCopy(ctd1, ctd2, "T0", "ALLNODES", "NodeSetName", 20);
            string ctd3 = Path.Combine(root, "ctd3.pma");
            ProjectSupportEditing.AddCopy(ctd2, ctd3, "Coupled-1", new SupportSettings("FixLeft", "LEFT", "Fixed"));
            string ctd4 = Path.Combine(root, "ctd4.pma");
            ProjectAnalysisDefinitions.AddTemperatureBCCopy(ctd3, ctd4, "Coupled-1", "HotLeft", "LEFT", "NodeSetName", 120);
            string ctd5 = Path.Combine(root, "ctd5.pma");
            ProjectAnalysisDefinitions.AddTemperatureBCCopy(ctd4, ctd5, "Coupled-1", "ColdRight", "RIGHT", "NodeSetName", 20);
            check(ExportDeck(ctd5, root, "ctd5").Contains("*Coupled temperature-displacement", StringComparison.OrdinalIgnoreCase),
                "M08-T02 coupled temp-disp: exports *Coupled temperature-displacement keyword");
            if (ccxAvailable)
            {
                string ctdSolved = await RunSolveAndAttach(ctd5, root, check, "coupled temperature-displacement");
                var ctdFields = ProjectResults.List(ctdSolved);
                check(ctdFields.Any(f => f.Name == "NDTEMP") && ctdFields.Any(f => f.Name == "DISP" && f.Component == "U1"),
                    "M08-T02 coupled temp-disp: produces both NDTEMP and DISP fields");
            }

            // 7. M08-T02: Frequency modal analysis
            string freq1 = Path.Combine(root, "freq1.pma");
            ProjectAnalysisDefinitions.AddStepCopy(htMat, freq1, new AnalysisStepSettings("Modal-1", AnalysisStepKind.Frequency, NumOfFrequencies: 4));
            string freq2 = Path.Combine(root, "freq2.pma");
            ProjectSupportEditing.AddCopy(freq1, freq2, "Modal-1", new SupportSettings("CantileverFix", "LEFT", "Fixed"));
            check(ExportDeck(freq2, root, "freq2").Contains("*Frequency", StringComparison.OrdinalIgnoreCase),
                "M08-T02 frequency modal: exports *Frequency keyword");
            if (ccxAvailable)
            {
                string freqSolved = await RunSolveAndAttach(freq2, root, check, "frequency modal analysis");
                var freqFields = ProjectResults.List(freqSolved).Where(f => f.Name == "DISP" && f.Component == "U1").OrderBy(f => f.Increment).ToArray();
                check(freqFields.Length == 4 && freqFields[0].Time > 0 && freqFields[3].Time >= freqFields[0].Time,
                    $"M08-T02 frequency modal: 4 ascending eigenmodes read in ProjectResults (f1={freqFields.FirstOrDefault()?.Time:F1} Hz, f4={freqFields.LastOrDefault()?.Time:F1} Hz)");
            }

            // 8. M08-T02: Linear buckling analysis
            string buck1 = Path.Combine(root, "buck1.pma");
            ProjectAnalysisDefinitions.AddStepCopy(htMat, buck1, new AnalysisStepSettings("Buckle-1", AnalysisStepKind.Buckle, NumOfBucklingFactors: 2, Accuracy: 0.0001));
            string buck2 = Path.Combine(root, "buck2.pma");
            ProjectSupportEditing.AddCopy(buck1, buck2, "Buckle-1", new SupportSettings("BaseFix", "LEFT", "Fixed"));
            string buck3 = Path.Combine(root, "buck3.pma");
            ProjectLoads.AddCopy(buck2, buck3, "Buckle-1", "AxialComp", "RIGHT_FACE", ForceLoadCreationKind.SurfaceTraction, -1000, 0, 0);
            check(ExportDeck(buck3, root, "buck3").Contains("*Buckle", StringComparison.OrdinalIgnoreCase),
                "M08-T02 linear buckling: exports *Buckle keyword");
            if (ccxAvailable)
            {
                string buckSolved = await RunSolveAndAttach(buck3, root, check, "linear buckling analysis");
                var buckFields = ProjectResults.List(buckSolved).Where(f => f.Name == "DISP" && f.Component == "U1").ToArray();
                check(buckFields.Length >= 1 && buckFields.Any(f => f.Time > 0),
                    $"M08-T02 linear buckling: positive buckling mode read in ProjectResults (factor={buckFields.FirstOrDefault(f => f.Time > 0)?.Time:F3})");
            }

            // 9. M08-T02: Incompatible condition refusals per step type
            bool refusedTempOnStatic = false;
            try { ProjectAnalysisDefinitions.AddTemperatureBCCopy(basePma, Path.Combine(root, "bad1.pma"), "Static-1", "BadT", "LEFT", "NodeSetName", 50); }
            catch (NotSupportedException) { refusedTempOnStatic = true; }
            check(refusedTempOnStatic, "M08-T02 refusal: TemperatureBC rejected on StaticStep");

            bool refusedForceOnFreq = false;
            try { ProjectLoads.AddCopy(freq2, Path.Combine(root, "bad2.pma"), "Modal-1", "BadF", "RIGHT", ForceLoadCreationKind.ConcentratedForce, 10, 0, 0); }
            catch (NotSupportedException) { refusedForceOnFreq = true; }
            check(refusedForceOnFreq, "M08-T02 refusal: CLoad rejected on FrequencyStep");

            bool refusedFixedOnHeat = false;
            try { ProjectSupportEditing.AddCopy(htStep, Path.Combine(root, "bad3.pma"), "Heat-1", new SupportSettings("BadFix", "LEFT", "Fixed")); }
            catch (NotSupportedException) { refusedFixedOnHeat = true; }
            check(refusedFixedOnHeat, "M08-T02 refusal: FixedBC rejected on HeatTransferStep");

            bool refusedDefTempOnHeat = false;
            try { ProjectAnalysisDefinitions.AddDefinedTemperatureCopy(htStep, Path.Combine(root, "bad4.pma"), "Heat-1", "BadDT", "ALLNODES", "NodeSetName", 50); }
            catch (NotSupportedException) { refusedDefTempOnHeat = true; }
            check(refusedDefTempOnHeat, "M08-T02 refusal: DefinedTemperature rejected on HeatTransferStep");

            bool refusedThermalLoadOnStatic = false;
            try
            {
                ProjectAnalysisDefinitions.AddThermalLoadCopy(basePma, Path.Combine(root, "bad5.pma"), "Static-1",
                    new ThermalLoadSettings("BadFilm", ThermalLoadKind.FilmHeatTransfer, "RIGHT_FACE", "SurfaceName", SinkTemperature: 20, FilmCoefficient: 10));
            }
            catch (NotSupportedException) { refusedThermalLoadOnStatic = true; }
            check(refusedThermalLoadOnStatic, "M08-T02 refusal: FilmHeatTransfer rejected on StaticStep");

            // 10. M08-T03: Solver capabilities probe & Code_Aster bounded handoff
            check(ccxAvailable
                    ? ccxCap.Status == "available" && !string.IsNullOrWhiteSpace(ccxCap.Version) && ccxCap.CanExportHandoff
                    : ccxCap.Status == "blocked_unavailable" && !ccxCap.CanExecuteHosted && ccxCap.CanExportHandoff,
                $"M08-T03 solver probe: CalculiX status={ccxCap.Status} (version={ccxCap.Version ?? "none"})");
            check(!asterCap.CanExecuteHosted && (asterCap.Status == "blocked_unavailable" || asterCap.Status == "available_unqualified"),
                $"M08-T03 solver probe: Code_Aster honestly reported as {asterCap.Status} (hosted execution disabled)");

            // Build a clean linear static project for Code_Aster handoff export
            string linPma = Path.Combine(root, "lin-static.pma");
            StaticProjectArchive.Save(linPma, new StaticModelWorkflow(1).Model);
            byte[] asterZip = ProjectSolverAdapters.BuildCodeAsterHandoffZip(StaticProjectArchive.Open(linPma), "LinStatic", 1);
            using (var zip = new ZipArchive(new MemoryStream(asterZip), ZipArchiveMode.Read))
            {
                var names = zip.Entries.Select(e => e.FullName).ToHashSet();
                check(names.Contains("analysis.comm") && names.Contains("model.inp") && names.Contains("manifest.json"),
                    "M08-T03 Code_Aster handoff: ZIP contains analysis.comm, model.inp, manifest.json");
                using var reader = new StreamReader(zip.GetEntry("analysis.comm")!.Open());
                string comm = reader.ReadToEnd();
                check(comm.Contains("DEFI_MATERIAU") && comm.Contains("MECA_STATIQUE") && comm.Contains("FIN()"),
                    "M08-T03 Code_Aster handoff: analysis.comm contains valid linear-static commands");
            }
            bool asterRefusedThermal = false;
            try { ProjectSolverAdapters.BuildCodeAsterHandoffZip(StaticProjectArchive.Open(htBc2), "Thermal", 1); }
            catch (NotSupportedException) { asterRefusedThermal = true; }
            check(asterRefusedThermal, "M08-T03 Code_Aster handoff: refuses out-of-subset thermal model cleanly");

            // 11. Model tree exposes M08 nodes and analysis job children
            var tree = ProjectModelTree.Read(StaticProjectArchive.Open(htBc2), [
                new ModelTreeNode("analyses/job1", "analysis-job", "HeatRun", null, "Succeeded", true, "Succeeded · r1", "analysis-job", null, null, null, [])
            ]);
            var analysesRoot = tree.Single(n => n.Key == "analyses");
            check(analysesRoot.Creator == "analysis-job" && analysesRoot.Children.Length == 1 && analysesRoot.Children[0].Name == "HeatRun",
                "M08 tree: Analyses root exposes creator and owned job child nodes");
        }
        finally
        {
            if (Directory.Exists(root)) try { Directory.Delete(root, true); } catch { }
        }
    }
}
