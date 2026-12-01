using System.Globalization;
using System.Text;
using CaeMesh;
using PrePoMax.Application;

internal static class VertexMorphOptimizationChecks
{
    internal static void Run(Action<bool, string> check)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "prepomax-morph-checks-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            CheckScannerAndPatcher(tempDir, check);
            CheckC3D8MorphOperator(tempDir, check);
            CheckQuadraticC3D20MidSideConsistency(check);
            CheckScalarMorphOptimizer(check);
            CheckMultiSurfaceAndThinning(tempDir, check);
            CheckLargeFileAndSetLimits(tempDir, check);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void CheckScannerAndPatcher(string tempDir, Action<bool, string> check)
    {
        string inpPath = Path.Combine(tempDir, "nl_contact_beam.inp");
        string deckText = BuildC3D8BlockInp(nx: 3, ny: 3, nz: 2, withContactAndBeam: true, multiStep: false, withPlasticity: false);
        File.WriteAllText(inpPath, deckText, new UTF8Encoding(false));

        var scanned = InpOptimizationScanner.Scan(inpPath, "nl_contact_beam.inp");
        var s = scanned.Summary;
        check(s.IsSupportedSingleStep, "Optim scanner: accepts single-step nonlinear contact+beam deck");
        check(s.StepCount == 1 && s.HasNlgeom && s.HasContact && s.HasFriction && s.HasBeams && !s.HasPlasticity,
            "Optim scanner: detects NLGEOM, contact, friction, beams, and absence of plasticity");
        check(s.SolidElementCount == 18 && s.BeamElementCount == 1,
            "Optim scanner: counts 18 C3D8 solid elements and 1 B32 beam element");
        check(s.ProtectedBeamNodeIds.Length == 3,
            "Optim scanner: protects all 3 B32 beam nodes");
        check(s.ProtectedContactNodeIds.Length > 0 && s.ProtectedBoundaryNodeIds.Length > 0,
            "Optim scanner: extracts protected contact surface nodes and boundary nodes");
        check(s.SurfaceNames.Contains("TOP_SURF", StringComparer.OrdinalIgnoreCase),
            "Optim scanner: lists TOP_SURF element surface");

        // Multi-step deck must be rejected in v1
        string multiPath = Path.Combine(tempDir, "multi_step.inp");
        File.WriteAllText(multiPath, BuildC3D8BlockInp(2, 2, 1, false, multiStep: true, withPlasticity: false), new UTF8Encoding(false));
        var multi = InpOptimizationScanner.Scan(multiPath).Summary;
        check(!multi.IsSupportedSingleStep && (multi.UnsupportedReason?.Contains("single-step", StringComparison.OrdinalIgnoreCase) ?? false),
            "Optim scanner: rejects multi-step deck in v1");

        // Plasticity deck must be rejected in v1
        string plastPath = Path.Combine(tempDir, "plastic.inp");
        File.WriteAllText(plastPath, BuildC3D8BlockInp(2, 2, 1, false, multiStep: false, withPlasticity: true), new UTF8Encoding(false));
        var plast = InpOptimizationScanner.Scan(plastPath).Summary;
        check(!plast.IsSupportedSingleStep && (plast.UnsupportedReason?.Contains("plastic", StringComparison.OrdinalIgnoreCase) ?? false),
            "Optim scanner: rejects *PLASTIC deck in v1");

        // Lossless *NODE patching preserves every non-*NODE line verbatim
        string patchedPath = Path.Combine(tempDir, "patched.inp");
        var updates = new Dictionary<int, (double X, double Y, double Z)>
        {
            [1] = (1.25, 2.5, 3.75)
        };
        int count = InpOptimizationScanner.PatchNodeCoordinates(inpPath, patchedPath, updates);
        check(count == 1, "Optim patcher: reports exact count of patched nodes");

        string[] origLines = File.ReadAllLines(inpPath);
        string[] newLines = File.ReadAllLines(patchedPath);
        check(origLines.Length == newLines.Length, "Optim patcher: preserves exact line count");
        int diffLines = 0;
        for (int i = 0; i < origLines.Length; i++)
        {
            if (origLines[i] != newLines[i]) diffLines++;
        }
        check(diffLines == 1 && newLines.Any(l => l.StartsWith("1, 1.25, 2.5, 3.75", StringComparison.Ordinal)),
            "Optim patcher: modifies only the updated *NODE line and keeps all other cards byte-for-byte verbatim");
    }

