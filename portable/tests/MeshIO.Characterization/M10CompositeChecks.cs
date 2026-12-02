using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using CaeGlobals;
using CaeMesh;
using CaeModel;
using CaeResults;
using PrePoMax.Application;
using PrePoMax.Persistence;

internal static class M10CompositeChecks
{
    // Exact 138-node / 32-S8R composite_shells.inp oracle fixture (PLATE [1..8], INCLINED [9..16], CYLINDER [17..32])
    private const string CompositeShellsInp = """
*NODE
1, 0, 0, 0
2, 25, 0, 0
3, 25, 25, 0
4, 0, 25, 0
5, 12.5, 0, 0
6, 25, 12.5, 0
7, 12.5, 25, 0
8, 0, 12.5, 0
9, 50, 0, 0
10, 50, 25, 0
11, 37.5, 0, 0
12, 50, 12.5, 0
13, 37.5, 25, 0
14, 75, 0, 0
15, 75, 25, 0
16, 62.5, 0, 0
17, 75, 12.5, 0
18, 62.5, 25, 0
19, 100, 0, 0
20, 100, 25, 0
21, 87.5, 0, 0
22, 100, 12.5, 0
23, 87.5, 25, 0
24, 25, 50, 0
25, 0, 50, 0
26, 25, 37.5, 0
27, 12.5, 50, 0
28, 0, 37.5, 0
29, 50, 50, 0
30, 50, 37.5, 0
31, 37.5, 50, 0
32, 75, 50, 0
33, 75, 37.5, 0
34, 62.5, 50, 0
35, 100, 50, 0
36, 100, 37.5, 0
37, 87.5, 50, 0
38, 0, 200, 0
39, 23.4923155196, 208.550503583, 0
40, 16.4881530298, 227.794281866, 14.3394109088
41, -7.00416248983, 219.243778283, 14.3394109088
42, 11.7461577598, 204.275251792, 0
43, 19.9902342747, 218.172392725, 7.16970545439
44, 4.74199526999, 223.519030075, 14.3394109088
45, -3.50208124492, 209.621889142, 7.16970545439
46, 46.9846310393, 217.101007166, 0
47, 39.9804685495, 236.344785449, 14.3394109088
48, 35.2384732795, 212.825755375, 0
49, 43.4825497944, 226.722896308, 7.16970545439
50, 28.2343107896, 232.069533658, 14.3394109088
51, 70.4769465589, 225.651510749, 0
52, 63.4727840691, 244.895289032, 14.3394109088
53, 58.7307887991, 221.376258958, 0
54, 66.974865314, 235.273399891, 7.16970545439
55, 51.7266263093, 240.620037241, 14.3394109088
56, 93.9692620786, 234.202014333, 0
57, 86.9650995888, 253.445792616, 14.3394109088
58, 82.2231043188, 229.926762541, 0
59, 90.4671808337, 243.823903474, 7.16970545439
60, 75.2189418289, 249.170540824, 14.3394109088
61, 9.48399053999, 247.038060149, 28.6788218176
62, -14.0083249797, 238.487556566, 28.6788218176
63, 12.9860717849, 237.416171008, 21.5091163632
64, -2.26216721984, 242.762808358, 28.6788218176
65, -10.5062437347, 228.865667425, 21.5091163632
66, 32.9763060596, 255.588563732, 28.6788218176
67, 36.4783873045, 245.966674591, 21.5091163632
68, 21.2301482998, 251.313311941, 28.6788218176
69, 56.4686215793, 264.139067315, 28.6788218176
70, 59.9707028242, 254.517178174, 21.5091163632
71, 44.7224638195, 259.863815524, 28.6788218176
72, 79.9609370989, 272.689570899, 28.6788218176
73, 83.4630183438, 263.067681757, 21.5091163632
74, 68.2147793391, 268.414319107, 28.6788218176
75, 350, 0, 0
76, 335.355339059, 35.3553390593, 0
77, 335.355339059, 35.3553390593, 50
78, 350, 0, 50
79, 346.193976626, 19.1341716183, 0
80, 335.355339059, 35.3553390593, 25
81, 346.193976626, 19.1341716183, 50
82, 350, 0, 25
83, 300, 50, 0
84, 300, 50, 50
85, 319.134171618, 46.1939766256, 0
86, 300, 50, 25
87, 319.134171618, 46.1939766256, 50
88, 264.644660941, 35.3553390593, 0
89, 264.644660941, 35.3553390593, 50
90, 280.865828382, 46.1939766256, 0
91, 264.644660941, 35.3553390593, 25
92, 280.865828382, 46.1939766256, 50
93, 250, 6.12323399574e-15, 0
94, 250, 6.12323399574e-15, 50
95, 253.806023374, 19.1341716183, 0
96, 250, 6.12323399574e-15, 25
97, 253.806023374, 19.1341716183, 50
98, 264.644660941, -35.3553390593, 0
99, 264.644660941, -35.3553390593, 50
100, 253.806023374, -19.1341716183, 0
101, 264.644660941, -35.3553390593, 25
102, 253.806023374, -19.1341716183, 50
103, 300, -50, 0
104, 300, -50, 50
105, 280.865828382, -46.1939766256, 0
106, 300, -50, 25
107, 280.865828382, -46.1939766256, 50
108, 335.355339059, -35.3553390593, 0
109, 335.355339059, -35.3553390593, 50
110, 319.134171618, -46.1939766256, 0
111, 335.355339059, -35.3553390593, 25
112, 319.134171618, -46.1939766256, 50
113, 346.193976626, -19.1341716183, 0
114, 346.193976626, -19.1341716183, 50
115, 335.355339059, 35.3553390593, 100
116, 350, 0, 100
117, 335.355339059, 35.3553390593, 75
118, 346.193976626, 19.1341716183, 100
119, 350, 0, 75
120, 300, 50, 100
121, 300, 50, 75
122, 319.134171618, 46.1939766256, 100
123, 264.644660941, 35.3553390593, 100
124, 264.644660941, 35.3553390593, 75
125, 280.865828382, 46.1939766256, 100
126, 250, 6.12323399574e-15, 100
127, 250, 6.12323399574e-15, 75
128, 253.806023374, 19.1341716183, 100
129, 264.644660941, -35.3553390593, 100
130, 264.644660941, -35.3553390593, 75
131, 253.806023374, -19.1341716183, 100
132, 300, -50, 100
133, 300, -50, 75
134, 280.865828382, -46.1939766256, 100
135, 335.355339059, -35.3553390593, 100
136, 335.355339059, -35.3553390593, 75
137, 319.134171618, -46.1939766256, 100
138, 346.193976626, -19.1341716183, 100
*ELEMENT, TYPE=S8R, ELSET=PLATE
1, 1, 2, 3, 4, 5, 6, 7, 8
2, 2, 9, 10, 3, 11, 12, 13, 6
3, 9, 14, 15, 10, 16, 17, 18, 12
4, 14, 19, 20, 15, 21, 22, 23, 17
5, 4, 3, 24, 25, 7, 26, 27, 28
6, 3, 10, 29, 24, 13, 30, 31, 26
7, 10, 15, 32, 29, 18, 33, 34, 30
8, 15, 20, 35, 32, 23, 36, 37, 33
*ELEMENT, TYPE=S8R, ELSET=INCLINED
9, 38, 39, 40, 41, 42, 43, 44, 45
10, 39, 46, 47, 40, 48, 49, 50, 43
11, 46, 51, 52, 47, 53, 54, 55, 49
12, 51, 56, 57, 52, 58, 59, 60, 54
13, 41, 40, 61, 62, 44, 63, 64, 65
14, 40, 47, 66, 61, 50, 67, 68, 63
15, 47, 52, 69, 66, 55, 70, 71, 67
16, 52, 57, 72, 69, 60, 73, 74, 70
*ELEMENT, TYPE=S8R, ELSET=CYLINDER
17, 75, 76, 77, 78, 79, 80, 81, 82
18, 76, 83, 84, 77, 85, 86, 87, 80
19, 83, 88, 89, 84, 90, 91, 92, 86
20, 88, 93, 94, 89, 95, 96, 97, 91
21, 93, 98, 99, 94, 100, 101, 102, 96
22, 98, 103, 104, 99, 105, 106, 107, 101
23, 103, 108, 109, 104, 110, 111, 112, 106
24, 108, 75, 78, 109, 113, 82, 114, 111
25, 78, 77, 115, 116, 81, 117, 118, 119
26, 77, 84, 120, 115, 87, 121, 122, 117
27, 84, 89, 123, 120, 92, 124, 125, 121
28, 89, 94, 126, 123, 97, 127, 128, 124
29, 94, 99, 129, 126, 102, 130, 131, 127
30, 99, 104, 132, 129, 107, 133, 134, 130
31, 104, 109, 135, 132, 112, 136, 137, 133
32, 109, 78, 116, 135, 114, 119, 138, 136
""";

