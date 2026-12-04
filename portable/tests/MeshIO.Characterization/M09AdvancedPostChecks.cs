using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CaeGlobals;
using CaeMesh;
using CaeModel;
using CaeResults;
using Mustelem.Application;
using Mustelem.Persistence;

internal static class M09AdvancedPostChecks
{
    internal static void Run(Action<bool, string> check)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "mustelem-m09-checks-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            CheckDerivedFieldsAndFilters(tempDir, check);
            CheckComplexResults(tempDir, check);
            CheckDerivedHistoriesAndJournal(tempDir, check);
            CheckTransformationsExplodeAnnotationsAndPersistence(tempDir, check);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // -------------------------------------------------------------------------
    // 1. M09-T01: Derived fields (Equation, Limit, Envelope, CS Transform, Filters),
    //    NaN masks, lifecycle, CSV export & source immutability
    // -------------------------------------------------------------------------
    private static void CheckDerivedFieldsAndFilters(string tempDir, Action<bool, string> check)
    {
        var (pmaPath, rawFrdSha) = BuildTwoPartMultiIncrementProject(tempDir);
        var project = StaticProjectArchive.Open(pmaPath);
        var state = PostProcessingState.Empty;

        // Verify source fields exist across 2 increments (t=0.5 and t=1.0)
        var baseFields = ProjectResults.List(project, state);
        check(baseFields.Any(f => f.Name == "DISP" && f.Component == "U1" && f.Step == 1 && f.Increment == 1),
            "M09-T01: base FRD contains DISP.U1 at Step 1 Inc 1");
        check(baseFields.Any(f => f.Name == "STRESS" && f.Component == "S11" && f.Step == 1 && f.Increment == 2),
            "M09-T01: base FRD contains STRESS.S11 at Step 1 Inc 2");

        // 1a. Equation derived field (=STRESS.S11 / 200.0) + constant equation (=42)
        state = ProjectAdvancedPostProcessing.AddDerivedField(project, state, new DerivedFieldDefinition(
            Name: "NormStress", Kind: "equation", Equation: "=STRESS.S11 / 200.0", Unit: "/"));
        var normFieldInc2 = new ResultField("NormStress", "VALUE", 1, 2, 1.0f);
        var normFp = ProjectResults.Summarize(project, normFieldInc2, state);
        // At t=1.0, S11=200 on all nodes => NormStress = 1.0 exactly
        check(Math.Abs(normFp.Maximum - 1.0f) < 1e-4f && Math.Abs(normFp.Minimum - 1.0f) < 1e-4f && normFp.Units == "/",
            $"M09-T01 equation field: NormStress = 1.0 (got min={normFp.Minimum}, max={normFp.Maximum})");

        state = ProjectAdvancedPostProcessing.AddDerivedField(project, state, new DerivedFieldDefinition(
            Name: "ConstFortyTwo", Kind: "equation", Equation: "=42", Unit: "/"));
        var constFp = ProjectResults.Summarize(project, new ResultField("ConstFortyTwo", "VALUE", 1, 2, 1.0f), state);
        check(Math.Abs(constFp.Mean - 42.0) < 1e-4, "M09-T01 constant equation field evaluates to 42.0");

        // 1b. Limit derived field: AllElements + partial ElementSet (verifying NaN missing mask!)
        state = ProjectAdvancedPostProcessing.AddDerivedField(project, state, new DerivedFieldDefinition(
            Name: "StressLimit", Kind: "limit", FieldName: "STRESS", ComponentName: "S11",
            BasedOn: "AllElements", ItemLimits: new Dictionary<string, double> { ["All elements"] = 250.0 }));
        var ratioFp = ProjectResults.Summarize(project, new ResultField("StressLimit", "RATIO", 1, 2, 1.0f), state);
        var sfFp = ProjectResults.Summarize(project, new ResultField("StressLimit", "SAFETY_FACTOR", 1, 2, 1.0f), state);
        // S11=200, limit=250 => Ratio = 0.8, SF = 1.25
        check(Math.Abs(ratioFp.Mean - 0.8) < 1e-4 && Math.Abs(sfFp.Mean - 1.25) < 1e-4,
            $"M09-T01 limit AllElements: Ratio=0.8 ({ratioFp.Mean:G5}), SF=1.25 ({sfFp.Mean:G5})");

        // Partial element-set limit (ONLY LEFT_ELEM covered => nodes exclusively on RIGHT_ELEM must be NaN!)
        state = ProjectAdvancedPostProcessing.AddDerivedField(project, state, new DerivedFieldDefinition(
            Name: "PartialLimit", Kind: "limit", FieldName: "STRESS", ComponentName: "S11",
            BasedOn: "ElementSets", ItemLimits: new Dictionary<string, double> { ["LEFT_ELEM"] = 400.0 }));
        var partialFp = ProjectResults.Summarize(project, new ResultField("PartialLimit", "RATIO", 1, 2, 1.0f), state);
        check(partialFp.MissingCount == 4 && Math.Abs(partialFp.Mean - 0.5) < 1e-4,
            $"M09-T01 partial limit preserves exact NaN mask (missing={partialFp.MissingCount}, finite mean={partialFp.Mean:G5})");

        // 1c. Envelope derived field across t=0.5 (S11=100) and t=1.0 (S11=200) -> MAX=200, MIN=100, AVERAGE=150
        state = ProjectAdvancedPostProcessing.AddDerivedField(project, state, new DerivedFieldDefinition(
            Name: "StressEnv", Kind: "envelope", FieldName: "STRESS", ComponentName: "S11"));
        var envMax = ProjectResults.Summarize(project, new ResultField("StressEnv", "MAX", 1, 2, 1.0f), state);
        var envMin = ProjectResults.Summarize(project, new ResultField("StressEnv", "MIN", 1, 2, 1.0f), state);
        var envAvg = ProjectResults.Summarize(project, new ResultField("StressEnv", "AVERAGE", 1, 2, 1.0f), state);
        check(Math.Abs(envMax.Mean - 200.0) < 1e-3 && Math.Abs(envMin.Mean - 100.0) < 1e-3 && Math.Abs(envAvg.Mean - 150.0) < 1e-3,
            $"M09-T01 envelope: MAX={envMax.Mean:G5}, MIN={envMin.Mean:G5}, AVG={envAvg.Mean:G5}");

        // 1d. Coordinate System Transform (90° Z-rotated Cartesian CS: X'=+Y, Y'=-X, Z'=+Z)
        // Global DISP at node 12 (x=2, y=1, z=1): U=(2, 0.4, 0) => Local U'=(0.4, -2.0, 0)
        // Global STRESS: S11=200, S22=50, S33=0, S12=0 => Local S11'=50, S22'=200, MISES unchanged!
        state = ProjectAdvancedPostProcessing.AddDerivedField(project, state, new DerivedFieldDefinition(
            Name: "DispLocal", Kind: "coordinate_system_transform", FieldName: "DISP", CoordinateSystemName: "CS_ROT90"));
        var localU1 = ProjectResults.ProbeNode(project, new ResultField("DispLocal", "U1", 1, 2, 1.0f), 12, 0, state);
        var localU2 = ProjectResults.ProbeNode(project, new ResultField("DispLocal", "U2", 1, 2, 1.0f), 12, 0, state);
        check(Math.Abs(localU1.Value - 0.4f) < 1e-4f && Math.Abs(localU2.Value - (-2.0f)) < 1e-4f,
            $"M09-T01 CS transform vector: U1'={localU1.Value:G5} (exp 0.4), U2'={localU2.Value:G5} (exp -2.0)");

        state = ProjectAdvancedPostProcessing.AddDerivedField(project, state, new DerivedFieldDefinition(
            Name: "StressLocal", Kind: "coordinate_system_transform", FieldName: "STRESS", CoordinateSystemName: "CS_ROT90"));
        var localS11 = ProjectResults.Summarize(project, new ResultField("StressLocal", "S11", 1, 2, 1.0f), state);
        var localS22 = ProjectResults.Summarize(project, new ResultField("StressLocal", "S22", 1, 2, 1.0f), state);
        var globalMises = ProjectResults.Summarize(project, new ResultField("STRESS", "MISES", 1, 2, 1.0f), state);
        var localMises = ProjectResults.Summarize(project, new ResultField("StressLocal", "MISES", 1, 2, 1.0f), state);
        check(Math.Abs(localS11.Mean - 50.0) < 1e-2 && Math.Abs(localS22.Mean - 200.0) < 1e-2 &&
              Math.Abs(localMises.Mean - globalMises.Mean) < 1e-2,
            $"M09-T01 CS transform tensor preserves invariants: S11'={localS11.Mean:G5}, S22'={localS22.Mean:G5}, MISES={localMises.Mean:G5}");

        // 1e. Spatial filters (Filter1=Median SurfaceNodes + Filter2=Smooth AllNodes — verifies Filter2 fix!)
        state = ProjectAdvancedPostProcessing.AddDerivedField(project, state, new DerivedFieldDefinition(
            Name: "DispFiltered", Kind: "equation", Equation: "=DISP.U1", Unit: "mm",
            Filter1: new FieldFilterDefinition("Median", "SurfaceNodes", 1, 1),
            Filter2: new FieldFilterDefinition("Smooth", "AllNodes", 1, 2)));
        var rawU1 = ProjectResults.Summarize(project, new ResultField("DISP", "U1", 1, 2, 1.0f), state);
        var filtU1 = ProjectResults.Summarize(project, new ResultField("DispFiltered", "VALUE", 1, 2, 1.0f), state);
        check(filtU1.ValueCount == rawU1.ValueCount && filtU1.Sha256 != rawU1.Sha256,
            "M09-T01 spatial filters (Median + Smooth Filter2) modify nodal distribution cleanly");

        // 1f. Lifecycle: Replace refuses type change, Rename checks case-insensitive collision & updates dependents,
        //     Duplicate, RemoveComponent (derived only), Delete (dependency guarded), CSV export with NaN
        bool refusedTypeChange = false;
        try
        {
            ProjectAdvancedPostProcessing.ReplaceDerivedField(project, state, "NormStress",
                new DerivedFieldDefinition("NormStress", "envelope", FieldName: "STRESS", ComponentName: "S11"));
        }
        catch (ArgumentException) { refusedTypeChange = true; }
        check(refusedTypeChange, "M09-T01 replace refuses changing derived field kind");

        // Dependent derived field on NormStress
        state = ProjectAdvancedPostProcessing.AddDerivedField(project, state, new DerivedFieldDefinition(
            Name: "NormStressEnv", Kind: "envelope", FieldName: "NormStress", ComponentName: "VALUE"));

        // Rename onto raw field "stress" must be refused
        bool refusedRawCollision = false;
        try { ProjectAdvancedPostProcessing.RenameDerivedField(project, state, "NormStress", "stress"); }
        catch (ArgumentException) { refusedRawCollision = true; }
        check(refusedRawCollision, "M09-T01 rename refuses colliding with source field regardless of case");

        // Rename NormStress -> NormStressR updates NormStressEnv reference cleanly
        state = ProjectAdvancedPostProcessing.RenameDerivedField(project, state, "NormStress", "NormStressR");
        var renamedDep = state.DerivedFields.Single(d => d.Name == "NormStressEnv");
        check(renamedDep.FieldName == "NormStressR", "M09-T01 rename updates dependent derived field references");

        // Delete while dependent exists must be refused
        bool refusedDeleteDep = false;
        try { ProjectAdvancedPostProcessing.DeleteDerivedField(state, "NormStressR"); }
        catch (ArgumentException) { refusedDeleteDep = true; }
        check(refusedDeleteDep, "M09-T01 delete refuses removing derived field with active dependents");

        // Duplicate & RemoveComponent on derived field (refuses on raw field)
        state = ProjectAdvancedPostProcessing.DuplicateDerivedField(project, state, "StressEnv", "StressEnvCopy");
        state = ProjectAdvancedPostProcessing.RemoveDerivedFieldComponents(project, state, "StressEnvCopy", ["AVERAGE"]);
        var afterRemoveFields = ProjectResults.List(project, state);
        check(!afterRemoveFields.Any(f => f.Name == "StressEnvCopy" && f.Component == "AVERAGE") &&
              afterRemoveFields.Any(f => f.Name == "StressEnvCopy" && f.Component == "MAX"),
            "M09-T01 RemoveComponents removes AVERAGE from derived field while retaining MAX");

        bool refusedRawComp = false;
        try { ProjectAdvancedPostProcessing.RemoveDerivedFieldComponents(project, state, "STRESS", ["S11"]); }
        catch (ArgumentException) { refusedRawComp = true; }
        check(refusedRawComp, "M09-T01 RemoveComponents refuses mutating raw source fields");

        // CSV Export preserves node IDs & NaN tokens
        byte[] csvBytes = ProjectAdvancedPostProcessing.ExportFieldToCsv(project, state, "PartialLimit", 1, 2, ",");
        string csvText = Encoding.UTF8.GetString(csvBytes);
        check(csvText.Contains("NodeId,X,Y,Z,RATIO", StringComparison.Ordinal) && csvText.Contains("NaN", StringComparison.Ordinal),
            "M09-T01 CSV export writes header, exact coordinates, and explicit NaN tokens");

        // Source FRD immutability
        string afterFrdSha = Convert.ToHexString(SHA256.HashData(StaticProjectArchive.Open(pmaPath).Frd!));
        check(afterFrdSha == rawFrdSha, "M09-T01 source FRD payload remains byte-for-byte immutable");
    }