    private static void CheckC3D8MorphOperator(string tempDir, Action<bool, string> check)
    {
        string inpPath = Path.Combine(tempDir, "morph_c3d8.inp");
        File.WriteAllText(inpPath, BuildC3D8BlockInp(nx: 4, ny: 4, nz: 2, withContactAndBeam: true, multiStep: false, withPlasticity: false), new UTF8Encoding(false));

        var deck = InpOptimizationScanner.Scan(inpPath);
        var mesh = InpOptimizationScanner.LoadBaselineSolidMesh(inpPath);

        var field = VertexMorphOperator.Build(mesh, deck, new VertexMorphRequest(
            SurfaceName: "TOP_SURF",
            TransitionWidth: 2.0,
            BufferLayers: 4,
            SmoothNormals: true,
            ProtectBoundaries: true,
            MaxThickness: 5.0,
            MinScaledJacobian: 0.10));

        var vecMap = field.Vectors.ToDictionary(v => v.NodeId);
        check(field.MorphFaces.Length == 16, "Morph C3D8: resolved all 16 top surface faces");
        check(field.PinnedBoundaryNodeIds.Length >= 16, "Morph C3D8: pins topological perimeter ring ∂Γ");
        check(field.ActiveSurfaceNodeIds.Length > 0, "Morph C3D8: retains movable interior nodes on TOP_SURF");

        // All pinned boundary nodes and protected beam/contact/BC nodes must have zero displacement
        check(field.PinnedBoundaryNodeIds.All(nid => !vecMap.ContainsKey(nid)),
            "Morph C3D8: pinned perimeter nodes have zero morph displacement");
        check(field.ProtectedNodeIds.All(nid => !vecMap.ContainsKey(nid)),
            "Morph C3D8: beam, contact, and BC protected nodes have zero morph displacement");

        // All active surface nodes must move outward (+Z) with 0 < dz <= 1
        check(field.ActiveSurfaceNodeIds.All(nid => vecMap.TryGetValue(nid, out var v) && v.Dz > 0.0 && v.Dz <= 1.0001 && Math.Abs(v.Dx) < 1e-9 && Math.Abs(v.Dy) < 1e-9),
            "Morph C3D8: active surface nodes move along outward +Z normal with cosine ramp in (0, 1]");

        // Bottom exterior face (z = 0) and side exterior faces (x = 0, x = L, y = 0, y = W) must stay fixed
        bool allOtherExteriorFixed = mesh.Nodes.Values
            .Where(n => Math.Abs(n.Z) < 1e-9 || Math.Abs(n.X) < 1e-9 || Math.Abs(n.X - 4.0) < 1e-9 || Math.Abs(n.Y) < 1e-9 || Math.Abs(n.Y - 4.0) < 1e-9)
            .All(n => !vecMap.ContainsKey(n.Id));
        check(allOtherExteriorFixed, "Morph C3D8: auto-pins all non-morph exterior faces");

        // Interior layer z = 1 below active surface must receive smooth interior harmonic displacement in (0, 1)
        var interiorMoved = mesh.Nodes.Values
            .Where(n => Math.Abs(n.Z - 1.0) < 1e-9 && n.X > 0.5 && n.X < 3.5 && n.Y > 0.5 && n.Y < 3.5)
            .Select(n => vecMap.TryGetValue(n.Id, out var v) ? v.Dz : 0.0)
            .ToArray();
        check(interiorMoved.Length > 0 && interiorMoved.All(dz => dz > 0.05 && dz < 0.95),
            "Morph C3D8: interior buffer layer smooths harmonically between 0 and surface displacement");

        check(field.BaselineMinScaledJacobian > 0.99 && field.SafeMaxThickness > 1.0 && field.VolumeRatePerUnitThickness > 0.0,
            "Morph C3D8: computes valid baseline Jacobian, positive Δt_safe, and positive dV/dt");
    }

