using System.Globalization;
using System.Text;
using CaeMesh;
using PrePoMax.Application;
using PrePoMax.Persistence;
using PrePoMax.Render.Server;

internal static class M07GeometryMeshingChecks
{
    // Pure MSH 2.2 unit C3D8 hexahedron + 6 quad boundary faces (runs with or without native Gmsh installed)
    private const string UnitHexLinearMsh = """
$MeshFormat
2.2 0 8
$EndMeshFormat
$PhysicalNames
2
2 10 "TOP_FACE"
3 20 "HEX_BODY"
$EndPhysicalNames
$Nodes
8
1 0 0 0
2 1 0 0
3 1 1 0
4 0 1 0
5 0 0 1
6 1 0 1
7 1 1 1
8 0 1 1
$EndNodes
$Elements
7
1 3 2 0 1 1 2 3 4
2 3 2 10 2 5 6 7 8
3 3 2 0 3 1 2 6 5
4 3 2 0 4 2 3 7 6
5 3 2 0 5 3 4 8 7
6 3 2 0 6 4 1 5 8
7 5 2 20 1 1 2 3 4 5 6 7 8
$EndElements
""";

    // Pure MSH 2.2 unit C3D20 parabolic hexahedron (Gmsh type 17) + top 8-node quad face (type 16)
    private const string UnitHexParabolicMsh = """
$MeshFormat
2.2 0 8
$EndMeshFormat
$PhysicalNames
2
2 10 "TOP_QUAD"
3 20 "HEX20_BODY"
$EndPhysicalNames
$Nodes
20
1 0 0 0
2 1 0 0
3 1 1 0
4 0 1 0
5 0 0 1
6 1 0 1
7 1 1 1
8 0 1 1
9 0.5 0 0
10 0 0.5 0
11 0 0 0.5
12 1 0.5 0
13 1 0 0.5
14 0.5 1 0
15 1 1 0.5
16 0 1 0.5
17 0.5 0 1
18 0 0.5 1
19 1 0.5 1
20 0.5 1 1
$EndNodes
$Elements
2
1 16 2 10 2 5 6 7 8 17 19 20 18
2 17 2 20 1 1 2 3 4 5 6 7 8 9 10 11 12 13 14 15 16 17 18 19 20
$EndElements
""";

    // Pure MSH 2.2 unit C3D15 parabolic wedge (Gmsh type 18) + bottom 6-node tri (type 9) + side 8-node quad (type 16)
    private const string UnitWedgeParabolicMsh = """
$MeshFormat
2.2 0 8
$EndMeshFormat
$PhysicalNames
3
2 10 "TRI_BASE"
2 11 "QUAD_SIDE"
3 20 "WEDGE15_BODY"
$EndPhysicalNames
$Nodes
15
1 0 0 0
2 1 0 0
3 0 1 0
4 0 0 1
5 1 0 1
6 0 1 1
7 0.5 0 0
8 0 0.5 0
9 0 0 0.5
10 0.5 0.5 0
11 1 0 0.5
12 0 1 0.5
13 0.5 0 1
14 0 0.5 1
15 0.5 0.5 1
$EndNodes
$Elements
3
1 9 2 10 1 1 2 3 7 10 8
2 16 2 11 2 1 2 5 4 7 11 13 9
3 18 2 20 1 1 2 3 4 5 6 7 8 9 10 11 12 13 14 15
$EndElements
""";

    public static async Task Run(Action<bool, string> check)
    {
        string root = Path.Combine(Path.GetTempPath(), "m07-geometry-meshing-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            RunPureMshElementAndCapabilityChecks(root, check);

            // Only run live OpenCASCADE / Gmsh checks when native gmsh is available on this host.
            var caps = ProjectGeometry.ProbeCapabilities();
            var gmshTool = caps.Meshers.Single(m => m.Id == "gmsh");
            if (gmshTool.Available && !string.IsNullOrEmpty(gmshTool.KernelVersion))
            {
                await RunLiveGmshOpenCascadeChecks(root, check);
            }
        }
        finally { Directory.Delete(root, true); }
    }

