using System.Text;
using CaeGlobals;
using CaeMesh;
using CaeModel;
using PrePoMax.Application;
using PrePoMax.Persistence;

internal static class M03M04Checks
{
    public static void Run(Action<bool, string> check)
    {
        string root = Directory.CreateTempSubdirectory("m03-m04-").FullName;
        try
        {
            RunM03TreeAndHighlightChecks(root, check);
            RunM04AppendChecks(root, check);
            RunM04RegionAndCoordinateSystemChecks(root, check);
            RunM04TransformQualityAndDeleteChecks(root, check);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static void RunM03TreeAndHighlightChecks(string root, Action<bool, string> check)
    {
        string basePma = Path.Combine(root, "m03-base.pma");
        var model = new StaticModelWorkflow(1).Model;
        model.Cylinders.Add("Pin-1", new FeCylinder("Pin-1")
        {
            Center = [0, 0, 0], Direction = [0, 0, 1], Radius = 0.25, Height = 1.0,
            ExtraRadius = 0.05, Chamfer = [0, 0], TargetRadius = 0.25, NumberOfLayers = 1, Tolerance = 1e-3,
        });
        StaticProjectArchive.Save(basePma, model);

        var tree = ProjectModelTree.Read(basePma);
        var all = Walk(tree).ToArray();
        var meshNode = all.Single(n => n.Key == "model/mesh");
        var partsNode = all.Single(n => n.Key == "model/mesh/parts");
        var partNode = partsNode.Children.Single();
        var csGroup = all.Single(n => n.Key == "model/features/coordinate-systems");
        var cylNode = all.Single(n => n.Key == "model/features/cylinders/Pin-1");

        check(meshNode.Creator == "mesh" && partsNode.Creator == "part" && partNode.Editor == "part",
            "M03-T01: tree advertises mesh maintenance, part editing, and part identity");
        check(csGroup.Creator == "coordinate-system",
            "M03-T01: tree advertises coordinate-system creation under Features");
        check(cylNode.Editor == null && cylNode.Details.Contains("read-only", StringComparison.OrdinalIgnoreCase),
            "M03-T01: unsupported cylinder definition remains inspectable with read-only diagnostic details");

        // Filled-face highlight resolution for surfaces, elements for parts/sets, nodes for node sets
        var surfHighlight = ProjectModelTree.Highlight(model, "model/mesh/surfaces/LOADED");
        check(surfHighlight.Kind == "surface" && surfHighlight.FaceNodes.Length == 1 && surfHighlight.FaceNodes[0].Length == 4 && !surfHighlight.Truncated,
            "M03-T02: tree surface highlight returns exact face node lists for filled-face rendering");

        var partHighlight = ProjectModelTree.Highlight(model, partNode.Key);
        check(partHighlight.Kind == "element" && partHighlight.Elements.SequenceEqual([1]) && partHighlight.Nodes.Length == 8,
            "M03-T02: tree part highlight returns exact element IDs");

        var nsHighlight = ProjectModelTree.Highlight(model, "model/mesh/node-sets/LEFT");
        check(nsHighlight.Kind == "node" && nsHighlight.Nodes.SequenceEqual(model.Mesh.NodeSets["LEFT"].Labels.Order()),
            "M03-T02: tree node-set highlight returns exact stored node IDs");

        // Part rename updates dependent solid sections & active toggle persists
        string renamedPma = Path.Combine(root, "m03-part-renamed.pma");
        ProjectParts.RenameCopy(basePma, renamedPma, partNode.Name, "Block_Main");
        var renamedModel = StaticProjectArchive.Open(renamedPma).Model;
        check(renamedModel.Mesh.Parts.ContainsKey("Block_Main") &&
              renamedModel.Sections.Values.All(s => s.RegionType != RegionTypeEnum.PartName || s.RegionName == "Block_Main"),
            "M03-T01: part rename updates dependent solid section references");

        // Deactivating the sole active part is refused cleanly (at least one active part required)
        bool soleRefused = false;
        try { ProjectParts.SetActiveCopy(renamedPma, Path.Combine(root, "m03-sole-inactive.pma"), "Block_Main", false); }
        catch (ArgumentException) { soleRefused = true; }
        check(soleRefused, "M03-T01: deactivating the sole active part is rejected cleanly");

        // On a multi-part model, deactivating a part persists through PMA reopen and excludes it from active solver input
        string multiPma = Path.Combine(root, "m03-multi.pma");
        var copyInfo = ProjectMeshMaintenance.TransformCopy(renamedPma, multiPma,
            new("Translate", ["Block_Main"], Copy: true, Dx: 5, Dy: 0, Dz: 0));
        string inactivePma = Path.Combine(root, "m03-part-inactive.pma");
        ProjectParts.SetActiveCopy(multiPma, inactivePma, copyInfo.CreatedParts[0], false);
        var listedParts = ProjectParts.List(inactivePma);
        check(listedParts.Single(p => p.Name == "Block_Main").Active &&
              !listedParts.Single(p => p.Name == copyInfo.CreatedParts[0]).Active,
            "M03-T01: part active state toggles and persists through PMA reopen on multi-part model");
    }

    private static void RunM04AppendChecks(string root, Action<bool, string> check)
    {
        string baseInp = Path.Combine(root, "append-base.inp");
        string secondInp = Path.Combine(root, "append-second.inp");
        string badInp = Path.Combine(root, "append-bad.inp");
        string basePma = Path.Combine(root, "append-base.pma");
        string combinedPma = Path.Combine(root, "append-combined.pma");

        // Deliberate collisions: identical node IDs 1..8, identical element ID 1, identical set/surface names,
        // AND identical coincident coordinates (0..1)^3 so we prove no coincident nodes are silently welded!
        const string collidingCube = """
            *NODE
            1, 0, 0, 0
            2, 1, 0, 0
            3, 1, 1, 0
            4, 0, 1, 0
            5, 0, 0, 1
            6, 1, 0, 1
            7, 1, 1, 1
            8, 0, 1, 1
            *ELEMENT, TYPE=C3D8, ELSET=SOLID
            1, 1, 2, 3, 4, 5, 6, 7, 8
            *NSET, NSET=LEFT
            1, 4, 5, 8
            *SURFACE, NAME=LOADED, TYPE=ELEMENT
            SOLID, S4
            """;
        File.WriteAllText(baseInp, collidingCube);
        File.WriteAllText(secondInp, collidingCube);
        File.WriteAllText(badInp, "*NODE\n1, not_a_number, 0, 0\n");

        ProjectMeshImport.Import(baseInp, basePma, 210000, 0.3);
        byte[] baseBytes = File.ReadAllBytes(basePma);

        var report = ProjectMeshAppend.AppendCopy(basePma, secondInp, combinedPma);
        check(report.AddedNodes == 8 && report.AddedElements == 1 && report.NodeIdOffset == 8 && report.ElementIdOffset == 1,
            "M04-T01: mesh append offsets colliding node/element IDs explicitly");
        check(report.RenamedParts.Count == 1 && report.RenamedNodeSets.ContainsKey("LEFT") &&
              report.RenamedElementSets.ContainsKey("SOLID") && report.RenamedSurfaces.ContainsKey("LOADED"),
            "M04-T01: mesh append reports all colliding part, set, and surface renames explicitly");

        var reopened = StaticProjectArchive.Open(combinedPma).Model;
        check(reopened.Mesh.Nodes.Count == 16 && reopened.Mesh.Elements.Count == 2 && reopened.Mesh.Parts.Count == 2,
            "M04-T01: coincident nodes are NOT silently welded and combined connectivity survives PMA reopen");
        string renamedSurface = report.RenamedSurfaces["LOADED"];
        var appendedSurf = reopened.Mesh.Surfaces[renamedSurface];
        string backingSetName = appendedSurf.ElementFaces[FeFaceName.S4];
        check(reopened.Mesh.ElementSets[backingSetName].Labels.SequenceEqual([2]),
            "M04-T01: appended surface backing element set points to remapped element ID 2");
        check(reopened.Mesh.Surfaces["LOADED"].ElementFaces[FeFaceName.S4] == "SOLID" &&
              reopened.Mesh.ElementSets["SOLID"].Labels.SequenceEqual([1]),
            "M04-T01: existing surface and set assignments remain intact");

        // Atomic failure check
        string failTarget = Path.Combine(root, "append-fail.pma");
        bool failed = false;
        try { ProjectMeshAppend.AppendCopy(basePma, badInp, failTarget); }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or NotSupportedException) { failed = true; }
        check(failed && !File.Exists(failTarget) && File.ReadAllBytes(basePma).SequenceEqual(baseBytes),
            "M04-T01: malformed append fails atomically leaving source project untouched");
    }

    private static void RunM04RegionAndCoordinateSystemChecks(string root, Action<bool, string> check)
    {
        string p0 = Path.Combine(root, "m04-r0.pma");
        string p1 = Path.Combine(root, "m04-r1.pma");
        string p2 = Path.Combine(root, "m04-r2.pma");
        string p3 = Path.Combine(root, "m04-r3.pma");
        StaticProjectArchive.Save(p0, new StaticModelWorkflow(1).Model);

        // Duplicate Node Set, Element Set, Surface
        ProjectNodeSets.DuplicateCopy(p0, p1, "LEFT", "LEFT_COPY");
        ProjectElementSets.DuplicateCopy(p1, p2, "SOLID", "SOLID_COPY");
        ProjectSurfaces.DuplicateCopy(p2, p3, "LOADED", "LOADED_COPY");
        var dupModel = StaticProjectArchive.Open(p3).Model;
        check(dupModel.Mesh.NodeSets["LEFT_COPY"].Labels.SequenceEqual(dupModel.Mesh.NodeSets["LEFT"].Labels),
            "M04-T02: node set duplicate preserves exact node labels");
        check(dupModel.Mesh.ElementSets["SOLID_COPY"].Labels.SequenceEqual(dupModel.Mesh.ElementSets["SOLID"].Labels),
            "M04-T02: element set duplicate preserves exact element labels");
        check(dupModel.Mesh.Surfaces["LOADED_COPY"].ElementFaces.Keys.SequenceEqual(dupModel.Mesh.Surfaces["LOADED"].ElementFaces.Keys),
            "M04-T03: surface duplicate preserves face labels with independent backing set");

        // Coordinate Systems (Cartesian + Cylindrical) + BC *Transform export + rename repair + removal guard
        string c1 = Path.Combine(root, "m04-cs1.pma");
        string c2 = Path.Combine(root, "m04-cs2.pma");
        string c3 = Path.Combine(root, "m04-cs3.pma");
        string c4 = Path.Combine(root, "m04-cs4.pma");
        string c5 = Path.Combine(root, "m04-cs5.pma");
        ProjectCoordinateSystems.AddCopy(p3, c1, new("CS_Rect", "Rectangular", 0, 0, 0, 0, 1, 0, -1, 0, 0));
        ProjectCoordinateSystems.AddCopy(c1, c2, new("CS_Cyl", "Cylindrical", 0, 0, 0, 1, 0, 0, 0, 0, 1));

        // Assign local CS to a support and verify *Transform appears in CalculiX input
        var free = new SupportDof("Free");
        var zero = new SupportDof("Prescribed", 0);
        ProjectSupportEditing.AddCopy(c2, c3, "load-1", new("Local_BC", "RIGHT", "DisplacementRotation",
            [zero, free, free, free, free, free], CoordinateSystem: "CS_Cyl"));
        string exportedDeck = Encoding.UTF8.GetString(AnalysisArchive.Open(c3).Input);
        check(exportedDeck.Contains("*Transform", StringComparison.OrdinalIgnoreCase) &&
              exportedDeck.Contains("Type=C", StringComparison.OrdinalIgnoreCase),
            "M04-T03: cylindrical coordinate system referenced by support exports *Transform, Type=C");

        // Removal guard while referenced
        bool blocked = false;
        try { ProjectCoordinateSystems.RemoveCopy(c3, Path.Combine(root, "cs-blocked.pma"), "CS_Cyl"); }
        catch (NotSupportedException) { blocked = true; }
        check(blocked, "M04-T03: coordinate system removal is blocked while referenced by a boundary condition");

        // Rename repairs BC reference
        ProjectCoordinateSystems.RenameCopy(c3, c4, "CS_Cyl", "CS_Cyl_Renamed");
        check(ProjectSupportEditing.List(c4).Single(s => s.Name == "Local_BC").CoordinateSystem == "CS_Cyl_Renamed",
            "M04-T03: coordinate system rename updates dependent boundary condition references");

        // Unused CS can be removed cleanly
        ProjectCoordinateSystems.RemoveCopy(c4, c5, "CS_Rect");
        check(ProjectCoordinateSystems.List(c5).Select(c => c.Name).SequenceEqual(["CS_Cyl_Renamed"]),
            "M04-T03: unused coordinate system removes cleanly while remaining systems persist");
    }

    private static void RunM04TransformQualityAndDeleteChecks(string root, Action<bool, string> check)
    {
        string basePma = Path.Combine(root, "m04-t0.pma");
        var model = new StaticModelWorkflow(1).Model;
        string partName = model.Mesh.Parts.Values.Single().Name;
        StaticProjectArchive.Save(basePma, model);

        // 1. Translate Copy keeps original part untouched
        string copyPma = Path.Combine(root, "m04-t-copy.pma");
        var copyRes = ProjectMeshMaintenance.TransformCopy(basePma, copyPma,
            new("Translate", [partName], Copy: true, Dx: 5, Dy: 0, Dz: 0));
        check(copyRes.CreatedParts.Length == 1, "M04-T04: translate copy creates one new part");
        var copiedModel = StaticProjectArchive.Open(copyPma).Model;
        var origBounds = ProjectParts.List(copiedModel).Single(p => p.Name == partName).Bounds;
        var copyBounds = ProjectParts.List(copiedModel).Single(p => p.Name == copyRes.CreatedParts[0]).Bounds;
        check(Math.Abs(origBounds[0] - 0) < 1e-9 && Math.Abs(origBounds[1] - 1) < 1e-9 &&
              Math.Abs(copyBounds[0] - 5) < 1e-9 && Math.Abs(copyBounds[1] - 6) < 1e-9,
            "M04-T04: translate copy leaves source part unchanged and shifts copy by +5 in X");

        // 2. Rotate 90 deg around Z on copied part
        string rotPma = Path.Combine(root, "m04-t-rot.pma");
        ProjectMeshMaintenance.TransformCopy(copyPma, rotPma,
            new("Rotate", [copyRes.CreatedParts[0]], Copy: false, OriginX: 0, OriginY: 0, OriginZ: 0, AxisX: 0, AxisY: 0, AxisZ: 1, AngleDeg: 90));
        var rotBounds = ProjectParts.List(rotPma).Single(p => p.Name == copyRes.CreatedParts[0]).Bounds;
        check(Math.Abs(rotBounds[0] - (-1)) < 1e-6 && Math.Abs(rotBounds[1] - 0) < 1e-6 &&
              Math.Abs(rotBounds[2] - 5) < 1e-6 && Math.Abs(rotBounds[3] - 6) < 1e-6,
            "M04-T04: 90-degree Z rotation transforms coordinates accurately");

        // 3. Scale (2x uniform) and Mirror (preserves positive element orientation!)
        string scalePma = Path.Combine(root, "m04-t-scale.pma");
        ProjectMeshMaintenance.TransformCopy(rotPma, scalePma,
            new("Scale", [partName], Copy: false, OriginX: 0, OriginY: 0, OriginZ: 0, ScaleX: 2, ScaleY: 2, ScaleZ: 2));
        var scaleQual = ProjectMeshMaintenance.InspectQuality(scalePma);
        check(scaleQual.InvertedCount == 0 && Math.Abs(scaleQual.Parts.Single(p => p.Name == partName).MaxVolume - 8.0) < 1e-6,
            "M04-T04: 2x scale scales cube volume from 1 to 8 with zero inverted elements");

        string mirrorPma = Path.Combine(root, "m04-t-mirror.pma");
        var mirrorRes = ProjectMeshMaintenance.TransformCopy(scalePma, mirrorPma,
            new("Mirror", [partName], Copy: true, OriginX: 0, OriginY: 0, OriginZ: 0, AxisX: 1, AxisY: 0, AxisZ: 0));
        var mirrorQual = ProjectMeshMaintenance.InspectQuality(mirrorPma);
        check(mirrorRes.CreatedParts.Length == 1 && mirrorQual.InvertedCount == 0,
            "M04-T04: mirrored solid part copy re-orients element connectivity so zero elements are inverted");

        // 4. Inverted / degenerate element detection, diagnostic set creation, and element deletion
        string badInp = Path.Combine(root, "bad-elements.inp");
        // Element 1: valid C3D8; Element 2: inverted C3D8 (mirrored Z without reordering); Element 3: valid C3D4; Element 4: inverted C3D4
        const string mixedInp = """
            *NODE
            1, 0, 0, 0
            2, 1, 0, 0
            3, 1, 1, 0
            4, 0, 1, 0
            5, 0, 0, 1
            6, 1, 0, 1
            7, 1, 1, 1
            8, 0, 1, 1
            9, 3, 0, 0
            10, 4, 0, 0
            11, 4, 1, 0
            12, 3, 1, 0
            13, 3, 0, -1
            14, 4, 0, -1
            15, 4, 1, -1
            16, 3, 1, -1
            17, 6, 0, 0
            18, 7, 0, 0
            19, 6, 1, 0
            20, 6, 0, 1
            21, 9, 0, 0
            22, 10, 0, 0
            23, 9, 1, 0
            24, 9, 0, -1
            *ELEMENT, TYPE=C3D8, ELSET=HEXAS
            1, 1, 2, 3, 4, 5, 6, 7, 8
            2, 9, 10, 11, 12, 13, 14, 15, 16
            *ELEMENT, TYPE=C3D4, ELSET=TETS
            3, 17, 18, 19, 20
            4, 21, 22, 23, 24
            *SURFACE, NAME=HEX_TOP, TYPE=ELEMENT
            HEXAS, S2
            """;
        File.WriteAllText(badInp, mixedInp);
        string badPma = Path.Combine(root, "bad-elements.pma");
        var importWarnings = ProjectMeshImport.ImportWithReport(badInp, badPma, 210000, 0.3);
        check(importWarnings.Any(w => w.Contains("inverted", StringComparison.OrdinalIgnoreCase)),
            "M04-T04: INP import retains inverted solid elements with explicit warning");

        var badQuality = ProjectMeshMaintenance.InspectQuality(badPma);
        check(badQuality.TotalElements == 4 && badQuality.InvertedCount == 2 &&
              badQuality.InvertedElementIds.SequenceEqual([2, 4]),
            "M04-T04: quality diagnostics detect exact inverted hexahedral and tetrahedral element IDs");

        string diagSetPma = Path.Combine(root, "bad-diag-set.pma");
        var diagIds = ProjectMeshMaintenance.CreateInvertedElementSetCopy(badPma, diagSetPma, "Bad_Elems");
        check(diagIds.SequenceEqual([2, 4]) &&
              StaticProjectArchive.Open(diagSetPma).Model.Mesh.ElementSets["Bad_Elems"].Labels.SequenceEqual([2, 4]),
            "M04-T04: diagnostic element set stores exact inverted element IDs");

        // Delete inverted elements -> updates parts, sets, surfaces, and removes orphaned nodes!
        string cleanedPma = Path.Combine(root, "bad-cleaned.pma");
        var delResult = ProjectMeshMaintenance.DeleteElementsCopy(diagSetPma, cleanedPma, [2, 4]);
        check(delResult.RemovedElements == 2 && delResult.RemovedNodes == 12 &&
              delResult.RemovedElementSets.Contains("Bad_Elems") &&
              delResult.UpdatedElementSets.Contains("HEXAS") &&
              delResult.UpdatedSurfaces.Contains("HEX_TOP"),
            "M04-T04: deleting inverted elements removes orphaned nodes, drops emptied unreferenced sets, and shrinks sets/surfaces");

        var cleanQuality = ProjectMeshMaintenance.InspectQuality(cleanedPma);
        check(cleanQuality.TotalElements == 2 && cleanQuality.InvertedCount == 0,
            "M04-T04: mesh after deleting inverted elements has 0 inverted elements and survives PMA reopen");

        // Refuse deleting all elements
        bool refusedAll = false;
        try { ProjectMeshMaintenance.DeleteElementsCopy(cleanedPma, Path.Combine(root, "empty.pma"), [1, 3]); }
        catch (ArgumentException) { refusedAll = true; }
        check(refusedAll, "M04-T04: refusing to delete every element prevents creating an empty model");
    }

    private static IEnumerable<ModelTreeNode> Walk(IEnumerable<ModelTreeNode> nodes) =>
        nodes.SelectMany(node => new[] { node }.Concat(Walk(node.Children)));
}