    private static void CheckQuadraticC3D20MidSideConsistency(Action<bool, string> check)
    {
        // Build a 3x3x1 C3D20 mesh programmatically so the center element's top interior nodes + mid-side nodes move
        var nodes = new Dictionary<int, FeNode>();
        var coordToId = new Dictionary<(int Ix, int Iy, int Iz), int>();
        int nextId = 1;
        int GetNode(int ix, int iy, int iz)
        {
            var key = (ix, iy, iz);
            if (!coordToId.TryGetValue(key, out int id))
            {
                id = nextId++;
                coordToId[key] = id;
                // Coordinates in steps of 0.5 (corners at even indices 0,2,4,6; mid-sides at odd)
                nodes[id] = new FeNode(id, ix * 0.5, iy * 0.5, iz * 0.5);
            }
            return id;
        }

        var elements = new Dictionary<int, FeElement>();
        var topFaces = new List<ProjectElementFace>();
        int eid = 1;
        for (int gx = 0; gx < 3; gx++)
        {
            for (int gy = 0; gy < 3; gy++)
            {
                int x0 = 2 * gx, x1 = x0 + 1, x2 = x0 + 2;
                int y0 = 2 * gy, y1 = y0 + 1, y2 = y0 + 2;
                int z0 = 0, z1 = 1, z2 = 2;
                int[] conn =
                [
                    GetNode(x0, y0, z0), GetNode(x2, y0, z0), GetNode(x2, y2, z0), GetNode(x0, y2, z0),
                    GetNode(x0, y0, z2), GetNode(x2, y0, z2), GetNode(x2, y2, z2), GetNode(x0, y2, z2),
                    GetNode(x1, y0, z0), GetNode(x2, y1, z0), GetNode(x1, y2, z0), GetNode(x0, y1, z0),
                    GetNode(x1, y0, z2), GetNode(x2, y1, z2), GetNode(x1, y2, z2), GetNode(x0, y1, z2),
                    GetNode(x0, y0, z1), GetNode(x2, y0, z1), GetNode(x2, y2, z1), GetNode(x0, y2, z1),
                ];
                elements[eid] = new ParabolicHexaElement(eid, conn);
                topFaces.Add(new ProjectElementFace(eid, "S2"));
                eid++;
            }
        }
        var mesh = new FeMesh(nodes, elements, MeshRepresentation.Mesh);

        var field = VertexMorphOperator.Build(mesh, null, new VertexMorphRequest(
            Faces: topFaces.ToArray(),
            TransitionWidth: 0.0,
            BufferLayers: 2,
            SmoothNormals: false,
            ProtectBoundaries: false,
            MaxThickness: 2.0,
            MinScaledJacobian: 0.10));

        var vecMap = field.Vectors.ToDictionary(v => v.NodeId);
        // Center top corner (2, 2, 2) must move +1.0 in Z
        int cornerA = coordToId[(2, 2, 2)];
        int cornerB = coordToId[(4, 2, 2)];
        int midTop = coordToId[(3, 2, 2)];
        int midVertical = coordToId[(2, 2, 1)];
        int bottomCorner = coordToId[(2, 2, 0)];

        check(vecMap.TryGetValue(cornerA, out var va) && Math.Abs(va.Dz - 1.0) < 1e-6,
            "Morph C3D20: interior top corner moves +1.0 along +Z");
        check(vecMap.TryGetValue(midTop, out var vmt) && Math.Abs(vmt.Dz - 1.0) < 1e-6,
            "Morph C3D20: mid-side node between two active top corners moves +1.0 (midpoint average)");
        check(vecMap.TryGetValue(midVertical, out var vmv) && Math.Abs(vmv.Dz - 0.5) < 1e-6,
            "Morph C3D20: vertical mid-side node between pinned bottom and active top moves +0.5");
        check(!vecMap.ContainsKey(bottomCorner) && vecMap.ContainsKey(cornerB),
            "Morph C3D20: bottom corner stays fixed while second interior top corner moves");
    }