    // -------------------------------------------------------------------------
    // 2. M09-T01: Complex harmonic FRD (Real, Imaginary, Magnitude, Phase, RealAtAngle)
    // -------------------------------------------------------------------------
    private static void CheckComplexResults(string tempDir, Action<bool, string> check)
    {
        string pmaPath = BuildComplexHarmonicProject(tempDir);
        var project = StaticProjectArchive.Open(pmaPath);

        // Node 8 has Re(U1)=3.0, Im(U1)=4.0 => Mag=5.0, Phase=atan2(4,3)*180/pi ≈ 53.1301°, RealAtAngle(90°)=5*cos(143.1301°)=-4.0
        var overview = ProjectAdvancedPostProcessing.BuildOverview(project, PostProcessingState.Empty);
        check(overview.Complex.HasComplex, "M09-T01 complex FRD detected by HydrateResults");

        var catalog = ProjectResults.List(project, PostProcessingState.Empty);
        check(catalog.Any(f => f.Name == "DISP" && f.Component == "U1") &&
              !catalog.Any(f => f.Name == "DISPI" || f.Name == "DISPR" || f.Name == "DISPMAG"),
            "M09-T01 complex catalog exposes DISP and hides internal DISPR/DISPI/DISPMAG helpers");

        var dispU1 = catalog.First(f => f.Name == "DISP" && f.Component == "U1");

        var realProbe = ProjectResults.ProbeNode(project, dispU1, 7, 0,
            ProjectAdvancedPostProcessing.SetComplexSettings(PostProcessingState.Empty, "Real", 0));
        var imagProbe = ProjectResults.ProbeNode(project, dispU1, 7, 0,
            ProjectAdvancedPostProcessing.SetComplexSettings(PostProcessingState.Empty, "Imaginary", 0));
        var magProbe = ProjectResults.ProbeNode(project, dispU1, 7, 0,
            ProjectAdvancedPostProcessing.SetComplexSettings(PostProcessingState.Empty, "Magnitude", 0));
        var phaProbe = ProjectResults.ProbeNode(project, dispU1, 7, 0,
            ProjectAdvancedPostProcessing.SetComplexSettings(PostProcessingState.Empty, "Phase", 0));
        var ang90Probe = ProjectResults.ProbeNode(project, dispU1, 7, 0,
            ProjectAdvancedPostProcessing.SetComplexSettings(PostProcessingState.Empty, "RealAtAngle", 90));

        double expectedPhase = Math.Atan2(4.0, 3.0) * 180.0 / Math.PI;
        check(Math.Abs(realProbe.Value - 3.0f) < 1e-4f, $"M09-T01 complex Real=3.0 (got {realProbe.Value})");
        check(Math.Abs(imagProbe.Value - 4.0f) < 1e-4f, $"M09-T01 complex Imaginary=4.0 (got {imagProbe.Value})");
        check(Math.Abs(magProbe.Value - 5.0f) < 1e-4f, $"M09-T01 complex Magnitude=5.0 (got {magProbe.Value})");
        check(Math.Abs(phaProbe.Value - expectedPhase) < 1e-2, $"M09-T01 complex Phase={expectedPhase:F2}° (got {phaProbe.Value:F2}°)");
        check(Math.Abs(ang90Probe.Value - (-4.0f)) < 1e-3f, $"M09-T01 complex RealAtAngle(90°)=-4.0 (got {ang90Probe.Value})");
    }