    private static void RunPureMshElementAndCapabilityChecks(string root, Action<bool, string> check)
    {
        // 1. MSH 2.2 linear hexahedron (C3D8) + quad boundary surface reconstruction
        string hex8Msh = Path.Combine(root, "hex8.msh"), hex8Pma = Path.Combine(root, "hex8.pma");
        File.WriteAllText(hex8Msh, UnitHexLinearMsh);
        ProjectMeshImport.Import(hex8Msh, hex8Pma, 210000, 0.3);
        var hex8 = StaticProjectArchive.Open(hex8Pma);
        check(hex8.Model.Mesh.Elements.Values.Single() is LinearHexaElement &&
              hex8.Model.Mesh.Parts.ContainsKey("HEX_BODY") &&
              hex8.Model.Mesh.Surfaces.ContainsKey("TOP_FACE") &&
              hex8.Model.Mesh.Surfaces.Count == 6,
            "M07 MSH2 reader imports C3D8 hexahedra and maps all six quad boundary surfaces");
        string hex8Inp = Path.Combine(root, "hex8.inp");
        ProjectService.Export(hex8Pma, hex8Inp);
        check(File.ReadAllText(hex8Inp).Contains("C3D8"),
            "M07 C3D8 MSH2 project exports valid CalculiX C3D8 deck");

        // 2. MSH 2.2 parabolic hexahedron (C3D20) node reordering + quadratic quad surface mapping
        string hex20Msh = Path.Combine(root, "hex20.msh"), hex20Pma = Path.Combine(root, "hex20.pma");
        File.WriteAllText(hex20Msh, UnitHexParabolicMsh);
        ProjectMeshImport.Import(hex20Msh, hex20Pma, 210000, 0.3);
        var hex20 = StaticProjectArchive.Open(hex20Pma);
        var h20 = hex20.Model.Mesh.Elements.Values.Single() as ParabolicHexaElement;
        check(h20 != null &&
              h20.NodeIds.SequenceEqual([1, 2, 3, 4, 5, 6, 7, 8, 9, 12, 14, 10, 17, 19, 20, 18, 11, 13, 15, 16]) &&
              hex20.Model.Mesh.Surfaces.ContainsKey("TOP_QUAD"),
            "M07 MSH2 reader converts Gmsh type-17 hex20 into exact CalculiX C3D20 node order and maps 8-node quad faces");
        check(ProjectMeshMaintenance.InspectQuality(hex20.Model).InvertedCount == 0,
            "M07 imported C3D20 hexahedron has positive Jacobian and zero inverted elements");
        string hex20Inp = Path.Combine(root, "hex20.inp");
        ProjectService.Export(hex20Pma, hex20Inp);
        check(File.ReadAllText(hex20Inp).Contains("C3D20"),
            "M07 C3D20 MSH2 project exports valid CalculiX C3D20 deck");

        // 3. MSH 2.2 parabolic wedge (C3D15) node reordering + tri & quad face surface mapping
        string wedge15Msh = Path.Combine(root, "wedge15.msh"), wedge15Pma = Path.Combine(root, "wedge15.pma");
        File.WriteAllText(wedge15Msh, UnitWedgeParabolicMsh);
        ProjectMeshImport.Import(wedge15Msh, wedge15Pma, 210000, 0.3);
        var wedge15 = StaticProjectArchive.Open(wedge15Pma);
        var w15 = wedge15.Model.Mesh.Elements.Values.Single() as ParabolicWedgeElement;
        check(w15 != null &&
              w15.NodeIds.SequenceEqual([1, 2, 3, 4, 5, 6, 7, 10, 8, 13, 15, 14, 9, 11, 12]) &&
              wedge15.Model.Mesh.Surfaces.ContainsKey("TRI_BASE") &&
              wedge15.Model.Mesh.Surfaces.ContainsKey("QUAD_SIDE"),
            "M07 MSH2 reader converts Gmsh type-18 wedge15 into exact CalculiX C3D15 order and maps tri + quad faces");
        string wedge15Inp = Path.Combine(root, "wedge15.inp");
        ProjectService.Export(wedge15Pma, wedge15Inp);
        check(File.ReadAllText(wedge15Inp).Contains("C3D15"),
            "M07 C3D15 MSH2 project exports valid CalculiX C3D15 deck");

        // 4. Renderer pipeline accepts C3D8, C3D20, and C3D15 meshes
        foreach (string pma in new[] { hex8Pma, hex20Pma, wedge15Pma })
        {
            string scenePath = pma + ".scene.bin";
            ProjectScene.Export(pma, scenePath);
            using var stream = File.OpenRead(scenePath);
            var upload = HostSceneUploadReader.ReadAsync(stream, stream.Length,
                HostSceneUploadReader.DefaultMaximumBytes, default).GetAwaiter().GetResult();
            check(upload.Manifest.Actors.Count == 1, "M07 structured/wedge mesh exports cleanly to production renderer");
        }

        // 5. Mesher capability reporting & honest refusal of unavailable meshers (M07-T03)
        var caps = ProjectGeometry.ProbeCapabilities();
        check(caps.Meshers.Any(m => m.Id == "gmsh") &&
              caps.Meshers.Any(m => m.Id == "netgen") &&
              caps.Meshers.Any(m => m.Id == "mmg") &&
              caps.Meshers.Any(m => m.Id == "quadwild"),
            "M07 capability probe enumerates Gmsh, Netgen, MMG, and QuadWild explicitly");
        foreach (string blocked in new[] { "netgen", "mmg", "quadwild" })
        {
            bool refused = false;
            try { ProjectGeometry.ValidateRequestedMesher(blocked); }
            catch (NotSupportedException) { refused = true; }
            check(refused, $"M07 explicitly blocks unavailable/unwired mesher '{blocked}' rather than silently substituting Gmsh");
        }

        // 6. Geometry inspection on mesh-only project computes exact measurements without inventing CAD source
        var meshOnlyInspect = ProjectGeometry.Inspect(hex8Pma);
        check(!meshOnlyInspect.HasGeometry &&
              Math.Abs(meshOnlyInspect.TotalVolume - 1.0) < 1e-9 &&
              Math.Abs(meshOnlyInspect.TotalSurfaceArea - 6.0) < 1e-9 &&
              meshOnlyInspect.CenterOfMass is { Length: 3 } com &&
              Math.Abs(com[0] - 0.5) < 1e-9 && Math.Abs(com[1] - 0.5) < 1e-9 && Math.Abs(com[2] - 0.5) < 1e-9 &&
              meshOnlyInspect.ElementTypes.Single().CalculixType == "C3D8",
            "M07 geometry inspection computes exact solid volume, surface area, centroid, and element families");
    }