    private static void CheckScalarMorphOptimizer(Action<bool, string> check)
    {
        static MorphEvalMetrics SyntheticEval(double dt, double vm, double energy, double volDelta, bool ok = true) => new(
            Ok: ok, DeltaT: dt, MaxVmIp: vm, MaxVmIpElem: 1, MaxVmNodal: vm, MaxVmNodalNode: 1,
            MaxUMag: 1.0 / (1.0 + dt), MaxUNode: 1, MaxUx: 0, MaxUy: 0, MaxUz: 1.0 / (1.0 + dt),
            StrainEnergy: energy, MorphVolume: 100.0 + volDelta, VolumeDelta: volDelta,
            MinXsj: ok ? 1.0 : -0.1, WallSeconds: 0.05, NewtonIters: 1, Increments: 1,
            Solves: 1, Factorizations: 0, SymReuses: 0, FgmresHits: 1, FgmresIters: 5);

        // 1. Exact secant/bisection root: vm(dt) = 200 / (1 + 0.5*dt)^2 <= 100 => dt* = 2*(sqrt(2)-1) ≈ 0.828427
        double analyticDt = 2.0 * (Math.Sqrt(2.0) - 1.0);
        var baseEval = SyntheticEval(0.0, 200.0, 50.0, 0.0);
        var res = ScalarMorphOptimizer.Optimize(
            [new OptimizationCriterionSpec("von_mises_ip", 100.0, "morph_surface")],
            baseEval,
            maxDeltaT: 4.0,
            evaluate: (dt, _) => SyntheticEval(dt, 200.0 / Math.Pow(1.0 + 0.5 * dt, 2), 50.0 / (1.0 + 0.5 * dt), 20.0 * dt),
            thicknessTol: 1e-3,
            marginTol: 2e-3,
            maxEvaluations: 12);

        check(res.Feasible && !res.AlreadySatisfiedAtBaseline && Math.Abs(res.OptimalDeltaT - analyticDt) < 0.015,
            $"Scalar optimizer: converges to analytic Δt*={analyticDt:0.####} (got {res.OptimalDeltaT:0.####} in {res.History.Length - 1} evals)");

        // 2. Stiffness gain 25%: W(dt) = 50/(1 + 0.5*dt) <= 50/1.25 = 40 => dt* = 0.5
        var stiffRes = ScalarMorphOptimizer.Optimize(
            [new OptimizationCriterionSpec("stiffness_gain_pct", 25.0, "all")],
            baseEval,
            maxDeltaT: 3.0,
            evaluate: (dt, _) => SyntheticEval(dt, 200.0, 50.0 / (1.0 + 0.5 * dt), 20.0 * dt),
            thicknessTol: 1e-3,
            marginTol: 2e-3,
            maxEvaluations: 12);
        check(stiffRes.Feasible && Math.Abs(stiffRes.OptimalDeltaT - 0.5) < 0.015,
            $"Scalar optimizer: stiffness_gain_pct converges to Δt*=0.5 (got {stiffRes.OptimalDeltaT:0.####})");

        // 3. Negative-Jacobian backoff when dt > 1.2 while feasible root is at dt = 0.828
        var backoffRes = ScalarMorphOptimizer.Optimize(
            [new OptimizationCriterionSpec("von_mises_ip", 100.0, "morph_surface")],
            baseEval,
            maxDeltaT: 8.0,
            evaluate: (dt, _) => dt > 1.2
                ? SyntheticEval(dt, 0, 0, 0, ok: false)
                : SyntheticEval(dt, 200.0 / Math.Pow(1.0 + 0.5 * dt, 2), 50.0, 20.0 * dt),
            thicknessTol: 1e-3,
            marginTol: 2e-3,
            maxEvaluations: 15);
        check(backoffRes.Feasible && backoffRes.History.Any(h => !h.Ok) && Math.Abs(backoffRes.OptimalDeltaT - analyticDt) < 0.02,
            "Scalar optimizer: gracefully backs off on negative-Jacobian failure and finds feasible root");

        // 4. Already satisfied at baseline (thickening-only: minDeltaT = 0)
        var already = ScalarMorphOptimizer.Optimize(
            [new OptimizationCriterionSpec("von_mises_ip", 250.0, "morph_surface")],
            baseEval,
            maxDeltaT: 3.0,
            evaluate: (_, _) => throw new InvalidOperationException("Should not call evaluate when baseline already satisfies criteria."));
        check(already.Feasible && already.AlreadySatisfiedAtBaseline && already.OptimalDeltaT == 0.0,
            "Scalar optimizer: short-circuits at Δt=0 when baseline already satisfies all criteria");

        // 5. Two-way thinning when baseline already satisfies criteria (minDeltaT = -2.0)
        // vm(dt) = 80 / (1 + 0.3*dt)^2 <= 100 => dt* = (sqrt(0.8) - 1) / 0.3 ≈ -0.351909
        double analyticThin = (Math.Sqrt(0.8) - 1.0) / 0.3;
        var baseThin = SyntheticEval(0.0, 80.0, 50.0, 0.0);
        var thinRes = ScalarMorphOptimizer.Optimize(
            [new OptimizationCriterionSpec("von_mises_ip", 100.0, "morph_surface")],
            baseThin,
            maxDeltaT: 2.0,
            evaluate: (dt, _) => SyntheticEval(dt, 80.0 / Math.Pow(1.0 + 0.3 * dt, 2), 50.0 / (1.0 + 0.3 * dt), 20.0 * dt),
            thicknessTol: 1e-3,
            marginTol: 2e-3,
            maxEvaluations: 14,
            minDeltaT: -2.0);
        check(thinRes.Feasible && thinRes.OptimalDeltaT < -0.2 && Math.Abs(thinRes.OptimalDeltaT - analyticThin) < 0.02,
            $"Scalar optimizer: two-way thinning converges to Δt*={analyticThin:0.####} (got {thinRes.OptimalDeltaT:0.####})");

        // 6. Thinning with negative-Jacobian failure below dt < -0.5 still finds dt* ≈ -0.3519
        var thinBackoff = ScalarMorphOptimizer.Optimize(
            [new OptimizationCriterionSpec("von_mises_ip", 100.0, "morph_surface")],
            baseThin,
            maxDeltaT: 2.0,
            evaluate: (dt, _) => dt < -0.5
                ? SyntheticEval(dt, 0, 0, 0, ok: false)
                : SyntheticEval(dt, 80.0 / Math.Pow(1.0 + 0.3 * dt, 2), 50.0 / (1.0 + 0.3 * dt), 20.0 * dt),
            thicknessTol: 1e-3,
            marginTol: 2e-3,
            maxEvaluations: 16,
            minDeltaT: -3.0);
        check(thinBackoff.Feasible && thinBackoff.History.Any(h => !h.Ok) && Math.Abs(thinBackoff.OptimalDeltaT - analyticThin) < 0.025,
            "Scalar optimizer: thinning backs off gracefully on inverted elements and finds feasible negative Δt*");
    }