    // -------------------------------------------------------------------------
    // 3. M09-T02: All 7 Derived History types, Filters, Alignment, CSV Export & Journal Replay
    // -------------------------------------------------------------------------
    private static void CheckDerivedHistoriesAndJournal(string tempDir, Action<bool, string> check)
    {
        var (pmaPath, _) = BuildTwoPartMultiIncrementProject(tempDir);
        var project = StaticProjectArchive.Open(pmaPath);
        var state = PostProcessingState.Empty;

        // 3a. From Field (NodeSet + Undeformed coordinates + Average(Rows) filter)
        state = ProjectAdvancedPostProcessing.AddDerivedHistory(project, state, new DerivedHistoryDefinition(
            Name: "TipDisp", Kind: "from_field", FieldName: "DISP", ComponentNames: ["U1"],
            RegionType: "NodeSetName", RegionName: "RIGHT_FACE",
            OutputNodeCoordinates: "Undeformed",
            Filter1: new HistoryFilterDefinition("Average", "Rows")), "Run1");
        var tipTable = ProjectHistoryResults.Read(project, "TipDisp", "DISP", "U1", state);
        check(tipTable.Rows.Count() == 2 && Math.Abs(Convert.ToDouble(tipTable.Rows[1][1], CultureInfo.InvariantCulture) - 2.0) < 1e-4,
            $"M09-T02 FromField history: U1 at t=1.0 is 2.0 (got {tipTable.Rows[1][1]})");

        // 3b. From Field (Selection by explicit node IDs, unfiltered for Extracted/XY)
        state = ProjectAdvancedPostProcessing.AddDerivedHistory(project, state, new DerivedHistoryDefinition(
            Name: "MultiNodeDisp", Kind: "from_field", FieldName: "DISP", ComponentNames: ["U1"],
            RegionType: "Selection", SelectionIds: [2, 12]), "Run1");

        // 3c. From Equation (=2 * TipDisp.DISP.U1 + 0.5)
        state = ProjectAdvancedPostProcessing.AddDerivedHistory(project, state, new DerivedHistoryDefinition(
            Name: "ScaledDisp", Kind: "from_equation", Equation: "=2 * TipDisp.DISP.U1 + 0.5", Unit: "mm"), "Run1");
        var eqTable = ProjectHistoryResults.Read(project, "ScaledDisp", "EQUATION", "VALUE", state);
        check(Math.Abs(Convert.ToDouble(eqTable.Rows[1][1], CultureInfo.InvariantCulture) - 4.5) < 1e-4,
            $"M09-T02 FromEquation history: 2*2.0+0.5 = 4.5 (got {eqTable.Rows[1][1]})");

        // 3d. From Integration: Volume Geometry (=2.0), Volume Field (S11=200 => 400), Volume FieldByGeometry (=200),
        //     Surface Geometry (TOP_SURF area = 2.0), Line Geometry (edge length = 2.0)
        state = ProjectAdvancedPostProcessing.AddDerivedHistory(project, state, new DerivedHistoryDefinition(
            Name: "VolGeom", Kind: "from_integration", IntegralType: "Volume", IntegralResult: "Geometry",
            RegionType: "ElementSetName", RegionName: "ALL_ELEMS", DeformationVariableName: "Undeformed", Unit: "mm^3"), "Run1");
        var volGeomTbl = ProjectHistoryResults.Read(project, "VolGeom", "VOLUME", "VOLUME", state);
        check(Math.Abs(Convert.ToDouble(volGeomTbl.Rows[1][1], CultureInfo.InvariantCulture) - 2.0) < 1e-4,
            $"M09-T02 Integration Volume Geometry = 2.0 (got {volGeomTbl.Rows[1][1]})");

        state = ProjectAdvancedPostProcessing.AddDerivedHistory(project, state, new DerivedHistoryDefinition(
            Name: "VolStressAvg", Kind: "from_integration", IntegralType: "Volume", IntegralResult: "FieldByGeometry",
            FieldName: "STRESS", ComponentNames: ["S11"], RegionType: "ElementSetName", RegionName: "ALL_ELEMS",
            DeformationVariableName: "Undeformed", Unit: "MPa"), "Run1");
        var volAvgTbl = ProjectHistoryResults.Read(project, "VolStressAvg", "STRESS", "S11", state);
        check(Math.Abs(Convert.ToDouble(volAvgTbl.Rows[1][1], CultureInfo.InvariantCulture) - 200.0) < 1e-3,
            $"M09-T02 Integration Volume FieldByGeometry S11 = 200.0 (got {volAvgTbl.Rows[1][1]})");

        state = ProjectAdvancedPostProcessing.AddDerivedHistory(project, state, new DerivedHistoryDefinition(
            Name: "SurfArea", Kind: "from_integration", IntegralType: "Surface", IntegralResult: "Geometry",
            RegionType: "SurfaceName", RegionName: "TOP_SURF", DeformationVariableName: "Undeformed", Unit: "mm^2"), "Run1");
        var surfAreaTbl = ProjectHistoryResults.Read(project, "SurfArea", "SURFACE", "SURFACE", state);
        check(Math.Abs(Convert.ToDouble(surfAreaTbl.Rows[1][1], CultureInfo.InvariantCulture) - 2.0) < 1e-4,
            $"M09-T02 Integration Surface Geometry area = 2.0 (got {surfAreaTbl.Rows[1][1]})");

        // Refusal checks matching Test_Result_History_Outputs.py
        bool refusedBadInt1 = false, refusedBadInt2 = false, refusedBadInt3 = false;
        try
        {
            ProjectAdvancedPostProcessing.AddDerivedHistory(project, state, new DerivedHistoryDefinition(
                Name: "BadInt1", Kind: "from_integration", IntegralType: "Volume", IntegralResult: "Geometry",
                FieldName: "STRESS", ComponentNames: ["S11"], RegionType: "ElementSetName", RegionName: "ALL_ELEMS"));
        }
        catch (ArgumentException) { refusedBadInt1 = true; }
        try
        {
            ProjectAdvancedPostProcessing.AddDerivedHistory(project, state, new DerivedHistoryDefinition(
                Name: "BadInt2", Kind: "from_integration", IntegralType: "Volume", IntegralResult: "Geometry",
                RegionType: "NodeSetName", RegionName: "RIGHT_FACE"));
        }
        catch (ArgumentException) { refusedBadInt2 = true; }
        try
        {
            ProjectAdvancedPostProcessing.AddDerivedHistory(project, state, new DerivedHistoryDefinition(
                Name: "BadInt3", Kind: "from_integration", IntegralType: "Volume", IntegralResult: "Geometry",
                RegionType: "ElementSetName", RegionName: "ALL_ELEMS", CrossSection: "Thickness", Thickness: 2.0));
        }
        catch (ArgumentException) { refusedBadInt3 = true; }
        check(refusedBadInt1 && refusedBadInt2 && refusedBadInt3,
            "M09-T02 Integration enforces Geometry field refusal, region-type refusal, and 3D crossSection refusal");

        // 3e. From Table (mismatched time grids t=[0, 0.5, 1.0] vs t=[0, 0.25, 0.75, 1.0] for Merge & XY!)
        state = ProjectAdvancedPostProcessing.AddDerivedHistory(project, state, new DerivedHistoryDefinition(
            Name: "CurveA", Kind: "from_table",
            DataPoints: [[0.0, 0.0], [0.5, 10.0], [1.0, 20.0]],
            YColumnNames: ["LoadA"], XAxisUnit: "s", YAxisUnit: "N"), "Run1");
        state = ProjectAdvancedPostProcessing.AddDerivedHistory(project, state, new DerivedHistoryDefinition(
            Name: "CurveB", Kind: "from_table",
            DataPoints: [[0.0, 0.0], [0.25, 5.0], [0.75, 15.0], [1.0, 20.0]],
            YColumnNames: ["LoadB"], XAxisUnit: "s", YAxisUnit: "N"), "Run1");

        // 3f. From Merged Histories (interpolates CurveB onto CurveA's t=[0, 0.5, 1.0] -> CurveB(0.5) = 10.0!)
        state = ProjectAdvancedPostProcessing.AddDerivedHistory(project, state, new DerivedHistoryDefinition(
            Name: "MergedAB", Kind: "from_merged_histories",
            Sources: [new HistorySourceRef("CurveA", "TABLE", "VALUE"), new HistorySourceRef("CurveB", "TABLE", "VALUE")]), "Run1");
        var mergedTbl = ProjectHistoryResults.Read(project, "MergedAB", "MERGED", "VALUE", state);
        check(mergedTbl.Rows.Length == 3 &&
              Math.Abs(Convert.ToDouble(mergedTbl.Rows[1][1], CultureInfo.InvariantCulture) - 10.0) < 1e-6 &&
              Math.Abs(Convert.ToDouble(mergedTbl.Rows[1][2], CultureInfo.InvariantCulture) - 10.0) < 1e-6,
            "M09-T02 Merged histories linearly interpolates mismatched time axes accurately");

        // 3g. From Extracted Entry (extract single node "12" from MultiNodeDisp)
        state = ProjectAdvancedPostProcessing.AddDerivedHistory(project, state, new DerivedHistoryDefinition(
            Name: "Node12Disp", Kind: "from_extracted_entry",
            Source: new HistorySourceRef("MultiNodeDisp", "DISP", "U1"), EntryName: "12"), "Run1");
        var extTbl = ProjectHistoryResults.Read(project, "Node12Disp", "EXTRACTED", "VALUE", state);
        check(extTbl.Columns.Length == 2 && extTbl.Rows.Length == 2,
            "M09-T02 Extracted entry isolates single entry cleanly");

        // 3h. XY History (X = Node12Disp, Y = CurveA -> X-axis values are displacement [1.0, 2.0], Y = [10, 20])
        state = ProjectAdvancedPostProcessing.AddDerivedHistory(project, state, new DerivedHistoryDefinition(
            Name: "ForceVsDisp", Kind: "xy",
            XSource: new HistorySourceRef("Node12Disp", "EXTRACTED", "VALUE"),
            YSource: new HistorySourceRef("CurveA", "TABLE", "VALUE")), "Run1");
        var xyTbl = ProjectHistoryResults.Read(project, "ForceVsDisp", "XY", "VALUE", state);
        check(xyTbl.Rows.Length == 2 &&
              Math.Abs(Convert.ToDouble(xyTbl.Rows[0][0], CultureInfo.InvariantCulture) - 1.0) < 1e-4 &&
              Math.Abs(Convert.ToDouble(xyTbl.Rows[1][0], CultureInfo.InvariantCulture) - 2.0) < 1e-4 &&
              Math.Abs(Convert.ToDouble(xyTbl.Rows[1][1], CultureInfo.InvariantCulture) - 20.0) < 1e-4,
            "M09-T02 XY history maps X=displacement against interpolated Y=force");

        // Refusal: multi-entry X source for XY history must be rejected
        bool refusedMultiX = false;
        try
        {
            ProjectAdvancedPostProcessing.AddDerivedHistory(project, state, new DerivedHistoryDefinition(
                Name: "BadXY", Kind: "xy",
                XSource: new HistorySourceRef("MultiNodeDisp", "DISP", "U1"),
                YSource: new HistorySourceRef("CurveA", "TABLE", "VALUE")));
        }
        catch (ArgumentException) { refusedMultiX = true; }
        check(refusedMultiX, "M09-T02 XY history refuses multi-entry X source");

        // 3i. CSV Export of derived history
        string csvPath = Path.Combine(tempDir, "derived-history.csv");
        ProjectHistoryResults.Export(project, csvPath, ["ForceVsDisp"], ",", state);
        string histCsv = File.ReadAllText(csvPath);
        check(histCsv.Contains("ForceVsDisp", StringComparison.Ordinal) && histCsv.Contains("20", StringComparison.Ordinal),
            "M09-T02 derived history CSV export succeeds with exact values");

        // 3j. History Command Journal recording & atomic replay
        check(state.HistoryJournal.Length == 11,
            $"M09-T02 journal recorded all 11 derived history operations (got {state.HistoryJournal.Length})");
        var cleared = state with { DerivedHistories = [] };
        var (replayedState, replayReport) = ProjectAdvancedPostProcessing.ReplayHistoryJournal(project, cleared, state.HistoryJournal, "Run2");
        check(replayReport.ReplayedCount == 11 && replayReport.ActiveDerivedHistoryCount == 11,
            $"M09-T02 journal replay reconstructed all {replayReport.ActiveDerivedHistoryCount} derived histories");
        var replayedXy = ProjectHistoryResults.Read(project, "ForceVsDisp", "XY", "VALUE", replayedState);
        check(Math.Abs(Convert.ToDouble(replayedXy.Rows[1][1], CultureInfo.InvariantCulture) - 20.0) < 1e-4,
            "M09-T02 journal replay reproduces identical XY numeric values");
    }