    public static async Task Run(Action<bool, string> check)
    {
        string root = Path.Combine(Path.GetTempPath(), "prepomax-m10-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string inpPath = Path.Combine(root, "composite_shells.inp");
            File.WriteAllText(inpPath, CompositeShellsInp, new UTF8Encoding(false));
            string basePma = Path.Combine(root, "base.pma");
            ProjectMeshImport.Import(inpPath, basePma, 200000, 0.3);

            var baseModel = StaticProjectArchive.Open(basePma).Model;
            check(baseModel.Mesh.Nodes.Count == 138 && baseModel.Mesh.Elements.Count == 32 && baseModel.Mesh.Parts.Count == 3,
                "M10 shell INP imports 138 nodes, 32 S8R elements and 3 disconnected shell parts (PLATE, INCLINED, CYLINDER)");
            check(baseModel.Mesh.Parts.Values.OfType<MeshPart>().All(p => p.PartType == PartType.Shell && p.ParabolicQuadType == FeElementTypeParabolicQuad.S8R),
                "M10 imported shell parts retain ParabolicQuadType = S8R");
            check(baseModel.Mesh.ElementSets.ContainsKey("PLATE") && baseModel.Mesh.ElementSets.ContainsKey("INCLINED") && baseModel.Mesh.ElementSets.ContainsKey("CYLINDER"),
                "M10 imported shell INP preserves PLATE, INCLINED, CYLINDER element sets");
            check(ProjectSections.Coverage(baseModel).CanSolve,
                "M10 imported shell model receives default ShellSection assignments and is solvable");

            // Verify scene export renders 2D quadratic shells cleanly for VTK.js
            string sceneOut = Path.Combine(root, "shells.pmxscn");
            ProjectScene.Export(basePma, sceneOut);
            check(File.Exists(sceneOut) && new FileInfo(sceneOut).Length > 100,
                "M10 shell mesh exports to VTK.js PMXSCN1 scene format");

            RunCompositeSectionsAndParametersChecks(root, basePma, check);
            RunMaterialOrientationChecks(root, basePma, check);
            RunOfflineFailureCriteriaChecks(check);
            RunDiscreteOrientationsXmlChecks(root, basePma, check);
            await RunLiveCompositeSolveAndCodeAsterChecks(root, basePma, check);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    private static double[][] InclinedRotation()
    {
        double a = 20.0 * Math.PI / 180.0;
        double b = 35.0 * Math.PI / 180.0;
        double ca = Math.Cos(a), sa = Math.Sin(a);
        double cb = Math.Cos(b), sb = Math.Sin(b);
        double[][] rz = [[ca, -sa, 0], [sa, ca, 0], [0, 0, 1]];
        double[][] rx = [[1, 0, 0], [0, cb, -sb], [0, sb, cb]];
        double[][] r = [new double[3], new double[3], new double[3]];
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
                r[i][j] = rz[i][0] * rx[0][j] + rz[i][1] * rx[1][j] + rz[i][2] * rx[2][j];
        return r;
    }

    private static bool CloseVec(double[] u, double[] v, double tol = 1e-5)
        => u.Length == 3 && v.Length == 3 &&
           Math.Abs(u[0] - v[0]) <= tol && Math.Abs(u[1] - v[1]) <= tol && Math.Abs(u[2] - v[2]) <= tol;

    private static string? RaisedMessage(Action action)
    {
        try { action(); return null; }
        catch (Exception ex) { return ex.Message; }
    }

    private sealed record DeckCompositeSection(string Header, List<string[]> Rows, Dictionary<string, (double[] A1, double[] A2)> Orientations);

    private static Dictionary<string, DeckCompositeSection> ParseCompositeDeck(string deckText)
    {
        var lines = deckText.Replace("\r\n", "\n").Split('\n').Select(l => l.Trim()).ToArray();
        static Dictionary<string, string> Params(string line) => line.Split(',').Skip(1)
            .Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
            .ToDictionary(p => p[0].Trim().ToLowerInvariant(), p => p[1].Trim());

        var orientations = new Dictionary<string, (double[] A1, double[] A2)>(StringComparer.OrdinalIgnoreCase);
        var sections = new Dictionary<string, (string Header, List<string[]> Rows)>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < lines.Length; i++)
        {
            string lower = lines[i].ToLowerInvariant();
            if (lower.StartsWith("*orientation"))
            {
                var vals = lines[i + 1].Split(',').Select(v => double.Parse(v.Trim(), CultureInfo.InvariantCulture)).ToArray();
                orientations[Params(lines[i])["name"]] = (vals[..3], vals[3..6]);
            }
            else if (lower.StartsWith("*shell section") && lower.Contains("composite"))
            {
                var rows = new List<string[]>();
                int j = i + 1;
                while (j < lines.Length && !lines[j].StartsWith('*'))
                {
                    if (!string.IsNullOrWhiteSpace(lines[j]))
                        rows.Add(lines[j].Split(',').Select(v => v.Trim()).ToArray());
                    j++;
                }
                sections[Params(lines[i])["elset"]] = (lines[i], rows);
            }
        }
        return sections.ToDictionary(
            kv => kv.Key,
            kv => new DeckCompositeSection(kv.Value.Header, kv.Value.Rows,
                kv.Value.Rows.Where(r => r.Length > 3)
                    .Select(r => r[3])
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(n => n, n => orientations[n], StringComparer.OrdinalIgnoreCase)),
            StringComparer.OrdinalIgnoreCase);
    }

    private static Dictionary<string, ((double[] A1, double[] A2)? Axes, List<int>? ElemIds)> ParseShellOrientationDeck(string deckText)
    {
        var lines = deckText.Replace("\r\n", "\n").Split('\n').Select(l => l.Trim()).ToArray();
        static Dictionary<string, string> Params(string line) => line.Split(',').Skip(1)
            .Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
            .ToDictionary(p => p[0].Trim().ToLowerInvariant(), p => p[1].Trim());

        var elsets = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        var orientations = new Dictionary<string, (double[] A1, double[] A2)>(StringComparer.OrdinalIgnoreCase);
        var sections = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

        int i = 0;
        while (i < lines.Length)
        {
            string lower = lines[i].ToLowerInvariant();
            if (lower.StartsWith("*elset"))
            {
                string name = Params(lines[i])["elset"];
                var ids = new List<int>();
                i++;
                while (i < lines.Length && !lines[i].StartsWith('*'))
                {
                    foreach (var tok in lines[i].Split(',', StringSplitOptions.RemoveEmptyEntries))
                        if (int.TryParse(tok.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id)) ids.Add(id);
                    i++;
                }
                elsets[name] = ids;
                continue;
            }
            if (lower.StartsWith("*orientation"))
            {
                var vals = lines[i + 1].Split(',').Select(v => double.Parse(v.Trim(), CultureInfo.InvariantCulture)).ToArray();
                orientations[Params(lines[i])["name"]] = (vals[..3], vals[3..6]);
            }
            if (lower.StartsWith("*shell section"))
            {
                var p = Params(lines[i]);
                sections[p["elset"]] = p.GetValueOrDefault("orientation");
            }
            i++;
        }

        return sections.ToDictionary(
            kv => kv.Key,
            kv => (kv.Value != null ? orientations[kv.Value] : ((double[], double[])?)null, elsets.GetValueOrDefault(kv.Key)),
            StringComparer.OrdinalIgnoreCase);
    }

    private static void RunCompositeSectionsAndParametersChecks(string root, string basePma, Action<bool, string> check)
    {
        int seq = 0;
        string Next() => Path.Combine(root, $"cs-{++seq}.pma");
        string cur = basePma;

        // Add orthotropic lamina materials
        string p1 = Next();
        ProjectComposites.SaveElasticLaminaCopy(cur, p1, "Ply", 140000, 10000, 0.3, 5000, 5000, 3500);
        cur = p1;
        string p2 = Next();
        ProjectComposites.SaveElasticLaminaCopy(cur, p2, "Ply_2", 40000, 10000, 0.3, 4000, 4000, 3500);
        cur = p2;

        // Cholesky stability refusal on invalid lamina (e.g. nu12 too large -> non positive definite)
        string? badLamina = RaisedMessage(() => ProjectComposites.SaveElasticLaminaCopy(cur, Next(), "BadLam", 10000, 10000, 0.99, 5000, 5000, 5000));
        check(badLamina != null, "M10 ElasticLamina refuses thermodynamically unstable / non-positive-definite constants");

        // Verify v23 = E2/(2*G23) - 1
        var ov0 = ProjectComposites.ReadOverview(cur);
        var plyLam = ov0.LaminaMaterials.Single(m => m.Name == "Ply");
        double expectedNu23 = 10000.0 / (2.0 * 3500.0) - 1.0;
        check(Math.Abs(plyLam.Nu23 - expectedNu23) < 1e-12, "M10 ElasticLamina computes v23 = E2/(2*G23) - 1");

        // Switch parabolic_quad to S8 -> composite section MUST be refused naming S8R & 'region'
        var partNames = StaticProjectArchive.Open(cur).Model.Mesh.Parts.Keys.ToArray();
        string pS8 = Next();
        ProjectComposites.SetPartShellElementTypeCopy(cur, pS8, partNames, "parabolic_quad", "S8");
        string? s8Msg = RaisedMessage(() => ProjectComposites.AddCompositeShellSectionCopy(
            pS8, Next(), "BadS8", RegionTypeEnum.ElementSetName, "PLATE", [new("Ply", "0.25", "0")]));
        check(s8Msg != null && s8Msg.Contains("S8R") && s8Msg.Contains("'region'"),
            "M10 composite section on S8 elements refused naming S8R and 'region': " + s8Msg);

        // Switch back to S8R
        string pS8R = Next();
        ProjectComposites.SetPartShellElementTypeCopy(pS8, pS8R, partNames, "parabolic_quad", "S8R");
        cur = pS8R;

        // Clear auto-generated default sections for clean composite test
        foreach (string secName in StaticProjectArchive.Open(cur).Model.Sections.Keys.ToArray())
        {
            string next = Next();
            ProjectComposites.RemoveSectionCopy(cur, next, secName);
            cur = next;
        }

        // Add symmetric [0.25/0°, 0.25/90°]s laminate on PLATE
        string pPlate = Next();
        ProjectComposites.AddCompositeShellSectionCopy(cur, pPlate, "Sec_Plate", RegionTypeEnum.ElementSetName, "PLATE",
            [new("Ply", "0.25", "0"), new("Ply_2", "0.25", "90")], symmetric: true);
        cur = pPlate;

        var ov1 = ProjectComposites.ReadOverview(cur);
        var plateSec = ov1.CompositeSections.Single(s => s.Name == "Sec_Plate");
        check(plateSec.Symmetric && Math.Abs(plateSec.TotalThickness - 1.0) < 1e-12 && plateSec.SolverLayerCount == 4 &&
              plateSec.MaterialName == "Ply" && plateSec.Valid,
            "M10 symmetric [0.25/0, 0.25/90]s layup has 4 solver layers, total thickness 1.0, material Ply");

        // Partial replace keeping layers & symmetry
        string pOff = Next();
        ProjectComposites.ReplaceCompositeShellSectionCopy(cur, pOff, "Sec_Plate", offsetExpr: "0.5");
        var plateOff = ProjectComposites.ReadOverview(pOff).CompositeSections.Single(s => s.Name == "Sec_Plate");
        check(plateOff.Symmetric && plateOff.Layers.Length == 2 && Math.Abs(plateOff.Offset - 0.5) < 1e-12,
            "M10 ReplaceCompositeShellSectionCopy keeps layers and symmetry when only offset changes");

        // Refuse ReplaceShellSectionCopy on a CompositeShellSection naming add_composite_shell
        string? wrongReplace = RaisedMessage(() => ProjectComposites.ReplaceShellSectionCopy(pOff, Next(), "Sec_Plate", thicknessExpr: "2"));
        check(wrongReplace != null && wrongReplace.Contains("is made by add_composite_shell"),
            "M10 ReplaceShellSectionCopy refuses CompositeShellSection naming add_composite_shell");

        // Layer refusals
        check((RaisedMessage(() => ProjectComposites.AddCompositeShellSectionCopy(cur, Next(), "Bad1", RegionTypeEnum.ElementSetName, "PLATE", [])) ?? "").Contains("'layers'"),
            "M10 empty layers refused naming 'layers'");
        check((RaisedMessage(() => ProjectComposites.AddCompositeShellSectionCopy(cur, Next(), "Bad2", RegionTypeEnum.ElementSetName, "PLATE", [new("NoSuchMat", "0.25", "0")])) ?? "").Contains("'layers[0]'"),
            "M10 unknown layer material refused naming 'layers[0]'");
        check((RaisedMessage(() => ProjectComposites.AddCompositeShellSectionCopy(cur, Next(), "Bad3", RegionTypeEnum.ElementSetName, "PLATE", [new("Ply", "0", "0")])) ?? "").Contains("'layers[0]'"),
            "M10 zero thickness refused naming 'layers[0]'");
        check((RaisedMessage(() => ProjectComposites.AddCompositeShellSectionCopy(cur, Next(), "Bad4", RegionTypeEnum.ElementSetName, "PLATE", [new("Ply", "0.25", "=NoSuchParam")])) ?? "").Contains("'layers[0]'"),
            "M10 unknown parameter equation refused naming 'layers[0]'");

        // Inclined CS + MaterialOrientation + parameter =Angle + Cylinder composite
        double[][] r = InclinedRotation();
        double[] origin = [0, 200, 0];
        string pCs = Next();
        ProjectCoordinateSystems.AddCopy(cur, pCs, new("CS_Inclined", "Rectangular",
            origin[0], origin[1], origin[2],
            origin[0] + r[0][0], origin[1] + r[1][0], origin[2] + r[2][0],
            origin[0] + r[0][1], origin[1] + r[1][1], origin[2] + r[2][1]));
        cur = pCs;

        string pOri = Next();
        ProjectComposites.AddOrientationCopy(cur, pOri, "Ori_Inclined", RegionTypeEnum.ElementSetName, "INCLINED", "CS_Inclined");
        cur = pOri;

        string pParam1 = Next();
        ProjectComposites.AddParameterCopy(cur, pParam1, "PlyT", "0.3");
        cur = pParam1;
        string pParam2 = Next();
        ProjectComposites.AddParameterCopy(cur, pParam2, "PlyAngle", "30");
        cur = pParam2;

        string pIncl = Next();
        ProjectComposites.AddCompositeShellSectionCopy(cur, pIncl, "Sec_Inclined", RegionTypeEnum.ElementSetName, "INCLINED",
            [new("Ply", "=PlyT", "=PlyAngle"), new("Ply", "0.2", "0")]);
        cur = pIncl;

        string pCyl = Next();
        ProjectComposites.AddCompositeShellSectionCopy(cur, pCyl, "Sec_Cylinder", RegionTypeEnum.ElementSetName, "CYLINDER",
            [new("Ply", "0.5", "0")]);
        cur = pCyl;

        // Check exported deck (mirrors Test_Model_Composite_Sections.py:test_deck)
        string deck1 = StaticModelMetadata.ExportInput(StaticProjectArchive.Open(cur).Model);
        var parsed1 = ParseCompositeDeck(deck1);
        var plateGroups = parsed1.Where(kv => kv.Key.StartsWith("Sec_Plate", StringComparison.OrdinalIgnoreCase)).ToList();
        check(plateGroups.Count == 1, "M10 flat PLATE exports as 1 composite orientation group");
        var plateGrp = plateGroups[0].Value;
        check(plateGrp.Rows.Count == 4 && plateGrp.Orientations.Count == 2 &&
              plateGrp.Rows[0][2].Equals("Ply", StringComparison.OrdinalIgnoreCase) &&
              plateGrp.Rows[1][2].Equals("Ply_2", StringComparison.OrdinalIgnoreCase) &&
              plateGrp.Rows[2][2].Equals("Ply_2", StringComparison.OrdinalIgnoreCase) &&
              plateGrp.Rows[3][2].Equals("Ply", StringComparison.OrdinalIgnoreCase) &&
              CloseVec(plateGrp.Orientations[plateGrp.Rows[0][3]].A1, [1, 0, 0]) &&
              CloseVec(plateGrp.Orientations[plateGrp.Rows[1][3]].A1, [0, 1, 0]),
            "M10 symmetric PLATE deck writes mirrored 4 plies sharing 2 orientations ([1,0,0] & [0,1,0])");

        var inclGrp = parsed1.Single(kv => kv.Key.StartsWith("Sec_Inclined", StringComparison.OrdinalIgnoreCase)).Value;
        double c30 = Math.Cos(30 * Math.PI / 180.0), s30 = Math.Sin(30 * Math.PI / 180.0);
        double[] exp30 = [c30 * r[0][0] + s30 * r[0][1], c30 * r[1][0] + s30 * r[1][1], c30 * r[2][0] + s30 * r[2][1]];
        check(CloseVec(inclGrp.Orientations[inclGrp.Rows[0][3]].A1, exp30) &&
              CloseVec(inclGrp.Orientations[inclGrp.Rows[1][3]].A1, [r[0][0], r[1][0], r[2][0]]),
            "M10 INCLINED composite layer axes match rotated local CS + parameter =PlyAngle (30°)");

        var cylGroups = parsed1.Where(kv => kv.Key.StartsWith("Sec_Cylinder", StringComparison.OrdinalIgnoreCase)).ToList();
        check(cylGroups.Count > 1, $"M10 CYLINDER composite splits into multiple orientation groups ({cylGroups.Count})");

        // Parameter regeneration (inline "PlyT=0.4; PlyAngle=60" AND .pmp semicolon file format!)
        string pRegen1 = Next();
        int cnt1 = ProjectComposites.RegenerateParametersCopy(cur, pRegen1, "PlyT=0.4; PlyAngle=60");
        check(cnt1 == 2, "M10 inline parameter regeneration updates 2 parameters");
        string deck2 = StaticModelMetadata.ExportInput(StaticProjectArchive.Open(pRegen1).Model);
        var inclGrp2 = ParseCompositeDeck(deck2).Single(kv => kv.Key.StartsWith("Sec_Inclined", StringComparison.OrdinalIgnoreCase)).Value;
        double c60 = Math.Cos(60 * Math.PI / 180.0), s60 = Math.Sin(60 * Math.PI / 180.0);
        double[] exp60 = [c60 * r[0][0] + s60 * r[0][1], c60 * r[1][0] + s60 * r[1][1], c60 * r[2][0] + s60 * r[2][1]];
        check(Math.Abs(double.Parse(inclGrp2.Rows[0][0], CultureInfo.InvariantCulture) - 0.4) < 1e-9 &&
              CloseVec(inclGrp2.Orientations[inclGrp2.Rows[0][3]].A1, exp60),
            "M10 regenerated parameters update exported thickness (0.4) and rotated layer axis (60°)");

        string pRegen2 = Next();
        ProjectComposites.RegenerateParametersCopy(pRegen1, pRegen2, "$Name;Value/Equation;Evaluates to\nPlyT;0.35;0.35\nPlyAngle;-45;-45\n");
        string deck3 = StaticModelMetadata.ExportInput(StaticProjectArchive.Open(pRegen2).Model);
        var inclGrp3 = ParseCompositeDeck(deck3).Single(kv => kv.Key.StartsWith("Sec_Inclined", StringComparison.OrdinalIgnoreCase)).Value;
        double cm45 = Math.Cos(-45 * Math.PI / 180.0), sm45 = Math.Sin(-45 * Math.PI / 180.0);
        double[] expM45 = [cm45 * r[0][0] + sm45 * r[0][1], cm45 * r[1][0] + sm45 * r[1][1], cm45 * r[2][0] + sm45 * r[2][1]];
        check(Math.Abs(double.Parse(inclGrp3.Rows[0][0], CultureInfo.InvariantCulture) - 0.35) < 1e-9 &&
              CloseVec(inclGrp3.Orientations[inclGrp3.Rows[0][3]].A1, expM45),
            "M10 .pmp batch regeneration updates thickness (0.35) and layer axis (-45°) across v37/v38 archive");

        // Exact multi-material sandwich mass & missing-density warning (Test_Model_Composite_Sections.py:test_mass)
        string pMass = Next();
        double skinRho = 1.6e-9, coreRho = 1.0e-10;
        ProjectComposites.SaveElasticLaminaCopy(basePma, pMass, "Skin", 140000, 10000, 0.3, 5000, 5000, 3500, skinRho);
        string pMass2 = Next();
        ProjectMaterials.AddElasticCopy(pMass, pMass2, "Core", 100, 0.3);
        string pMass3 = Next();
        ProjectMaterials.SaveElasticDensityCopy(pMass2, pMass3, "Core", 100, 0.3, coreRho);
        string pMass4 = Next();
        ProjectComposites.AddCompositeShellSectionCopy(pMass3, pMass4, "Sandwich", RegionTypeEnum.ElementSetName, "PLATE",
            [new("Skin", "0.5", "0"), new("Core", "2", "0")], symmetric: true);

        var massModel = StaticProjectArchive.Open(pMass4).Model;
        var plateElemSet = massModel.Mesh.ElementSets["PLATE"].Labels.ToHashSet();
        string platePartName = massModel.Mesh.Parts.Values.Single(p => p.Labels.ToHashSet().SetEquals(plateElemSet)).Name;
        var massOv = ProjectComposites.ReadOverview(massModel);
        var platePart = massOv.ShellParts.Single(sp => sp.PartName == platePartName);
        double expectedMass = platePart.SurfaceArea * 2.0 * (0.5 * skinRho + 2.0 * coreRho);
        check(platePart.Mass.HasValue && Math.Abs(platePart.Mass.Value - expectedMass) <= 1e-9 * expectedMass && platePart.MassWarnings.Length == 0,
            $"M10 exact multi-material sandwich mass matches analytic {expectedMass:G9} (got {platePart.Mass})");

        string pDry1 = Next();
        ProjectMaterials.AddElasticCopy(pMass4, pDry1, "Dry", 100, 0.3);
        string pDry2 = Next();
        ProjectComposites.ReplaceCompositeShellSectionCopy(pDry1, pDry2, "Sandwich",
            layers: [new("Skin", "0.5", "0"), new("Dry", "2", "0")]);
        var dryPart = ProjectComposites.ReadOverview(pDry2).ShellParts.Single(sp => sp.PartName == platePart.PartName);
        string warnJoined = string.Join(" ", dryPart.MassWarnings);
        check(dryPart.Mass == null && warnJoined.Contains("Dry") && warnJoined.Contains("Sandwich") && !warnJoined.Contains("Skin"),
            "M10 missing layer density clears mass and emits warning naming Dry and Sandwich (not Skin)");
    }

    private static void RunMaterialOrientationChecks(string root, string basePma, Action<bool, string> check)
    {
        int seq = 0;
        string Next() => Path.Combine(root, $"mo-{++seq}.pma");
        string cur = basePma;

        // Clear default sections and build plain shell sections with ElasticLamina
        foreach (string secName in StaticProjectArchive.Open(cur).Model.Sections.Keys.ToArray())
        {
            string next = Next();
            ProjectComposites.RemoveSectionCopy(cur, next, secName);
            cur = next;
        }
        string pMat = Next();
        ProjectComposites.SaveElasticLaminaCopy(cur, pMat, "Ply", 140000, 10000, 0.3, 5000, 5000, 3500);
        cur = pMat;
        foreach (string reg in new[] { "PLATE", "INCLINED", "CYLINDER" })
        {
            string next = Next();
            ProjectComposites.AddShellSectionCopy(cur, next, "Sh_" + reg, "Ply", RegionTypeEnum.ElementSetName, reg, "1");
            cur = next;
        }

        // Local rectangular CS for INCLINED and cylindrical CS for CYLINDER
        double[][] r = InclinedRotation();
        string pCs1 = Next();
        ProjectCoordinateSystems.AddCopy(cur, pCs1, new("CS_Incl", "Rectangular",
            0, 200, 0, r[0][0], 200 + r[1][0], r[2][0], r[0][1], 200 + r[1][1], r[2][1]));
        cur = pCs1;
        string pCs2 = Next();
        ProjectCoordinateSystems.AddCopy(cur, pCs2, new("CS_Cyl", "Cylindrical",
            300, 0, 0, 301, 0, 0, 300, 1, 0));
        cur = pCs2;

        // Defaults + equation replace
        string p1 = Next();
        ProjectComposites.AddOrientationCopy(cur, p1, "Ori_Plate", RegionTypeEnum.ElementSetName, "PLATE");
        cur = p1;
        var o1 = ProjectComposites.ReadOverview(cur).MaterialOrientations.Single(o => o.Name == "Ori_Plate");
        check(o1.CoordinateSystemName == "Global" && o1.ReferenceAxis == "X" && Math.Abs(o1.RotationAngleDeg) < 1e-12 &&
              o1.SymbolDensity == 50 && o1.Valid && o1.Active,
            "M10 MaterialOrientation defaults to Global, X, 0°, density 50%, valid & active");

        string p2 = Next();
        ProjectComposites.ReplaceOrientationCopy(cur, p2, "Ori_Plate", rotationAngleExpr: "=15*2", symbolDensity: 25);
        var o2 = ProjectComposites.ReadOverview(p2).MaterialOrientations.Single(o => o.Name == "Ori_Plate");
        check(o2.ReferenceAxis == "X" && Math.Abs(o2.RotationAngleDeg - 30) < 1e-12 &&
              o2.RotationAngleEquation == "=15*2" && o2.SymbolDensity == 25,
            "M10 MaterialOrientation replace keeps axis, evaluates =15*2 -> 30° and sets symbol density 25%");

        // Refusals matching Test_Model_Material_Orientations.py
        check((RaisedMessage(() => ProjectComposites.AddOrientationCopy(cur, Next(), "Bad", RegionTypeEnum.ElementSetName, "PLATE", referenceAxis: "W")) ?? "").Contains("'reference_axis'"),
            "M10 invalid reference_axis refused naming 'reference_axis'");
        check((RaisedMessage(() => ProjectComposites.AddOrientationCopy(cur, Next(), "Bad", RegionTypeEnum.ElementSetName, "PLATE", coordinateSystemName: "NoSuchCS")) ?? "").Contains("'coordinate_system_name'"),
            "M10 unknown CS refused naming 'coordinate_system_name'");
        check((RaisedMessage(() => ProjectComposites.AddOrientationCopy(cur, Next(), "Bad", RegionTypeEnum.ElementSetName, "PLATE", rotationAngleExpr: "=NoSuchParam")) ?? "").Contains("'rotation_angle_deg'"),
            "M10 unknown parameter angle refused naming 'rotation_angle_deg'");
        check((RaisedMessage(() => ProjectComposites.AddOrientationCopy(cur, Next(), "Bad", RegionTypeEnum.ElementSetName, "PLATE", symbolDensity: 101)) ?? "").Contains("'symbol_density'"),
            "M10 out-of-range symbol_density refused naming 'symbol_density'");
        check((RaisedMessage(() => ProjectComposites.AddOrientationCopy(cur, Next(), "Ori_Plate", RegionTypeEnum.ElementSetName, "PLATE")) ?? "").Contains("already exists"),
            "M10 duplicate orientation name refused naming 'already exists'");

        // Overlap precedence + deactivation + duplicate + rename
        string pOv = Next();
        ProjectComposites.AddOrientationCopy(cur, pOv, "Ori_Overlap", RegionTypeEnum.ElementSetName, "PLATE", rotationAngleExpr: "90");
        var deckOv = ParseShellOrientationDeck(StaticModelMetadata.ExportInput(StaticProjectArchive.Open(pOv).Model));
        var plateEntry = deckOv.Single(kv => kv.Key.StartsWith("Sh_PLATE", StringComparison.OrdinalIgnoreCase)).Value;
        check(plateEntry.Axes.HasValue && CloseVec(plateEntry.Axes.Value.A1, [0, 1, 0]),
            "M10 later active MaterialOrientation overrides earlier overlapping orientation (90° -> [0,1,0])");

        string pOff = Next();
        ProjectComposites.SetOrientationActiveCopy(pOv, pOff, "Ori_Overlap", false);
        var deckOff = ParseShellOrientationDeck(StaticModelMetadata.ExportInput(StaticProjectArchive.Open(pOff).Model));
        var plateOff = deckOff.Single(kv => kv.Key.StartsWith("Sh_PLATE", StringComparison.OrdinalIgnoreCase)).Value;
        check(plateOff.Axes.HasValue && CloseVec(plateOff.Axes.Value.A1, [1, 0, 0]),
            "M10 deactivating overlapping MaterialOrientation restores earlier orientation ([1,0,0])");

        string pDup = Next();
        ProjectComposites.DuplicateOrientationCopy(cur, pDup, "Ori_Plate", "Ori_Plate_Copy");
        string pRen = Next();
        ProjectComposites.RenameOrientationCopy(pDup, pRen, "Ori_Plate_Copy", "Ori_Plate_Renamed");
        check(ProjectComposites.ReadOverview(pRen).MaterialOrientations.Any(o => o.Name == "Ori_Plate_Renamed"),
            "M10 MaterialOrientation duplicate and rename succeed");

        // Cylindrical CS with Y axis -> 8 orientation groups × 2 elements with tangential axis 1 & axial axis 2 [0,0,1]
        string pCyl = Next();
        ProjectComposites.AddOrientationCopy(cur, pCyl, "Ori_Cyl", RegionTypeEnum.ElementSetName, "CYLINDER", "CS_Cyl", "Y", "0");
        var deckCyl = ParseShellOrientationDeck(StaticModelMetadata.ExportInput(StaticProjectArchive.Open(pCyl).Model));
        var cylGroups = deckCyl.Where(kv => kv.Key.StartsWith("Sh_CYLINDER", StringComparison.OrdinalIgnoreCase)).ToList();
        check(cylGroups.Count == 8 && cylGroups.All(g => g.Value.ElemIds?.Count == 2 && g.Value.Axes.HasValue && CloseVec(g.Value.Axes.Value.A2, [0, 0, 1], 1e-4)),
            $"M10 cylindrical CS Y-axis groups 16 CYLINDER shells into 8×2 tangential/axial groups (got {cylGroups.Count})");

        // 3D glyph computation check
        var glyphs = ProjectComposites.ComputeOrientationGlyphs(StaticProjectArchive.Open(pCyl).Model);
        check(glyphs.Length >= 8 && glyphs.All(g => Math.Abs(g.Axis1.Sum(x => x * x) - 1.0) < 1e-6 &&
              Math.Abs(g.Axis1[0] * g.Axis2[0] + g.Axis1[1] * g.Axis2[1] + g.Axis1[2] * g.Axis2[2]) < 1e-6),
            "M10 ComputeOrientationGlyphs emits unit orthonormal 3D fiber triads");
    }

    private static void RunOfflineFailureCriteriaChecks(Action<bool, string> check)
    {
        // Always runs even when ccx is absent (CI-safe): verify MaxStress, TsaiHill, TsaiWu, Hashin formulas
        var strength = new PlyStrength(1500, 1200, 50, 250, 70, 40, -0.5);

        CompositeFailureCalculator.Evaluate(CompositeFailureCriterionEnum.MaxStress, 140.6, 2.41, 0, strength, out double fiMs1, out double rfMs1, out int modeMs1);
        check(modeMs1 == 1 && Math.Abs(fiMs1 - 140.6 / 1500.0) < 1e-6 && Math.Abs(rfMs1 - 1500.0 / 140.6) < 1e-5,
            "M10 offline MaxStress fiber tension mode=1, FI=S11/Xt, RF=Xt/S11");

        CompositeFailureCalculator.Evaluate(CompositeFailureCriterionEnum.MaxStress, -2.41, 10.15, 0, strength, out double fiMs2, out _, out int modeMs2);
        check(modeMs2 == 3 && Math.Abs(fiMs2 - 10.15 / 50.0) < 1e-6,
            "M10 offline MaxStress matrix tension mode=3, FI=S22/Yt");

        CompositeFailureCalculator.Evaluate(CompositeFailureCriterionEnum.TsaiWu, 140.6, 2.41, 0, strength, out double fiTw, out double rfTw, out _);
        check(double.IsFinite(fiTw) && fiTw > 0 && double.IsFinite(rfTw) && rfTw > 1,
            "M10 offline TsaiWu produces positive finite FI and RF > 1");

        CompositeFailureCalculator.Evaluate(CompositeFailureCriterionEnum.TsaiHill, 140.6, 2.41, 0, strength, out double fiTh, out double rfTh, out _);
        check(double.IsFinite(fiTh) && fiTh > 0 && Math.Abs(rfTh - 1.0 / Math.Sqrt(fiTh)) < 1e-6,
            "M10 offline TsaiHill produces consistent FI and RF = 1/sqrt(FI)");

        CompositeFailureCalculator.Evaluate(CompositeFailureCriterionEnum.Hashin, 140.6, 2.41, 0, strength, out double fiHa, out double rfHa, out int modeHa);
        check(modeHa == 1 && double.IsFinite(fiHa) && Math.Abs(rfHa - 1.0 / Math.Sqrt(fiHa)) < 1e-6,
            "M10 offline Hashin evaluates fiber tension mode and consistent RF");
    }

    private static void RunDiscreteOrientationsXmlChecks(string root, string basePma, Action<bool, string> check)
    {
        string pLam = Path.Combine(root, "disc-lam.pma");
        ProjectComposites.SaveElasticLaminaCopy(basePma, pLam, "Ply", 140000, 10000, 0.3, 5000, 5000, 3500);

        string xml = """
            <DiscreteOrientations>
              <GlobalRosette X="1" Y="0" Z="0" />
              <Units Length="mm" Angle="deg" />
              <StackingPoint Id="1">
                <Position X="25" Y="25" Z="0" />
                <Stacking>
                  <Layer Angle="0" Thickness="0.5" />
                  <Layer Angle="90" Thickness="0.5" />
                </Stacking>
              </StackingPoint>
              <StackingPoint Id="2">
                <Position X="75" Y="25" Z="0" />
                <Stacking MaterialRefDirX="0.70710678" MaterialRefDirY="0.70710678" MaterialRefDirZ="0">
                  <Layer Angle="0" Thickness="0.5" />
                  <Layer Angle="45" Thickness="0.5" />
                </Stacking>
              </StackingPoint>
            </DiscreteOrientations>
            """;

        string pDisc = Path.Combine(root, "disc-mapped.pma");
        var report = ProjectComposites.ImportDiscreteOrientationsXmlCopy(
            pLam, pDisc, xml, RegionTypeEnum.ElementSetName, "PLATE", "Ply", "DZ", symmetric: false);

        check(report.TotalShellElementsMapped == 8 && report.Zones.Length == 2 &&
              report.Zones.Sum(z => z.ElementCount) == 8 &&
              report.UnitsLength == "mm" && report.UnitsAngle == "deg",
            $"M10-T03 DiscreteOrientations XML maps 8 PLATE elements into 2 nearest stacking-point zones");
        check(CloseVec(report.Zones[0].ReferenceDirection, [1, 0, 0], 1e-5) &&
              CloseVec(report.Zones[1].ReferenceDirection, [Math.Sqrt(0.5), Math.Sqrt(0.5), 0], 1e-4),
            "M10-T03 DiscreteOrientations falls back to GlobalRosette when MaterialRefDir omitted and normalizes explicit MaterialRefDir");

        // Verify deck exports cleanly after discrete XML mapping
        string deck = StaticModelMetadata.ExportInput(StaticProjectArchive.Open(pDisc).Model);
        check(deck.Contains("DZ_SP1_SEC") && deck.Contains("DZ_SP2_SEC"),
            "M10-T03 mapped discrete zones export into valid CalculiX composite deck");

        // Refuse XXE / DOCTYPE
        string? xxe = RaisedMessage(() => ProjectComposites.ImportDiscreteOrientationsXmlCopy(
            pLam, Path.Combine(root, "disc-xxe.pma"), "<!DOCTYPE foo [<!ENTITY xxe 'bad'>]><DiscreteOrientations/>",
            RegionTypeEnum.ElementSetName, "PLATE", "Ply"));
        check(xxe != null && xxe.Contains("DOCTYPE", StringComparison.OrdinalIgnoreCase),
            "M10-T03 DiscreteOrientations XML refuses DOCTYPE/ENTITY declarations");
    }

    private static async Task RunLiveCompositeSolveAndCodeAsterChecks(string root, string basePma, Action<bool, string> check)
    {
        // Build exact Test_Result_Composite.py model:
        // Ply: ElasticLamina([140000, 10000, 0.3, 5000, 5000, 3333.333333, 0]) + CompositeStrength(1500, 1200, 50, 250, 70, 40, -0.5)
        // Iso: Elastic(200000, 0.3)
        // PLATE: symmetric [0.5/0°, 0.5/90°]s (4 solver layers, total thickness 2.0), pulled to u1 = 0.1 at x = 100
        // INCLINED & CYLINDER: Iso, fixed
        int seq = 0;
        string Next() => Path.Combine(root, $"res-{++seq}.pma");
        string cur = basePma;

        foreach (string secName in StaticProjectArchive.Open(cur).Model.Sections.Keys.ToArray())
        {
            string n = Next();
            ProjectComposites.RemoveSectionCopy(cur, n, secName);
            cur = n;
        }

        string p1 = Next();
        ProjectComposites.SaveElasticLaminaCopy(cur, p1, "Ply", 140000, 10000, 0.3, 5000, 5000, 3333.333333);
        cur = p1;
        string p2 = Next();
        ProjectComposites.SaveCompositeStrengthCopy(cur, p2, "Ply", 1500, 1200, 50, 250, 70, 40, -0.5);
        cur = p2;
        string p3 = Next();
        ProjectMaterials.AddElasticCopy(cur, p3, "Iso", 200000, 0.3);
        cur = p3;

        string p4 = Next();
        ProjectComposites.AddCompositeShellSectionCopy(cur, p4, "Laminate_Plate", RegionTypeEnum.ElementSetName, "PLATE",
            [new("Ply", "0.5", "0"), new("Ply", "0.5", "90")], symmetric: true);
        cur = p4;
        string p5 = Next();
        ProjectComposites.AddShellSectionCopy(cur, p5, "Shell_Inclined", "Iso", RegionTypeEnum.ElementSetName, "INCLINED", "1");
        cur = p5;
        string p6 = Next();
        ProjectComposites.AddShellSectionCopy(cur, p6, "Shell_Cylinder", "Iso", RegionTypeEnum.ElementSetName, "CYLINDER", "1");
        cur = p6;

        // Add boundary conditions matching Test_Result_Composite.py directly onto the reopened model and save via ProjectEdits
        var reopened = StaticProjectArchive.Open(cur);
        var model = reopened.Model;
        var plateNodes = model.Mesh.ElementSets["PLATE"].Labels.SelectMany(id => model.Mesh.Elements[id].NodeIds).Distinct().ToArray();
        var leftNodes = plateNodes.Where(id => Math.Abs(model.Mesh.Nodes[id].X) < 1e-6).Order().ToArray();
        var rightNodes = plateNodes.Where(id => Math.Abs(model.Mesh.Nodes[id].X - 100.0) < 1e-6).Order().ToArray();
        var originNode = plateNodes.Where(id => Math.Abs(model.Mesh.Nodes[id].X) < 1e-6 && Math.Abs(model.Mesh.Nodes[id].Y) < 1e-6).Order().ToArray();
        var otherNodes = model.Mesh.ElementSets["INCLINED"].Labels.Concat(model.Mesh.ElementSets["CYLINDER"].Labels)
            .SelectMany(id => model.Mesh.Elements[id].NodeIds).Distinct().Order().ToArray();

        model.Mesh.NodeSets.Add("NS_LEFT", new FeNodeSet("NS_LEFT", leftNodes));
        model.Mesh.NodeSets.Add("NS_RIGHT", new FeNodeSet("NS_RIGHT", rightNodes));
        model.Mesh.NodeSets.Add("NS_ORIGIN", new FeNodeSet("NS_ORIGIN", originNode));
        model.Mesh.NodeSets.Add("NS_PLATE", new FeNodeSet("NS_PLATE", plateNodes.Order().ToArray()));
        model.Mesh.NodeSets.Add("NS_OTHER", new FeNodeSet("NS_OTHER", otherNodes));

        var step = (StaticStep)model.StepCollection.StepsList.Single();
        var bcLeft = new DisplacementRotation("BC_Left", "NS_LEFT", RegionTypeEnum.NodeSetName, false, false, 0);
        bcLeft.U1.SetEquationFromValue(0);
        var bcRight = new DisplacementRotation("BC_Right", "NS_RIGHT", RegionTypeEnum.NodeSetName, false, false, 0);
        bcRight.U1.SetEquationFromValue(0.1);
        var bcOrigin = new DisplacementRotation("BC_Origin", "NS_ORIGIN", RegionTypeEnum.NodeSetName, false, false, 0);
        bcOrigin.U2.SetEquationFromValue(0);
        var bcPlateZ = new DisplacementRotation("BC_PlateZ", "NS_PLATE", RegionTypeEnum.NodeSetName, false, false, 0);
        bcPlateZ.U3.SetEquationFromValue(0);
        var bcOther = new FixedBC("BC_Other", "NS_OTHER", RegionTypeEnum.NodeSetName, false);
        step.AddBoundaryCondition(bcLeft);
        step.AddBoundaryCondition(bcRight);
        step.AddBoundaryCondition(bcOrigin);
        step.AddBoundaryCondition(bcPlateZ);
        step.AddBoundaryCondition(bcOther);

        string modelReady = Next();
        ProjectEdits.SaveNew(modelReady, reopened);

        // M10-T04: Code_Aster layered composite shell handoff ZIP check (runs even without ccx or run_aster!)
        byte[] asterZip = ProjectSolverAdapters.BuildCodeAsterHandoffZip(StaticProjectArchive.Open(modelReady), "composite-test", 1);
        using (var zip = new ZipArchive(new MemoryStream(asterZip), ZipArchiveMode.Read))
        {
            string ReadEntry(string name)
            {
                var entry = zip.GetEntry(name);
                if (entry == null) return "";
                using var sr = new StreamReader(entry.Open(), Encoding.UTF8);
                return sr.ReadToEnd();
            }
            string comm = ReadEntry("analysis.comm");
            string msh = ReadEntry("mesh.msh");
            string manifestJson = ReadEntry("manifest.json");
            using var doc = JsonDocument.Parse(manifestJson);

            check(comm.Contains("LIRE_MAILLAGE(FORMAT='GMSH', UNITE=19)") &&
                  comm.Contains("MODELISATION='DKT'") &&
                  comm.Contains("ELAS_ORTH=_F(E_L=140000") &&
                  comm.Contains("DEFI_COMPOSITE(COUCHE=") &&
                  comm.Contains("AFFE_CARA_ELEM(MODELE=model, COQUE=") &&
                  comm.Contains("COQUE_NCOU=4") &&
                  comm.Contains("VECTEUR=") &&
                  comm.Contains("MECA_STATIQUE("),
                "M10-T04 Code_Aster composite .comm contains DKT, ELAS_ORTH, DEFI_COMPOSITE, COQUE_NCOU=4, VECTEUR, MECA_STATIQUE");
            check(msh.Contains("$MeshFormat") && msh.Contains("2.2 0 8") && msh.Contains("$PhysicalNames") && msh.Contains("\"G1\""),
                "M10-T04 Code_Aster bundle includes valid Gmsh MSH 2.2 mesh with shell orientation groups");
            check(doc.RootElement.GetProperty("executionStatus").GetString() == "blocked_unavailable" &&
                  doc.RootElement.GetProperty("qualificationStatus").GetString() == "unqualified_handoff_only" &&
                  doc.RootElement.GetProperty("hasCompositeShells").GetBoolean(),
                "M10-T04 Code_Aster manifest honestly reports blocked_unavailable and unqualified_handoff_only");
        }

        // Guard live CalculiX execution when ccx is unavailable (CI-safe under PATH=/nonexistent)
        bool hasCcx = ProjectSolverAdapters.ProbeCapabilities().Solvers.First(s => s.Id == "calculix").Available;
        if (!hasCcx) return;

        string jobRoot = Path.Combine(root, "jobs");
        Directory.CreateDirectory(jobRoot);
        var solveJob = ProjectService.PrepareSolve(modelReady, jobRoot);
        var solveRes = await solveJob.RunAsync();
        string frdPath = Path.Combine(solveJob.JobDirectory, "analysis.frd");
        check(solveRes.Status == ProjectSolveStatus.Succeeded && File.Exists(frdPath) && new FileInfo(frdPath).Length > 0,
            $"M10-T02 live CalculiX composite shell solve succeeded (status={solveRes.Status})");

        string solvedPma = Next();
        ProjectExternalResults.AttachCopy(modelReady, solvedPma, frdPath);
        var solvedProject = StaticProjectArchive.Open(solvedPma);

        // Hydrate & verify expanded composite layer parts & element sets
        var layersInfo = ProjectAdvancedPostProcessing.ReadCompositeLayers(solvedProject);
        check(layersInfo.HasShellResults && layersInfo.Groups.Length == 1 && layersInfo.Groups[0].Layers.Length == 4 &&
              layersInfo.LayerElementSets.Length == 4,
            "M10-T02 composite FRD hydration maps 4 expanded ply layers and 4 Section_LAYER-1..4 element sets");

        // Add PLY (material_axes), PLANE (shell_plane_stress), MS (MaxStress), TH (TsaiHill), TW (TsaiWu), HA (Hashin)
        var post = PostProcessingState.Empty;
        post = ProjectAdvancedPostProcessing.AddDerivedField(solvedProject, post, new("PLY", "material_axes", FieldName: "STRESS"));
        post = ProjectAdvancedPostProcessing.AddDerivedField(solvedProject, post, new("PLANE", "shell_plane_stress", FieldName: "STRESS"));
        post = ProjectAdvancedPostProcessing.AddDerivedField(solvedProject, post, new("MS", "composite_failure", FieldName: "STRESS", Criterion: "MaxStress"));
        post = ProjectAdvancedPostProcessing.AddDerivedField(solvedProject, post, new("TH", "composite_failure", FieldName: "STRESS", Criterion: "TsaiHill"));
        post = ProjectAdvancedPostProcessing.AddDerivedField(solvedProject, post, new("TW", "composite_failure", FieldName: "STRESS", Criterion: "TsaiWu"));
        post = ProjectAdvancedPostProcessing.AddDerivedField(solvedProject, post, new("HA", "composite_failure", FieldName: "STRESS", Criterion: "Hashin"));

        // Verify composite derived-field refusals (Test_Result_Composite.py:test_refusals)
        check((RaisedMessage(() => ProjectAdvancedPostProcessing.AddDerivedField(solvedProject, post, new("BAD1", "material_axes", FieldName: "DISP"))) ?? "").Contains("'field_name'"),
            "M10-T02 material_axes refuses vector DISP naming 'field_name'");
        check((RaisedMessage(() => ProjectAdvancedPostProcessing.AddDerivedField(solvedProject, post, new("BAD2", "shell_plane_stress", FieldName: "PLY"))) ?? "").Contains("'field_name'"),
            "M10-T02 shell_plane_stress refuses material_axes input PLY naming 'field_name'");
        check((RaisedMessage(() => ProjectAdvancedPostProcessing.AddDerivedField(solvedProject, post, new("BAD3", "composite_failure", FieldName: "STRESS", Criterion: "Puck"))) ?? "").Contains("'criterion'"),
            "M10-T02 composite_failure refuses unknown criterion 'Puck' naming 'criterion'");

        var hydrated = ProjectAdvancedPostProcessing.HydrateResults(solvedProject, post, out var statuses, out _);
        check(statuses.All(s => s.Valid), "M10-T02 all 6 composite derived fields evaluate cleanly");

        // Check units (ANGLE must be "°", failure outputs "/", PLY stress unit)
        var angleFd = hydrated.GetFieldData("PLANE", "ANGLE", 1, 1, true);
        var msFd = hydrated.GetFieldData("MS", "FAILURE_INDEX", 1, 1, true);
        check(hydrated.GetFieldUnitAbbreviation(angleFd) == "°" && hydrated.GetFieldUnitAbbreviation(msFd) == "/",
            "M10-T02 shell plane-stress ANGLE reports unit '°' and composite failure reports '/'");

        // Helper to read mean component value over a result element set
        double MeanOnSet(string field, string comp, string setName, out bool anyNaN, out bool allNaN)
        {
            var set = hydrated.Mesh.ElementSets[setName];
            int[] nodeIds = set.Labels.SelectMany(id => hydrated.Mesh.Elements[id].NodeIds).Distinct().ToArray();
            float[] vals = hydrated.GetValues(hydrated.GetFieldData(field, comp, 1, 1, true), nodeIds)!;
            anyNaN = vals.Any(float.IsNaN);
            allNaN = vals.All(float.IsNaN);
            var finite = vals.Where(float.IsFinite).ToArray();
            return finite.Length > 0 ? finite.Average() : double.NaN;
        }

        // Exact Test_Result_Composite.py numerical tolerances!
        // Layer 1 & 4 (0° plies): S11 ≈ 140.6 (±1%+0.05), S22 ≈ 2.41 (±3%+0.05), ANGLE ≈ 0°, MaxStress MODE=1, FI=S11/1500 (±1e-4)
        foreach (string layerSet in new[] { "Laminate_Plate_LAYER-1", "Laminate_Plate_LAYER-4" })
        {
            double s11 = MeanOnSet("PLY", "S11", layerSet, out bool nan1, out _);
            double s22 = MeanOnSet("PLY", "S22", layerSet, out bool nan2, out _);
            double ang = MeanOnSet("PLANE", "ANGLE", layerSet, out bool nanA, out _);
            double msFi = MeanOnSet("MS", "FAILURE_INDEX", layerSet, out _, out _);
            double msMode = MeanOnSet("MS", "MODE", layerSet, out _, out _);
            double twFi = MeanOnSet("TW", "FAILURE_INDEX", layerSet, out _, out _);
            double twRf = MeanOnSet("TW", "RESERVE_FACTOR", layerSet, out _, out _);
            double haFi = MeanOnSet("HA", "FAILURE_INDEX", layerSet, out _, out _);
            double haRf = MeanOnSet("HA", "RESERVE_FACTOR", layerSet, out _, out _);

            check(!nan1 && !nan2 && !nanA &&
                  Math.Abs(s11 - 140.6) <= 0.01 * 140.6 + 0.05 &&
                  Math.Abs(s22 - 2.41) <= 0.03 * 2.41 + 0.05 &&
                  Math.Abs(ang) < 0.25,
                $"M10-T02 {layerSet} (0°) matches oracle ply stress S11={s11:F2}, S22={s22:F3}, ANGLE={ang:F3}°");
            check(Math.Abs(msMode - 1.0) < 1e-4 && Math.Abs(msFi - s11 / 1500.0) < 5e-4,
                $"M10-T02 {layerSet} MaxStress MODE={msMode:F1}, FI={msFi:F6} matches S11/1500");

            CompositeFailureCalculator.Evaluate(CompositeFailureCriterionEnum.TsaiWu, s11, s22, 0, new PlyStrength(1500, 1200, 50, 250, 70, 40, -0.5),
                out double expTwFi, out double expTwRf, out _);
            CompositeFailureCalculator.Evaluate(CompositeFailureCriterionEnum.Hashin, s11, s22, 0, new PlyStrength(1500, 1200, 50, 250, 70, 40, -0.5),
                out double expHaFi, out double expHaRf, out _);
            check(Math.Abs(twFi - expTwFi) < 5e-3 && Math.Abs(twRf - expTwRf) / expTwRf < 5e-2 &&
                  Math.Abs(haFi - expHaFi) < 5e-3 && Math.Abs(haRf - expHaRf) / expHaRf < 5e-2,
                $"M10-T02 {layerSet} TsaiWu (FI={twFi:F5}, RF={twRf:F3}) and Hashin (FI={haFi:F5}, RF={haRf:F3}) match analytical formulas");
        }

        // Layer 2 & 3 (90° plies): S11 ≈ -2.41, S22 ≈ 10.15, ANGLE ≈ 90°, MaxStress MODE=3, FI=S22/50
        foreach (string layerSet in new[] { "Laminate_Plate_LAYER-2", "Laminate_Plate_LAYER-3" })
        {
            double s11 = MeanOnSet("PLY", "S11", layerSet, out bool nan1, out _);
            double s22 = MeanOnSet("PLY", "S22", layerSet, out bool nan2, out _);
            double ang = MeanOnSet("PLANE", "ANGLE", layerSet, out bool nanA, out _);
            double msFi = MeanOnSet("MS", "FAILURE_INDEX", layerSet, out _, out _);
            double msMode = MeanOnSet("MS", "MODE", layerSet, out _, out _);

            check(!nan1 && !nan2 && !nanA &&
                  Math.Abs(s11 - (-2.41)) <= 0.03 * 2.41 + 0.15 &&
                  Math.Abs(s22 - 10.15) <= 0.03 * 10.15 + 0.15 &&
                  Math.Abs(Math.Abs(ang) - 90.0) < 0.25,
                $"M10-T02 {layerSet} (90°) matches oracle ply stress S11={s11:F3}, S22={s22:F3}, ANGLE={ang:F3}°");
            check(Math.Abs(msMode - 3.0) < 1e-4 && Math.Abs(msFi - s22 / 50.0) < 1e-3,
                $"M10-T02 {layerSet} MaxStress MODE={msMode:F1}, FI={msFi:F6} matches S22/50");
        }

        // Unstressed CYLINDER (material Iso without CompositeStrength): PLY.S11 finite, TW.FAILURE_INDEX is NaN, PLANE.ANGLE is NaN
        var cylNodeIds = hydrated.Mesh.ElementSets["CYLINDER"].Labels
            .Where(id => hydrated.Mesh.Elements.ContainsKey(id))
            .SelectMany(id => hydrated.Mesh.Elements[id].NodeIds).Distinct().ToArray();
        var cylPly = hydrated.GetValues(hydrated.GetFieldData("PLY", "S11", 1, 1, true), cylNodeIds)!;
        var cylTw = hydrated.GetValues(hydrated.GetFieldData("TW", "FAILURE_INDEX", 1, 1, true), cylNodeIds)!;
        var cylAng = hydrated.GetValues(hydrated.GetFieldData("PLANE", "ANGLE", 1, 1, true), cylNodeIds)!;
        check(cylPly.All(float.IsFinite) && cylTw.All(float.IsNaN) && cylAng.All(float.IsNaN),
            "M10-T02 unstressed CYLINDER without strength has finite PLY.S11, NaN TW.FAILURE_INDEX, and NaN PLANE.ANGLE");

        // Verify VTK.js scene export works on expanded composite results + PLY & TW derived fields!
        string plyScene = Path.Combine(root, "ply-scene.pmxscn");
        var plyField = new ResultField("TW", "FAILURE_INDEX", 1, 1, 1f);
        ProjectScene.Export(solvedPma, plyScene, field: plyField, postProcessing: post);
        check(File.Exists(plyScene) && new FileInfo(plyScene).Length > 100,
            "M10-T02 expanded composite result + TsaiWu failure field exports to VTK.js scene");
    }
}