    private static void CheckMultiSurfaceAndThinning(string tempDir, Action<bool, string> check)
    {
        // Build a 6x2x2 C3D8 beam with two adjacent top surfaces: TOP_LEFT (i=0..2) and TOP_RIGHT (i=3..5)
        string inpPath = Path.Combine(tempDir, "multi_surf_c3d8.inp");
        var sb = new StringBuilder();
        var c = CultureInfo.InvariantCulture;
        int nx = 6, ny = 2, nz = 2;
        sb.AppendLine("*HEADING");
        sb.AppendLine("Two-surface C3D8 block");
        sb.AppendLine("*NODE");
        int nid = 1;
        int[,,] grid = new int[nx + 1, ny + 1, nz + 1];
        for (int k = 0; k <= nz; k++)
            for (int j = 0; j <= ny; j++)
                for (int i = 0; i <= nx; i++)
                {
                    grid[i, j, k] = nid;
                    sb.AppendLine(string.Create(c, $"{nid}, {i * 2.0:0.0}, {j * 2.0:0.0}, {k * 2.0:0.0}"));
                    nid++;
                }
        sb.AppendLine("*ELEMENT, TYPE=C3D8, ELSET=EALL");
        int eid = 1;
        var leftTop = new List<int>();
        var rightTop = new List<int>();
        for (int k = 0; k < nz; k++)
            for (int j = 0; j < ny; j++)
                for (int i = 0; i < nx; i++)
                {
                    int n1 = grid[i, j, k], n2 = grid[i + 1, j, k], n3 = grid[i + 1, j + 1, k], n4 = grid[i, j + 1, k];
                    int n5 = grid[i, j, k + 1], n6 = grid[i + 1, j, k + 1], n7 = grid[i + 1, j + 1, k + 1], n8 = grid[i, j + 1, k + 1];
                    sb.AppendLine($"{eid}, {n1}, {n2}, {n3}, {n4}, {n5}, {n6}, {n7}, {n8}");
                    if (k == nz - 1)
                    {
                        if (i < 3) leftTop.Add(eid);
                        else rightTop.Add(eid);
                    }
                    eid++;
                }
        sb.AppendLine("*ELSET, ELSET=ELEFT");
        foreach (int e in leftTop) sb.AppendLine($"{e}");
        sb.AppendLine("*ELSET, ELSET=ERIGHT");
        foreach (int e in rightTop) sb.AppendLine($"{e}");
        sb.AppendLine("*SURFACE, NAME=TOP_LEFT, TYPE=ELEMENT");
        sb.AppendLine("ELEFT, S2");
        sb.AppendLine("*SURFACE, NAME=TOP_RIGHT, TYPE=ELEMENT");
        sb.AppendLine("ERIGHT, S2");
        sb.AppendLine("*MATERIAL, NAME=STEEL");
        sb.AppendLine("*ELASTIC");
        sb.AppendLine("210000., 0.3");
        sb.AppendLine("*SOLID SECTION, ELSET=EALL, MATERIAL=STEEL");
        sb.AppendLine("*STEP");
        sb.AppendLine("*STATIC");
        sb.AppendLine("*END STEP");
        File.WriteAllText(inpPath, sb.ToString(), new UTF8Encoding(false));

        var deck = InpOptimizationScanner.Scan(inpPath);
        var mesh = InpOptimizationScanner.LoadBaselineSolidMesh(inpPath);
        int seamMidNode = grid[3, 1, nz]; // middle node on the shared seam between TOP_LEFT and TOP_RIGHT

        // 1. Coupled multi-surface: unions faces into 1 mode where the shared seam node moves!
        var coupled = VertexMorphOperator.BuildMulti(mesh, deck, new MultiSurfaceMorphRequest(
            Regions:
            [
                new MorphRegionSpec(Label: "Left", SurfaceName: "TOP_LEFT", MinThickness: -1.5, MaxThickness: 3.0),
                new MorphRegionSpec(Label: "Right", SurfaceName: "TOP_RIGHT", MinThickness: -1.5, MaxThickness: 3.0),
            ],
            Coupled: true,
            BufferLayers: 4,
            SmoothNormals: true,
            ProtectBoundaries: false));
        check(coupled.Coupled && coupled.Modes.Length == 1,
            "Multi-surface coupled: merges regions into 1 shared mode");
        var coupledVecs = coupled.Modes[0].Field.Vectors.ToDictionary(v => v.NodeId);
        check(coupledVecs.TryGetValue(seamMidNode, out var seamV) && seamV.Dz > 0.9,
            "Multi-surface coupled: shared seam node moves smoothly when adjacent surfaces are coupled");
        check(coupled.Modes[0].Field.SafeMinThickness < -0.5 && coupled.Modes[0].Field.SafeMaxThickness > 1.0,
            $"Multi-surface coupled: computes valid two-way safe bounds [{coupled.Modes[0].Field.SafeMinThickness:0.###}, {coupled.Modes[0].Field.SafeMaxThickness:0.###}]");

        // 2. Independent multi-surface: 2 modes, each pins its own perimeter including the shared seam
        var indep = VertexMorphOperator.BuildMulti(mesh, deck, new MultiSurfaceMorphRequest(
            Regions:
            [
                new MorphRegionSpec(Label: "Left", SurfaceName: "TOP_LEFT", MinThickness: -1.5, MaxThickness: 3.0),
                new MorphRegionSpec(Label: "Right", SurfaceName: "TOP_RIGHT", MinThickness: -1.5, MaxThickness: 3.0),
            ],
            Coupled: false,
            BufferLayers: 4,
            SmoothNormals: true,
            ProtectBoundaries: false));
        check(!indep.Coupled && indep.Modes.Length == 2,
            "Multi-surface independent: builds 2 independent morph modes");
        var leftMap = indep.Modes[0].Field.Vectors.ToDictionary(v => v.NodeId);
        var rightMap = indep.Modes[1].Field.Vectors.ToDictionary(v => v.NodeId);
        check(!leftMap.ContainsKey(seamMidNode) && !rightMap.ContainsKey(seamMidNode),
            "Multi-surface independent: shared seam stays pinned in both independent modes");
        check(indep.Modes.All(m => m.Field.SafeMinThickness < -0.5 && m.Field.SafeMaxThickness > 1.0),
            "Multi-surface independent: both modes have valid jointly-safe two-way thickness bounds");

        // 3. MultiSurfaceMorphOptimizer SLP: thickens high-sensitivity zone 0 while thinning low-sensitivity zone 1!
        static MorphEvalMetrics Eval2D(double[] t)
        {
            double vm = 160.0 / (1.0 + 0.5 * t[0] + 0.08 * t[1]);
            double vol = 10.0 * t[0] + 10.0 * t[1];
            return new MorphEvalMetrics(
                Ok: true, DeltaT: t[0], MaxVmIp: vm, MaxVmIpElem: 1, MaxVmNodal: vm, MaxVmNodalNode: 1,
                MaxUMag: 1.0, MaxUNode: 1, MaxUx: 0, MaxUy: 0, MaxUz: 1.0,
                StrainEnergy: 50.0, MorphVolume: 200.0 + vol, VolumeDelta: vol,
                MinXsj: 1.0, WallSeconds: 0.02, NewtonIters: 1, Increments: 1,
                Solves: 1, Factorizations: 0, SymReuses: 0, FgmresHits: 1, FgmresIters: 4,
                DeltaTVec: t.ToArray());
        }

        var slpRes = MultiSurfaceMorphOptimizer.Optimize(
            [new OptimizationCriterionSpec("von_mises_ip", 120.0, "morph_surface")],
            Eval2D([0.0, 0.0]),
            ["Root", "Tip"],
            minBounds: [-1.0, -1.0],
            maxBounds: [3.0, 3.0],
            evaluate: (t, _) => Eval2D(t),
            thicknessTol: 1e-3,
            marginTol: 5e-3,
            maxEvaluations: 24);
        double[] optT = slpRes.OptimalDeltaTVec;
        var bestEv = slpRes.History[slpRes.BestIterationIndex];
        check(slpRes.Feasible && optT.Length == 2 && optT[0] > 0.6 && optT[1] < -0.7 && bestEv.VolumeDelta < 0.0,
            $"Multi-surface SLP: thickens sensitive Root ({optT[0]:0.###}) while thinning insensitive Tip ({optT[1]:0.###}) with net ΔV={bestEv.VolumeDelta:0.###} < 0");

        // 4. Verify 3-arg SLP skips FRD on FD probes while guaranteeing winning optimal design has an FRD
        int probeSkips = 0, frdWrites = 0;
        var slpTrim = MultiSurfaceMorphOptimizer.Optimize(
            [new OptimizationCriterionSpec("von_mises_ip", 120.0, "morph_surface")],
            Eval2D([0.0, 0.0]) with { FrdFileName = "model.frd" },
            ["Root", "Tip"],
            minBounds: [-1.0, -1.0],
            maxBounds: [3.0, 3.0],
            evaluate: (t, idx, writeFrd) =>
            {
                if (writeFrd) frdWrites++; else probeSkips++;
                return Eval2D(t) with { FrdFileName = writeFrd ? $"iter_{idx}.frd" : null };
            },
            thicknessTol: 1e-3,
            marginTol: 5e-3,
            maxEvaluations: 24);
        var bestTrim = slpTrim.History[slpTrim.BestIterationIndex];
        check(slpTrim.Feasible && probeSkips > 0 && frdWrites > 0 && !string.IsNullOrWhiteSpace(bestTrim.FrdFileName),
            $"Multi-surface SLP FRD trim: skipped {probeSkips} probe FRDs, wrote {frdWrites} major FRDs, best has '{bestTrim.FrdFileName}'");
    }