    private static async Task RunLiveGmshOpenCascadeChecks(string root, Action<bool, string> check)
    {
        // Resolve real desktop fixtures if available on host, or synthesize OCC fixtures on the fly so CI stays portable.
        string modelsDir = "/home/flopipo/prepomac/APIs/Python/Test_Scripts/Models";
        string stepSource = Path.Combine(modelsDir, "L_bracket_r.step");
        string stlCubeSource = Path.Combine(modelsDir, "cube.stl");
        string stlOpenSource = Path.Combine(modelsDir, "open_shell.stl");
        string grid4Brep = Path.Combine(modelsDir, "sweep_grid4.brep");
        string ringBrep = Path.Combine(modelsDir, "revolve_ring.brep");

        if (!File.Exists(stepSource))
        {
            // Synthesize an L-bracket STEP fixture via Gmsh OCC
            stepSource = Path.Combine(root, "synth_bracket.step");
            string geo = Path.Combine(root, "make_step.geo");
            File.WriteAllText(geo, "SetFactory(\"OpenCASCADE\"); Box(1)={0,0,0,100,20,10}; Box(2)={0,0,0,20,100,10}; BooleanUnion{Volume{1};Delete;}{Volume{2};Delete;}\nSave \"" + stepSource + "\";\n");
            var gen = new CaeJob.Native.NativeJob(CaeJob.Native.NativeTool.Resolve("gmsh"), [geo, "-0"], root, TimeSpan.FromSeconds(30));
            await gen.RunAsync();
        }

        // --- M07-T01: STEP import, metadata, Geometry model tree, CAD face highlight ---
        double autoSize = await ProjectGeometry.EstimateDefaultElementSizeAsync(stepSource);
        check(double.IsFinite(autoSize) && autoSize > 0, "M07-T01 auto-estimates finite positive element size from CAD bounds");

        string stepPma = Path.Combine(root, "bracket.pma");
        var importJob = ProjectGmshImport.Prepare(stepSource, stepPma, 210000, 0.3,
            new ProjectGmshOptions(15.0, 3.0, ProjectGmshAlgorithm.Delaunay, Optimize: true, SecondOrder: false));
        var importResult = await importJob.RunAsync();
        check(importResult.Status == ProjectGmshStatus.Succeeded && File.Exists(stepPma),
            "M07-T01 imports real STEP solid through managed Gmsh/OCC job");

        var reopened = StaticProjectArchive.Open(stepPma);
        var info = ProjectGeometry.Inspect(reopened);
        check(info.HasGeometry && info.Format == "STEP" && info.SupportsCadEditing && info.SupportsFaceSizing &&
              info.Topology is { Volumes: 1, Surfaces: >= 6, Curves: >= 12 } &&
              info.TotalVolume > 0 && info.TotalSurfaceArea > 0 && info.CenterOfMass is { Length: 3 } &&
              info.Faces.Length == info.Topology.Surfaces && info.Faces.All(f => f.MeshSurfaceName != null && f.MeshFaceCount > 0),
            "M07-T01 extracts full CAD metadata, topology, measurements, and face-to-surface mapping");

        // Model tree exposes Geometry branch before Mesh while keeping non-CAD Read(FeModel) order intact
        var treeWithGeo = ProjectModelTree.Read(reopened);
        check(treeWithGeo[0].Children[0].Name == "Geometry" && treeWithGeo[0].Children[1].Name == "Mesh",
            "M07-T01 ProjectModelTree.Read(project) prepends Geometry branch ahead of Mesh for CAD projects");
        var firstFace = info.Faces[0];
        var faceHighlight = ProjectModelTree.Highlight(reopened, $"model/geometry/faces/{firstFace.Tag}");
        check(faceHighlight.Kind == "surface" && faceHighlight.FaceNodes.Length == firstFace.MeshFaceCount,
            "M07-T01 selecting a Geometry CAD face resolves filled-face highlight membership directly");

        // --- M07-T01: Watertight STL volume import & non-watertight STL refusal ---
        if (File.Exists(stlCubeSource))
        {
            string stlPma = Path.Combine(root, "cube_stl.pma");
            var stlRun = await ProjectGmshImport.Prepare(stlCubeSource, stlPma, 210000, 0.3, new ProjectGmshOptions(0.5)).RunAsync();
            var stlInfo = ProjectGeometry.Inspect(stlPma);
            check(stlRun.Status == ProjectGmshStatus.Succeeded && stlInfo.Format == "STL" &&
                  stlInfo.TotalVolume > 0 && ProjectMeshMaintenance.InspectQuality(StaticProjectArchive.Open(stlPma).Model).InvertedCount == 0,
                "M07-T01 imports watertight STL into valid solid volume mesh with zero inverted elements");
        }
        if (File.Exists(stlOpenSource))
        {
            string openPma = Path.Combine(root, "open_stl.pma");
            var openRun = await ProjectGmshImport.Prepare(stlOpenSource, openPma, 210000, 0.3, new ProjectGmshOptions(0.5)).RunAsync();
            check(openRun.Status == ProjectGmshStatus.Failed && !File.Exists(openPma),
                "M07-T01 refuses non-watertight open STL shell cleanly without publishing a corrupt project");
        }

        // --- M07-T03: Persistent CAD face + box refinement + 2nd order remesh ---
        string refinedPma = Path.Combine(root, "bracket_refined.pma");
        var b = info.Bounds!;
        var refineOpts = new ProjectGmshOptions(15.0, 2.0, ProjectGmshAlgorithm.Hxt, Optimize: true, SecondOrder: true,
            SizeBox: new ProjectGmshSizeBox(6.0, b[0], b[1], b[2], (b[0] + b[3]) * 0.5, b[4], b[5]),
            FaceSize: new ProjectGmshFaceSize(firstFace.Tag, 4.0, 20.0));
        var refineRep = await ProjectGeometry.RemeshAsync(stepPma, refinedPma, refineOpts);
        var refinedInfo = ProjectGeometry.Inspect(refinedPma);
        check(refineRep.Elements > reopened.Model.Mesh.Elements.Count &&
              refinedInfo.MeshingSetup is { SecondOrder: true, Algorithm: "Hxt", SizeBox: not null, FaceSize: not null } &&
              refinedInfo.ElementTypes.Single().CalculixType == "C3D10" &&
              ProjectMeshMaintenance.InspectQuality(StaticProjectArchive.Open(refinedPma).Model).InvertedCount == 0,
            "M07-T03 remeshes with HXT 2nd-order C3D10 + BoxMeshSize + CadFaceMeshSize and persists full setup");

        // Pre-cancellation leaves no destination file
        using var cancelCts = new CancellationTokenSource();
        cancelCts.Cancel();
        string cancelledPma = Path.Combine(root, "cancelled.pma");
        bool cancelledCaught = false;
        try { await ProjectGeometry.RemeshAsync(stepPma, cancelledPma, new ProjectGmshOptions(15.0), cancellationToken: cancelCts.Token); }
        catch (OperationCanceledException) { cancelledCaught = true; }
        check(cancelledCaught && !File.Exists(cancelledPma),
            "M07-T03 pre-cancelled remesh terminates cleanly without creating a destination project");

        // --- M07-T01: CAD Transform (Move + Copy + Mirror) & Assembly / Per-Volume Export ---
        string copiedPma = Path.Combine(root, "bracket_copy.pma");
        var copyRep = await ProjectGeometry.TransformAsync(refinedPma, copiedPma,
            new CadTransformSettings("Translate", Copy: true, Dx: 120, Dy: 0, Dz: 0),
            new ProjectGmshOptions(18.0));
        var copiedInfo = ProjectGeometry.Inspect(copiedPma);
        check(copyRep.BeforeVolumes == 1 && copyRep.AfterVolumes == 2 && copyRep.FaceSizingInvalidated &&
              Math.Abs(copiedInfo.TotalVolume - info.TotalVolume * 2.0) / (info.TotalVolume * 2.0) < 0.02,
            "M07-T01 CAD Translate Copy doubles volume count & total volume and explicitly reports stale face sizing invalidation");

        string expStep = Path.Combine(root, "assembly.step");
        string expBrep = Path.Combine(root, "vol1.brep");
        string expStl = Path.Combine(root, "assembly.stl");
        await ProjectGeometry.ExportCadAsync(copiedPma, expStep, "step");
        await ProjectGeometry.ExportCadAsync(copiedPma, expBrep, "brep", volumeTag: 1);
        await ProjectGeometry.ExportCadAsync(copiedPma, expStl, "stl", stlMeshSize: 15.0);
        check(new FileInfo(expStep).Length > 100 && new FileInfo(expBrep).Length > 100 && new FileInfo(expStl).Length > 100,
            "M07-T01 exports joined STEP/STL assemblies and single-volume BREP from retained CAD");
        string reimportVol1 = Path.Combine(root, "reimport_vol1.pma");
        var vol1Run = await ProjectGmshImport.Prepare(expBrep, reimportVol1, 210000, 0.3, new ProjectGmshOptions(18.0)).RunAsync();
        check(vol1Run.Status == ProjectGmshStatus.Succeeded && ProjectGeometry.Inspect(reimportVol1).Topology?.Volumes == 1,
            "M07-T01 per-volume BREP export re-imports as a single isolated solid volume");

        // --- M07-T02: SplitByPlane (conformal multi-volume), BooleanFuse, RepairHeal, DeleteVolume ---
        string splitPma = Path.Combine(root, "bracket_split.pma");
        double midX = (b[0] + b[3]) * 0.5, midY = (b[1] + b[4]) * 0.5, midZ = (b[2] + b[5]) * 0.5;
        var splitRep = await ProjectGeometry.EditAsync(refinedPma, splitPma,
            new CadEditSettings("SplitByPlane", OriginX: midX, OriginY: midY, OriginZ: midZ, NormalX: 1, NormalY: 0, NormalZ: 0),
            new ProjectGmshOptions(16.0));
        var splitInfo = ProjectGeometry.Inspect(splitPma);
        check(splitRep.BeforeVolumes == 1 && splitRep.AfterVolumes == 2 && splitRep.FaceSizingInvalidated &&
              Math.Abs(splitInfo.TotalVolume - info.TotalVolume) / info.TotalVolume < 0.02 &&
              ProjectMeshMaintenance.InspectQuality(StaticProjectArchive.Open(splitPma).Model).InvertedCount == 0,
            "M07-T02 SplitByPlane fragments solid into 2 conformal volumes preserving total volume and zero inverted elements");

        // BooleanFuse fuses the two adjacent split volumes back into 1 volume!
        string fusedPma = Path.Combine(root, "bracket_fused.pma");
        var fuseRep = await ProjectGeometry.EditAsync(splitPma, fusedPma,
            new CadEditSettings("BooleanFuse"), new ProjectGmshOptions(16.0));
        check(fuseRep.BeforeVolumes == 2 && fuseRep.AfterVolumes == 1,
            "M07-T02 BooleanFuse reunites adjacent CAD volumes back into one solid volume");

        // RepairHeal preserves volume cleanly
        string healedPma = Path.Combine(root, "bracket_healed.pma");
        var healRep = await ProjectGeometry.EditAsync(stepPma, healedPma,
            new CadEditSettings("RepairHeal", Tolerance: 1e-6), new ProjectGmshOptions(16.0));
        check(healRep.AfterVolumes == 1 && healRep.Elements > 0,
            "M07-T02 RepairHeal runs OpenCASCADE healing/coherence and preserves valid solid mesh");

        // DeleteVolume removes one half of split solid, and refuses deleting the last remaining volume
        string deletedPma = Path.Combine(root, "bracket_deleted_vol.pma");
        var delRep = await ProjectGeometry.EditAsync(splitPma, deletedPma,
            new CadEditSettings("DeleteVolume", VolumeTags: [2]), new ProjectGmshOptions(16.0));
        check(delRep.BeforeVolumes == 2 && delRep.AfterVolumes == 1,
            "M07-T02 DeleteVolume removes selected CAD volume cleanly");
        bool deleteLastRefused = false;
        try { await ProjectGeometry.EditAsync(deletedPma, Path.Combine(root, "empty.pma"), new CadEditSettings("DeleteVolume", VolumeTags: [1])); }
        catch (ArgumentException) { deleteLastRefused = true; }
        check(deleteLastRefused, "M07-T02 refuses deleting the last remaining CAD volume");

        // --- M07-T04: Structured Transfinite Hex (C3D8 & C3D20) + SweepFace mixed C3D10/C3D15 ---
        if (File.Exists(grid4Brep))
        {
            string hexGridPma = Path.Combine(root, "grid4_hex20.pma");
            var gridRun = await ProjectGmshImport.Prepare(grid4Brep, hexGridPma, 210000, 0.3,
                new ProjectGmshOptions(10.0, SecondOrder: true),
                new ProjectGmshStructuredOptions(TransfiniteRecombine: true, TransfiniteDivisions: 3)).RunAsync();
            var gridReopened = StaticProjectArchive.Open(hexGridPma);
            var gridInfo = ProjectGeometry.Inspect(gridReopened);
            check(gridRun.Status == ProjectGmshStatus.Succeeded &&
                  gridInfo.Topology?.Volumes == 4 &&
                  gridInfo.ElementTypes.Single().CalculixType == "C3D20" &&
                  gridInfo.ElementTypes.Single().Count == 32 &&
                  ProjectMeshMaintenance.InspectQuality(gridReopened.Model).InvertedCount == 0,
                "M07-T04 meshes 4-block sweep_grid4.brep into conformal structured C3D20 hexahedra with zero inverted elements");
        }
        if (File.Exists(ringBrep))
        {
            string ringPma = Path.Combine(root, "ring_hex8.pma");
            var ringRun = await ProjectGmshImport.Prepare(ringBrep, ringPma, 210000, 0.3,
                new ProjectGmshOptions(10.0, SecondOrder: false),
                new ProjectGmshStructuredOptions(TransfiniteRecombine: true, TransfiniteDivisions: 4)).RunAsync();
            var ringReopened = StaticProjectArchive.Open(ringPma);
            var ringInfo = ProjectGeometry.Inspect(ringReopened);
            check(ringRun.Status == ProjectGmshStatus.Succeeded &&
                  ringInfo.ElementTypes.Single().CalculixType == "C3D8" &&
                  ProjectMeshMaintenance.InspectQuality(ringReopened.Model).InvertedCount == 0,
                "M07-T04 meshes curved revolve_ring.brep into structured C3D8 hexahedra with zero inverted elements");
        }

        // SweepFace structured extrusion from a planar CAD face -> conformal mixed C3D10 + C3D15 wedges!
        // Pick a planar Z-normal face on the bracket (zMin == zMax)
        var planarFace = info.Faces.FirstOrDefault(f => Math.Abs(f.Bounds[5] - f.Bounds[2]) < 1e-4 && f.Bounds[5] > midZ)
            ?? info.Faces[0];
        string sweptPma = Path.Combine(root, "bracket_swept.pma");
        var sweepRep = await ProjectGeometry.EditAsync(stepPma, sweptPma,
            new CadEditSettings("SweepFace", FaceTag: planarFace.Tag, Dx: 0, Dy: 0, Dz: 15, Layers: 3, Recombine: true),
            new ProjectGmshOptions(20.0, SecondOrder: true));
        var sweptModel = StaticProjectArchive.Open(sweptPma).Model;
        check(sweepRep.BeforeVolumes == 1 && sweepRep.AfterVolumes == 2 &&
              sweepRep.ElementTypes.Any(t => t.CalculixType == "C3D15") &&
              sweepRep.ElementTypes.Any(t => t.CalculixType == "C3D10") &&
              ProjectMeshMaintenance.InspectQuality(sweptModel).InvertedCount == 0,
            "M07-T04 SweepFace extrudes a structured C3D15 wedge volume conformally attached to the C3D10 solid with zero inverted elements");
    }
}