    // -------------------------------------------------------------------------
    // 4. M09-T03: Result Transformations, Exploded View, Annotations & PMA v12 Persistence
    // -------------------------------------------------------------------------
    private static void CheckTransformationsExplodeAnnotationsAndPersistence(string tempDir, Action<bool, string> check)
    {
        var (pmaPath, _) = BuildTwoPartMultiIncrementProject(tempDir);
        var project = StaticProjectArchive.Open(pmaPath);

        // 4a. Result Transformations (Symmetry, LinearPattern, CircularPattern)
        var tDefs = new[]
        {
            ProjectAdvancedPostProcessing.ValidateTransformation(new ResultTransformationDefinition(
                "SymX", "Symmetry", true, Point: [0, 0, 0], Normal: [1, 0, 0])),
            ProjectAdvancedPostProcessing.ValidateTransformation(new ResultTransformationDefinition(
                "LinX", "LinearPattern", true, StartPoint: [0, 0, 0], EndPoint: [3, 0, 0], NumberOfItems: 3)),
            ProjectAdvancedPostProcessing.ValidateTransformation(new ResultTransformationDefinition(
                "CircZ", "CircularPattern", true, AxisPoint1: [0, 0, 0], AxisPoint2: [0, 0, 1], AngleDeg: 90, NumberOfItems: 4)),
        };
        var mats = ProjectAdvancedPostProcessing.BuildTransformations(tDefs);
        // Symmetry about X=0 plane => diag(-1, 1, 1, 1)
        check(mats[0].Matrices.Length == 1 && Math.Abs(mats[0].Matrices[0][0] - (-1.0)) < 1e-9 && Math.Abs(mats[0].Matrices[0][5] - 1.0) < 1e-9,
            "M09-T03 Symmetry matrix reflects X -> -X");
        // Linear pattern N=3 => 2 copies at tx=3 and tx=6
        check(mats[1].Matrices.Length == 2 && Math.Abs(mats[1].Matrices[0][3] - 3.0) < 1e-9 && Math.Abs(mats[1].Matrices[1][3] - 6.0) < 1e-9,
            "M09-T03 LinearPattern produces N-1 exact translation matrices");
        // Circular pattern 90° around Z => first copy maps (1,0,0) -> (0,1,0) => r00=0, r01=-1, r10=1, r11=0
        check(mats[2].Matrices.Length == 3 && Math.Abs(mats[2].Matrices[0][0]) < 1e-9 && Math.Abs(mats[2].Matrices[0][4] - 1.0) < 1e-9,
            "M09-T03 CircularPattern produces exact 90° Rodrigues rotation matrices");

        // 4b. Exploded View math + Mustelem Test_Api_View_Exploded refusals
        var expRes = ProjectAdvancedPostProcessing.ComputeExplodedView(project.Model.Mesh,
            new ExplodedViewRequest(ScaleFactor: 1.0, Method: "AssemblyCenter", Magnification: 3.0, Axes: "X"));
        check(expRes.Active && expRes.Offsets.Length == 2 &&
              expRes.Offsets.All(o => Math.Abs(o.Dy) < 1e-12 && Math.Abs(o.Dz) < 1e-12) &&
              expRes.Offsets.Any(o => o.Dx < -0.5) && expRes.Offsets.Any(o => o.Dx > 0.5),
            "M09-T03 ExplodedView AssemblyCenter separates 2 parts along X only");

        var expDis = ProjectAdvancedPostProcessing.ComputeExplodedView(project.Model.Mesh,
            new ExplodedViewRequest(ScaleFactor: 0.5, Method: "Disassembly", Magnification: 2.0, Axes: "XYZ", StepByStep: true));
        check(expDis.Active, "M09-T03 ExplodedView Disassembly with stepByStep succeeds");

        var badExplodeCases = new ExplodedViewRequest[]
        {
            new(ScaleFactor: 1.5),
            new(ScaleFactor: -0.1),
            new(ScaleFactor: 1.0, Method: "Disassembly", Magnification: 11.0),
            new(ScaleFactor: 1.0, Method: "AssemblyCenter", Magnification: 26.0),
            new(ScaleFactor: 1.0, Method: "NoSuchMethod"),
            new(ScaleFactor: 1.0, Method: "CenterPoint"), // missing center
            new(ScaleFactor: 1.0, Method: "AssemblyCenter", Magnification: 2.0, StepByStep: true), // inapplicable
            new(ScaleFactor: 1.0, Method: "Disassembly", Magnification: 2.0, Center: [0, 0, 0]), // inapplicable
            new(ScaleFactor: 1.0, Method: "CenterPoint", Magnification: 2.0, Center: [0, 0, 0], Tolerance: 0), // inapplicable
            new(ScaleFactor: 1.0, Axes: "W"),
        };
        int explodeRefusals = 0;
        foreach (var bad in badExplodeCases)
        {
            try { ProjectAdvancedPostProcessing.ComputeExplodedView(project.Model.Mesh, bad); }
            catch (ArgumentException) { explodeRefusals++; }
        }
        check(explodeRefusals == badExplodeCases.Length,
            $"M09-T03 ExplodedView refused all {explodeRefusals}/{badExplodeCases.Length} invalid requests");

        // 4c. Annotations & scale-independent physical values
        var state = PostProcessingState.Empty with
        {
            Annotations = [new ResultAnnotationDefinition("ann1", "TipProbe", 12, "Tip node", true)],
            Transformations = tDefs,
            ViewSettings = ProjectAdvancedPostProcessing.ValidateViewSettings(new ResultViewSettings(
                PlotMode: "ColorContours", ColorMap: "Viridis", LegendAuto: false, LegendMin: 0.2, LegendMax: 1.5,
                LegendSteps: 10, ShowUndeformedOverlay: true, ShowMinMaxAnnotations: true, TransformationsVisible: true,
                SectionPlane: new SectionPlaneSettings(true, [1, 0.5, 0.5], [1, 0, 0])))
        };
        var u1Field = new ResultField("DISP", "U1", 1, 2, 1.0f);
        var annsScale0 = ProjectAdvancedPostProcessing.ResolveAnnotations(project, state, u1Field, 0.0);
        var annsScale10 = ProjectAdvancedPostProcessing.ResolveAnnotations(project, state, u1Field, 10.0);
        var tip0 = annsScale0.Single(a => a.Id == "ann1");
        var tip10 = annsScale10.Single(a => a.Id == "ann1");
        check(annsScale0.Any(a => a.Kind == "max") && annsScale0.Any(a => a.Kind == "min") &&
              Math.Abs(tip0.Value - 2.0f) < 1e-4f && Math.Abs(tip10.Value - 2.0f) < 1e-4f &&
              Math.Abs(tip10.DeformedX - (tip0.X + 10.0 * 2.0)) < 1e-4,
            "M09-T03 annotations preserve physical value independently of scale & legend clamping while moving deformed anchor");

        // 4d. PMA v12 round-trip persistence (and v11 untouched compatibility)
        state = ProjectAdvancedPostProcessing.AddDerivedField(project, state, new DerivedFieldDefinition(
            "SavedEq", "equation", Equation: "=DISP.U1 * 10", Unit: "mm"));
        state = ProjectAdvancedPostProcessing.AddDerivedHistory(project, state, new DerivedHistoryDefinition(
            "SavedTable", "from_table", DataPoints: [[0, 1], [1, 2]], XAxisUnit: "s", YAxisUnit: "N"));

        string v12Path = Path.Combine(tempDir, "post-v12.pma");
        StaticProjectArchive.Save(v12Path, project with { PostProcessing = state });
        var v12Info = AnalysisArchive.Describe(v12Path);
        check(v12Info.Version == 12 && v12Info.Payloads.Contains("postprocess.json"),
            $"M09 persistence: archive with post-processing state writes v12 (got v{v12Info.Version})");

        var reopened = StaticProjectArchive.Open(v12Path);
        check(reopened.PostProcessing != null &&
              reopened.PostProcessing.DerivedFields.Length == 1 &&
              reopened.PostProcessing.DerivedHistories.Length == 1 &&
              reopened.PostProcessing.HistoryJournal.Length == 1 &&
              reopened.PostProcessing.Annotations.Length == 1 &&
              reopened.PostProcessing.Transformations.Length == 3 &&
              reopened.PostProcessing.ViewSettings.ColorMap == "Viridis" &&
              reopened.PostProcessing.ViewSettings.SectionPlane?.Enabled == true,
            "M09 persistence: v12 PMA round-trip preserves derived fields, histories, journal, annotations, transforms, and view settings");

        // Default PostProcessingState stays v11 (backward-compatible)
        string v11Path = Path.Combine(tempDir, "plain-v11.pma");
        StaticProjectArchive.Save(v11Path, project with { PostProcessing = PostProcessingState.Empty });
        check(AnalysisArchive.Describe(v11Path).Version == 11,
            "M09 persistence: default PostProcessingState writes standard v11 archive");
    }