    private static void CheckLargeFileAndSetLimits(string tempDir, Action<bool, string> check)
    {
        // Verify updated 512 MiB tier default options
        var defaults = DurableStorageOptions.FromLookup(_ => null);
        check(defaults.MaxOrdinaryUploadBytes == 512L * 1024 * 1024 &&
              defaults.MaxOwnerDiskBytes == 8L * 1024 * 1024 * 1024 &&
              defaults.OperationTimeout == TimeSpan.FromSeconds(300),
            "Large-file defaults: 512 MiB upload, 8 GiB owner disk, 300s operation timeout");

        // Verify InpMeshImport accepts >100,000 nodes and >100,000-entry *NSET, GENERATE (previously capped at 100k)
        string bigSetPath = Path.Combine(tempDir, "big_nset_120k.inp");
        using (var sw = new StreamWriter(bigSetPath, append: false, new UTF8Encoding(false)))
        {
            sw.WriteLine("*HEADING");
            sw.WriteLine("120k node set capacity check");
            sw.WriteLine("*NODE");
            sw.WriteLine("1, 0., 0., 0.");
            sw.WriteLine("2, 1., 0., 0.");
            sw.WriteLine("3, 1., 1., 0.");
            sw.WriteLine("4, 0., 1., 0.");
            sw.WriteLine("5, 0., 0., 1.");
            sw.WriteLine("6, 1., 0., 1.");
            sw.WriteLine("7, 1., 1., 1.");
            sw.WriteLine("8, 0., 1., 1.");
            for (int id = 9; id <= 120_000; id++)
                sw.WriteLine($"{id}, {id}.0, 0., 0.");
            sw.WriteLine("*ELEMENT, TYPE=C3D8, ELSET=E1");
            sw.WriteLine("1, 1, 2, 3, 4, 5, 6, 7, 8");
            sw.WriteLine("*NSET, NSET=ALL120K, GENERATE");
            sw.WriteLine("1, 120000, 1");
            sw.WriteLine("*STEP");
            sw.WriteLine("*STATIC");
            sw.WriteLine("*END STEP");
        }
        var bigMesh = InpOptimizationScanner.LoadBaselineSolidMesh(bigSetPath);
        check(bigMesh.Nodes.Count == 120_000 && bigMesh.NodeSets["ALL120K"].Labels.Length == 120_000,
            "Large INP import: accepts 120,000 nodes and 120,000-entry *NSET, GENERATE cleanly");
    }