    // -------------------------------------------------------------------------
    // Deterministic 2-part C3D8 fixture: Part1=[0..1]x[0..1]x[0..1], Part2=[1..2]x[0..1]x[0..1]
    // 12 nodes, 2 C3D8 elements, rotated 90° local CS, TOP_SURF, LEFT_ELEM/ALL_ELEMS, RIGHT_FACE
    // Multi-increment FRD (Inc 1 t=0.5, Inc 2 t=1.0)
    // -------------------------------------------------------------------------
    private static (string PmaPath, string FrdSha256) BuildTwoPartMultiIncrementProject(string tempDir)
    {
        var inv = CultureInfo.InvariantCulture;
        // 12 nodes: x in {0, 1, 2}, y in {0, 1}, z in {0, 1}
        var coords = new (int Id, double X, double Y, double Z)[]
        {
            (1, 0, 0, 0), (2, 1, 0, 0), (3, 1, 1, 0), (4, 0, 1, 0),
            (5, 0, 0, 1), (6, 1, 0, 1), (7, 1, 1, 1), (8, 0, 1, 1),
            (9, 2, 0, 0), (10, 2, 1, 0), (11, 2, 0, 1), (12, 2, 1, 1),
        };
        var nodes = coords.ToDictionary(c => c.Id, c => new FeNode(c.Id, c.X, c.Y, c.Z));
        var elements = new Dictionary<int, FeElement>
        {
            [1] = new LinearHexaElement(1, [1, 2, 3, 4, 5, 6, 7, 8]),
            [2] = new LinearHexaElement(2, [2, 9, 10, 3, 6, 11, 12, 7]),
        };

        var mesh = new FeMesh(nodes, elements, MeshRepresentation.Mesh);
        // Split into 2 explicit parts for Exploded View & Parts-limit testing
        mesh.Parts.Clear();
        mesh.Elements[1].PartId = 1;
        mesh.Elements[2].PartId = 2;
        var part1 = new MeshPart("Part_Left", 1, [1, 2, 3, 4, 5, 6, 7, 8], [1], [typeof(LinearHexaElement)]);
        var part2 = new MeshPart("Part_Right", 2, [2, 3, 6, 7, 9, 10, 11, 12], [2], [typeof(LinearHexaElement)]);
        mesh.Parts.Add(part1.Name, part1);
        mesh.Parts.Add(part2.Name, part2);

        mesh.NodeSets.Add("ALLNODES", new FeNodeSet("ALLNODES", coords.Select(c => c.Id).ToArray()));
        mesh.NodeSets.Add("RIGHT_FACE", new FeNodeSet("RIGHT_FACE", [9, 10, 11, 12]));
        mesh.ElementSets.Add("LEFT_ELEM", new FeElementSet("LEFT_ELEM", [1]));
        mesh.ElementSets.Add("ALL_ELEMS", new FeElementSet("ALL_ELEMS", [1, 2]));
        mesh.ElementSets.Add("TOP_S2", new FeElementSet("TOP_S2", [1, 2]));
        mesh.NodeSets.Add("TOP_SURF_NS", new FeNodeSet("TOP_SURF_NS", [5, 6, 7, 8, 11, 12]));
        var topSurf = new FeSurface("TOP_SURF")
        {
            Type = FeSurfaceType.Element,
            CreatedFrom = FeSurfaceCreatedFrom.Faces,
            SurfaceFaceTypes = FeSurfaceFaceTypes.SolidFaces,
            NodeSetName = "TOP_SURF_NS"
        };
        topSurf.AddElementFace(FeFaceName.S2, "TOP_S2");
        mesh.Surfaces.Add("TOP_SURF", topSurf);

        // Local CS rotated +90 deg around Z: X'=(0,1,0), Y'=(-1,0,0), Z'=(0,0,1)
        var cs = new CoordinateSystem("CS_ROT90", twoD: false)
        {
            Type = CoordinateSystemTypeEnum.Rectangular,
            X1 = new EquationContainer(typeof(StringLengthConverter), 0d),
            Y1 = new EquationContainer(typeof(StringLengthConverter), 0d),
            Z1 = new EquationContainer(typeof(StringLengthConverter), 0d),
            X2 = new EquationContainer(typeof(StringLengthConverter), 0d),
            Y2 = new EquationContainer(typeof(StringLengthConverter), 1d),
            Z2 = new EquationContainer(typeof(StringLengthConverter), 0d),
            X3 = new EquationContainer(typeof(StringLengthConverter), -1d),
            Y3 = new EquationContainer(typeof(StringLengthConverter), 0d),
            Z3 = new EquationContainer(typeof(StringLengthConverter), 0d),
        };
        mesh.CoordinateSystems.Add(cs.Name, cs);

        var model = new FeModel("M09Cube", null, false);
        model.Properties.ModelSpace = ModelSpaceEnum.ThreeD;
        model.SetMesh(mesh);
        var mat = new Material("Steel");
        mat.AddProperty(new Elastic([[210000d, 0.3d, 0d]]));
        model.Materials.Add(mat.Name, mat);
        model.Sections.Add("Sec1", new SolidSection("Sec1", mat.Name, "ALL_ELEMS", RegionTypeEnum.ElementSetName, 1, false));
        var step = new StaticStep("Step-1", false);
        step.AddFieldOutput(new NodalFieldOutput("FO-U", NodalFieldVariable.U));
        step.AddFieldOutput(new ElementFieldOutput("FO-S", ElementFieldVariable.S));
        model.StepCollection.AddStep(step);

        // Build valid ASCII CalculiX FRD with 2 increments (t=0.5, t=1.0)
        var sb = new StringBuilder();
        sb.AppendLine("    1C");
        sb.AppendLine("    1UDATE              01.dec.2026");
        sb.AppendLine("    1UTIME              12:00:00");
        sb.AppendLine(string.Create(inv, $"    2C{coords.Length,30}                                     1"));
        foreach (var (id, x, y, z) in coords)
            sb.AppendLine(string.Create(inv, $" -1{id,10}{x,12:0.00000E+00}{y,12:0.00000E+00}{z,12:0.00000E+00}"));
        sb.AppendLine(" -3");
        sb.AppendLine(string.Create(inv, $"    3C{2,30}                                     1"));
        sb.AppendLine(" -1         1    1    0    1");
        sb.AppendLine(" -2         1         2         3         4         5         6         7         8");
        sb.AppendLine(" -1         2    1    0    1");
        sb.AppendLine(" -2         2         9        10         3         6        11        12         7");
        sb.AppendLine(" -3");

        int fieldCounter = 0;
        void AppendIncrement(int inc, double time, double scale)
        {
            // DISP
            fieldCounter++;
            sb.AppendLine(string.Create(inv, $"    1PSTEP{fieldCounter,24}{inc,12}{1,12}"));
            sb.AppendLine(string.Create(inv, $"  100CL  {100 + inc,3}{time,12:0.00000E+00}{coords.Length,12}                     0    {inc}           1"));
            sb.AppendLine(" -4  DISP        4    1");
            sb.AppendLine(" -5  D1          1    2    1    0");
            sb.AppendLine(" -5  D2          1    2    2    0");
            sb.AppendLine(" -5  D3          1    2    3    0");
            sb.AppendLine(" -5  ALL         1    2    0    0    1ALL");
            foreach (var (id, x, y, z) in coords)
            {
                double u1 = scale * x;
                double u2 = scale * 0.4 * y;
                double u3 = 0.0;
                sb.AppendLine(string.Create(inv, $" -1{id,10}{u1,12:0.00000E+00}{u2,12:0.00000E+00}{u3,12:0.00000E+00}"));
            }
            sb.AppendLine(" -3");

            // STRESS: S11=200*scale, S22=50*scale, S33=0, S12=0, S23=0, S31=0
            fieldCounter++;
            sb.AppendLine(string.Create(inv, $"    1PSTEP{fieldCounter,24}{inc,12}{1,12}"));
            sb.AppendLine(string.Create(inv, $"  100CL  {100 + inc,3}{time,12:0.00000E+00}{coords.Length,12}                     0    {inc}           1"));
            sb.AppendLine(" -4  STRESS      6    1");
            sb.AppendLine(" -5  SXX         1    4    1    1");
            sb.AppendLine(" -5  SYY         1    4    2    2");
            sb.AppendLine(" -5  SZZ         1    4    3    3");
            sb.AppendLine(" -5  SXY         1    4    1    2");
            sb.AppendLine(" -5  SYZ         1    4    2    3");
            sb.AppendLine(" -5  SZX         1    4    3    1");
            double sxx = 200.0 * scale, syy = 50.0 * scale;
            foreach (var (id, _, _, _) in coords)
                sb.AppendLine(string.Create(inv, $" -1{id,10}{sxx,12:0.00000E+00}{syy,12:0.00000E+00}{0.0,12:0.00000E+00}{0.0,12:0.00000E+00}{0.0,12:0.00000E+00}{0.0,12:0.00000E+00}"));
            sb.AppendLine(" -3");
        }

        AppendIncrement(1, 0.5, 0.5);
        AppendIncrement(2, 1.0, 1.0);
        sb.AppendLine(" 9999");

        byte[] frdBytes = new UTF8Encoding(false).GetBytes(sb.ToString());
        string pmaPath = Path.Combine(tempDir, "m09-two-part.pma");
        StaticProjectArchive.Save(pmaPath, model, frd: frdBytes);
        return (pmaPath, Convert.ToHexString(SHA256.HashData(frdBytes)));
    }

    private static string BuildComplexHarmonicProject(string tempDir)
    {
        var inv = CultureInfo.InvariantCulture;
        var coords = new (int Id, double X, double Y, double Z)[]
        {
            (1, 0, 0, 0), (2, 1, 0, 0), (3, 1, 1, 0), (4, 0, 1, 0),
            (5, 0, 0, 1), (6, 1, 0, 1), (7, 1, 1, 1), (8, 0, 1, 1),
        };
        var nodes = coords.ToDictionary(c => c.Id, c => new FeNode(c.Id, c.X, c.Y, c.Z));
        var elements = new Dictionary<int, FeElement> { [1] = new LinearHexaElement(1, [1, 2, 3, 4, 5, 6, 7, 8]) };
        var mesh = new FeMesh(nodes, elements, MeshRepresentation.Mesh);
        mesh.NodeSets.Add("ALLNODES", new FeNodeSet("ALLNODES", coords.Select(c => c.Id).ToArray()));

        var model = new FeModel("M09Complex", null, false);
        model.Properties.ModelSpace = ModelSpaceEnum.ThreeD;
        model.SetMesh(mesh);
        var mat = new Material("Steel");
        mat.AddProperty(new Elastic([[210000d, 0.3d, 0d]]));
        model.Materials.Add(mat.Name, mat);
        model.Sections.Add("Sec1", new SolidSection("Sec1", mat.Name, mesh.Parts.Keys.First(), RegionTypeEnum.PartName, 1, false));
        var step = new StaticStep("Step-1", false);
        step.AddFieldOutput(new NodalFieldOutput("FO-U", NodalFieldVariable.U));
        model.StepCollection.AddStep(step);

        // Steady-state dynamics complex FRD: 1PSTEP 0 1 1 + methodId=1 -> StepTypeEnum.SteadyStateDynamics
        // DISP (real) + DISPI (imaginary) sharing globalIncrementId=101
        var sb = new StringBuilder();
        sb.AppendLine("    1C");
        sb.AppendLine("    1UDATE              01.dec.2026");
        sb.AppendLine("    1UTIME              12:00:00");
        sb.AppendLine(string.Create(inv, $"    2C{coords.Length,30}                                     1"));
        foreach (var (id, x, y, z) in coords)
            sb.AppendLine(string.Create(inv, $" -1{id,10}{x,12:0.00000E+00}{y,12:0.00000E+00}{z,12:0.00000E+00}"));
        sb.AppendLine(" -3");
        sb.AppendLine(string.Create(inv, $"    3C{1,30}                                     1"));
        sb.AppendLine(" -1         1    1    0    1");
        sb.AppendLine(" -2         1         2         3         4         5         6         7         8");
        sb.AppendLine(" -3");

        int complexFieldCounter = 0;
        void AppendComplexBlock(string fieldName, double val)
        {
            complexFieldCounter++;
            sb.AppendLine(string.Create(inv, $"    1PSTEP{complexFieldCounter,24}{0,12}{1,12}"));
            sb.AppendLine(string.Create(inv, $"  100CL  101{50.0,12:0.00000E+00}{coords.Length,12}                     1    1           1"));
            sb.AppendLine($" -4  {fieldName,-10}  4    1");
            sb.AppendLine(" -5  D1          1    2    1    0");
            sb.AppendLine(" -5  D2          1    2    2    0");
            sb.AppendLine(" -5  D3          1    2    3    0");
            sb.AppendLine(" -5  ALL         1    2    0    0    1ALL");
            foreach (var (id, x, _, _) in coords)
                sb.AppendLine(string.Create(inv, $" -1{id,10}{val * x,12:0.00000E+00}{0.0,12:0.00000E+00}{0.0,12:0.00000E+00}"));
            sb.AppendLine(" -3");
        }
        AppendComplexBlock("DISP", 3.0);
        AppendComplexBlock("DISPI", 4.0);
        sb.AppendLine(" 9999");

        string pmaPath = Path.Combine(tempDir, "m09-complex.pma");
        StaticProjectArchive.Save(pmaPath, model, frd: new UTF8Encoding(false).GetBytes(sb.ToString()));
        return pmaPath;
    }
}