    private static string BuildC3D8BlockInp(int nx, int ny, int nz, bool withContactAndBeam, bool multiStep, bool withPlasticity)
    {
        var sb = new StringBuilder();
        var c = CultureInfo.InvariantCulture;
        sb.AppendLine("*HEADING");
        sb.AppendLine("Synthetic C3D8 test deck");
        sb.AppendLine("*NODE");
        int nid = 1;
        int[,,] grid = new int[nx + 1, ny + 1, nz + 1];
        for (int k = 0; k <= nz; k++)
            for (int j = 0; j <= ny; j++)
                for (int i = 0; i <= nx; i++)
                {
                    grid[i, j, k] = nid;
                    sb.AppendLine(string.Create(c, $"{nid}, {i:0.0}, {j:0.0}, {k:0.0}"));
                    nid++;
                }
        int b1 = nid, b2 = nid + 1, b3 = nid + 2;
        if (withContactAndBeam)
        {
            sb.AppendLine(string.Create(c, $"{b1}, 0.0, 0.0, {nz + 2.0:0.0}"));
            sb.AppendLine(string.Create(c, $"{b2}, 0.5, 0.0, {nz + 2.0:0.0}"));
            sb.AppendLine(string.Create(c, $"{b3}, 1.0, 0.0, {nz + 2.0:0.0}"));
        }

        sb.AppendLine("*ELEMENT, TYPE=C3D8, ELSET=EALL");
        int eid = 1;
        var topElems = new List<int>();
        var botElems = new List<int>();
        for (int k = 0; k < nz; k++)
            for (int j = 0; j < ny; j++)
                for (int i = 0; i < nx; i++)
                {
                    int n1 = grid[i, j, k], n2 = grid[i + 1, j, k], n3 = grid[i + 1, j + 1, k], n4 = grid[i, j + 1, k];
                    int n5 = grid[i, j, k + 1], n6 = grid[i + 1, j, k + 1], n7 = grid[i + 1, j + 1, k + 1], n8 = grid[i, j + 1, k + 1];
                    sb.AppendLine($"{eid}, {n1}, {n2}, {n3}, {n4}, {n5}, {n6}, {n7}, {n8}");
                    if (k == nz - 1) topElems.Add(eid);
                    if (k == 0) botElems.Add(eid);
                    eid++;
                }

        if (withContactAndBeam)
        {
            sb.AppendLine("*ELEMENT, TYPE=B32, ELSET=EBEAM");
            sb.AppendLine($"{eid}, {b1}, {b2}, {b3}");
        }

        sb.AppendLine("*NSET, NSET=NFIX");
        for (int j = 0; j <= ny; j++)
            for (int k = 0; k <= nz; k++)
                sb.AppendLine($"{grid[0, j, k]}");

        sb.AppendLine("*ELSET, ELSET=ETOP");
        foreach (int e in topElems) sb.AppendLine($"{e}");
        sb.AppendLine("*ELSET, ELSET=EBOT");
        foreach (int e in botElems) sb.AppendLine($"{e}");

        sb.AppendLine("*SURFACE, NAME=TOP_SURF, TYPE=ELEMENT");
        sb.AppendLine("ETOP, S2");
        sb.AppendLine("*SURFACE, NAME=BOT_SURF, TYPE=ELEMENT");
        sb.AppendLine("EBOT, S1");

        sb.AppendLine("*MATERIAL, NAME=STEEL");
        sb.AppendLine("*ELASTIC");
        sb.AppendLine("210000., 0.3");
        if (withPlasticity)
        {
            sb.AppendLine("*PLASTIC");
            sb.AppendLine("250., 0.0");
            sb.AppendLine("350., 0.05");
        }
        sb.AppendLine("*SOLID SECTION, ELSET=EALL, MATERIAL=STEEL");

        if (withContactAndBeam)
        {
            sb.AppendLine("*SURFACE INTERACTION, NAME=INT1");
            sb.AppendLine("*SURFACE BEHAVIOR, PRESSURE-OVERCLOSURE=LINEAR");
            sb.AppendLine("100000.");
            sb.AppendLine("*FRICTION");
            sb.AppendLine("0.2, 50000.");
            sb.AppendLine("*CONTACT PAIR, INTERACTION=INT1, TYPE=SURFACE TO SURFACE");
            sb.AppendLine("BOT_SURF, BOT_SURF");
        }

        sb.AppendLine("*BOUNDARY");
        sb.AppendLine("NFIX, 1, 3");

        sb.AppendLine(withContactAndBeam ? "*STEP, NLGEOM" : "*STEP");
        sb.AppendLine("*STATIC");
        sb.AppendLine("0.5, 1.0, 1e-4, 1.0");
        sb.AppendLine("*CLOAD");
        sb.AppendLine($"{grid[nx, ny / 2, nz]}, 3, -100.");
        sb.AppendLine("*NODE FILE");
        sb.AppendLine("U");
        sb.AppendLine("*EL FILE");
        sb.AppendLine("S");
        sb.AppendLine("*END STEP");

        if (multiStep)
        {
            sb.AppendLine("*STEP");
            sb.AppendLine("*STATIC");
            sb.AppendLine("*END STEP");
        }
        return sb.ToString();
    }
}
