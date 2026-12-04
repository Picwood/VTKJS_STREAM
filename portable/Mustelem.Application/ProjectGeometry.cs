using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using CaeJob;
using CaeJob.Native;
using CaeMesh;
using CaeModel;
using Mustelem.Persistence;

namespace Mustelem.Application;

public sealed record MesherToolStatus(string Id, string Name, bool Available, string Status,
                                      string? Version, string? KernelVersion, string? Reason,
                                      string[] Capabilities);

public sealed record MesherCapabilities(MesherToolStatus[] Meshers);

public sealed record ElementTypeCount(string Type, string CalculixType, int Count);

public sealed record PartMeasurementInfo(string Name, int PartId, int Elements, int Nodes,
                                         double Volume, double SurfaceArea, double[] CenterOfMass,
                                         double[] Bounds, ElementTypeCount[] ElementTypes);

public sealed record CadVolumeInfo(int Tag, double[] Bounds, double[] Dimensions, int[] SurfaceTags, string[] PhysicalNames);

public sealed record CadFaceInfo(int Tag, string? MeshSurfaceName, double[] Bounds, double[] Dimensions,
                                 int[] CurveTags, string[] PhysicalNames, int MeshFaceCount, double Area);

public sealed record ProjectGeometryInspection(
    bool HasGeometry,
    string? FileName,
    string? Format,
    long Bytes,
    string? Sha256,
    bool SupportsCadEditing,
    bool SupportsFaceSizing,
    double[]? Bounds,
    double[]? Dimensions,
    double TotalVolume,
    double TotalSurfaceArea,
    double[]? CenterOfMass,
    ProjectCadTopologySummary? Topology,
    CadVolumeInfo[] Volumes,
    CadFaceInfo[] Faces,
    CadPhysicalGroup[] PhysicalGroups,
    ProjectGmshSetupSummary? MeshingSetup,
    PartMeasurementInfo[] PartMeasurements,
    ElementTypeCount[] ElementTypes,
    MesherCapabilities Capabilities);

public sealed record CadTransformSettings(
    string Operation,
    int[]? VolumeTags = null,
    bool Copy = false,
    double Dx = 0, double Dy = 0, double Dz = 0,
    double OriginX = 0, double OriginY = 0, double OriginZ = 0,
    double AxisX = 0, double AxisY = 0, double AxisZ = 1,
    double AngleDeg = 0,
    double ScaleX = 1, double ScaleY = 1, double ScaleZ = 1);

public sealed record CadEditSettings(
    string Operation,
    int[]? VolumeTags = null,
    int[]? ToolVolumeTags = null,
    double OriginX = 0, double OriginY = 0, double OriginZ = 0,
    double NormalX = 1, double NormalY = 0, double NormalZ = 0,
    double Tolerance = 1e-6,
    int? FaceTag = null,
    double Dx = 0, double Dy = 0, double Dz = 0,
    double AxisX = 0, double AxisY = 0, double AxisZ = 1,
    double AngleDeg = 90,
    int Layers = 4,
    bool Recombine = true);

public sealed record CadOperationReport(
    string Operation,
    string OutputFormat,
    int BeforeVolumes, int AfterVolumes,
    int BeforeSurfaces, int AfterSurfaces,
    int BeforeCurves, int AfterCurves,
    int BeforePoints, int AfterPoints,
    bool FaceSizingInvalidated,
    string[] Warnings,
    int Nodes,
    int Elements,
    ElementTypeCount[] ElementTypes);

/// <summary>
/// Portable OpenCASCADE/Gmsh geometry inspection, CAD transforms, splitting/booleans/repair,
/// structured sweep/revolve/transfinite meshing, and assembly/per-part CAD export.
/// </summary>
public static class ProjectGeometry
{
    private static readonly object CapabilityLock = new();
    private static MesherCapabilities? _cachedCapabilities;

    public static bool IsSupportedGeometryExtension(string extension) =>
        extension.ToLowerInvariant() is ".step" or ".stp" or ".iges" or ".igs" or ".brep" or ".geo" or ".stl";

    public static bool IsEditableCadExtension(string extension) =>
        extension.ToLowerInvariant() is ".step" or ".stp" or ".iges" or ".igs" or ".brep";

    public static MesherCapabilities ProbeCapabilities(string? configuredGmsh = null)
    {
        if (configuredGmsh == null)
        {
            lock (CapabilityLock)
            {
                if (_cachedCapabilities != null) return _cachedCapabilities;
            }
        }
        var tools = new List<MesherToolStatus>();
        // 1. Gmsh + OpenCASCADE
        string? gmshPath = TryResolveTool("gmsh", configuredGmsh);
        if (gmshPath != null)
        {
            var (version, occVersion, buildOptions) = ReadGmshInfo(gmshPath);
            var caps = new List<string> { "Tetrahedral (Delaunay/Frontal/HXT)", "Linear & Quadratic (C3D4/C3D10)", "Box & CAD Face Sizing" };
            if (occVersion != null)
                caps.AddRange(["OpenCASCADE CAD Import/Export (STEP/IGES/BREP/STL)", "CAD Transforms & Booleans & Plane Split", "Structured Transfinite / Sweep / Revolve (C3D8/C3D15/C3D20)"]);
            if (buildOptions.Contains("Hxt", StringComparison.OrdinalIgnoreCase))
                caps.Add("HXT Fast Delaunay");
            tools.Add(new("gmsh", "Gmsh (OpenCASCADE)", true, "available",
                version ?? "installed", occVersion, null, caps.ToArray()));
        }
        else
        {
            tools.Add(new("gmsh", "Gmsh (OpenCASCADE)", false, "blocked_unavailable",
                null, null, "Gmsh executable was not found on PATH.", []));
        }

        // 2. Optional external meshers — honestly report unavailable/blocked when absent, never fake-pass.
        tools.Add(ProbeOptionalTool("netgen", "Netgen", ["netgen", "nglib"],
            "Netgen mesher binary is not installed in this environment; Netgen meshing is explicitly blocked."));
        tools.Add(ProbeOptionalTool("mmg", "MMG (MMG3D / MMGS)", ["mmg3d_O3", "mmgs_O3", "mmg3d"],
            "MMG remesher binary (mmg3d_O3 / mmgs_O3) is not installed in this environment; MMG remeshing is explicitly blocked."));
        tools.Add(ProbeOptionalTool("quadwild", "QuadWild", ["quadwild", "quadwild_cli"],
            "QuadWild quad remesher binary is not installed in this environment; QuadWild meshing is explicitly blocked."));

        var result = new MesherCapabilities(tools.ToArray());
        if (configuredGmsh == null)
        {
            lock (CapabilityLock) { _cachedCapabilities = result; }
        }
        return result;
    }

    public static void ValidateRequestedMesher(string? mesher, string? configuredGmsh = null)
    {
        if (string.IsNullOrWhiteSpace(mesher) || mesher.Equals("gmsh", StringComparison.OrdinalIgnoreCase))
        {
            var gmsh = ProbeCapabilities(configuredGmsh).Meshers.First(t => t.Id == "gmsh");
            if (!gmsh.Available)
                throw new NotSupportedException(gmsh.Reason ?? "Gmsh is unavailable in this environment.");
            return;
        }
        var known = ProbeCapabilities(configuredGmsh).Meshers
            .FirstOrDefault(t => t.Id.Equals(mesher.Trim(), StringComparison.OrdinalIgnoreCase) ||
                                 t.Name.Equals(mesher.Trim(), StringComparison.OrdinalIgnoreCase));
        if (known != null)
        {
            if (!known.Available)
                throw new NotSupportedException(known.Reason ?? $"{known.Name} is unavailable in this environment.");
            throw new NotSupportedException($"{known.Name} integration is not wired in this portable web backend; use Gmsh.");
        }
        throw new ArgumentException($"Unsupported mesher '{mesher}'. Supported mesher: gmsh.");
    }

    public static ProjectGeometryInspection Inspect(string projectPath, string? configuredGmsh = null) =>
        Inspect(StaticProjectArchive.Open(projectPath), configuredGmsh);

    public static ProjectGeometryInspection Inspect(ReopenedStaticProject project, string? configuredGmsh = null)
    {
        var capabilities = ProbeCapabilities(configuredGmsh);
        var model = project.Model;
        var mesh = model.Mesh;
        var partMeasurements = ComputePartMeasurements(mesh, out double totalVol, out double totalArea,
            out double[]? totalCom, out double[]? meshBounds, out ElementTypeCount[] overallTypes);
        var geometry = project.GeometrySource;
        if (geometry == null)
        {
            return new(
                HasGeometry: false,
                FileName: null,
                Format: null,
                Bytes: 0,
                Sha256: null,
                SupportsCadEditing: false,
                SupportsFaceSizing: false,
                Bounds: meshBounds,
                Dimensions: BoundsToDimensions(meshBounds),
                TotalVolume: totalVol,
                TotalSurfaceArea: totalArea,
                CenterOfMass: totalCom,
                Topology: null,
                Volumes: [],
                Faces: [],
                PhysicalGroups: [],
                MeshingSetup: ProjectGmshSettings.TryRead(model) is { } setup
                    ? new(setup.MaximumElementSize, setup.MinimumElementSize, setup.Algorithm.ToString(), setup.Optimize, setup.SecondOrder, setup.SizeBox, setup.FaceSize)
                    : null,
                PartMeasurements: partMeasurements,
                ElementTypes: overallTypes,
                Capabilities: capabilities);
        }

        string ext = Path.GetExtension(geometry.FileName).ToLowerInvariant();
        string format = ext switch
        {
            ".step" or ".stp" => "STEP",
            ".iges" or ".igs" => "IGES",
            ".brep" => "BREP",
            ".geo" => "GEO",
            ".stl" => "STL",
            _ => ext.TrimStart('.').ToUpperInvariant()
        };
        string sha256 = Convert.ToHexString(SHA256.HashData(geometry.Data)).ToLowerInvariant();
        var topology = geometry.Topology;
        var physicalMap = new Dictionary<(int Dimension, int Tag), string>();
        if (topology != null)
            foreach (var g in topology.PhysicalGroups)
                physicalMap[(g.Dimension, g.Tag)] = g.Name ?? "";

        var volumes = new List<CadVolumeInfo>();
        var faces = new List<CadFaceInfo>();
        double[]? topoBounds = null;
        if (topology != null)
        {
            foreach (var entity in topology.Entities.Where(e => e.Dimension == 3).OrderBy(e => e.Tag))
            {
                string[] phys = entity.PhysicalTags
                    .Select(t => physicalMap.TryGetValue((3, t), out string? n) ? n : $"PHYS_{t}").ToArray();
                volumes.Add(new(entity.Tag, entity.Bounds, BoundsToDimensions(entity.Bounds) ?? [0, 0, 0],
                    entity.BoundaryTags.Select(Math.Abs).Distinct().Order().ToArray(), phys));
                topoBounds = MergeBounds(topoBounds, entity.Bounds);
            }
            foreach (var entity in topology.Entities.Where(e => e.Dimension == 2).OrderBy(e => e.Tag))
            {
                string[] phys = entity.PhysicalTags
                    .Select(t => physicalMap.TryGetValue((2, t), out string? n) ? n : $"PHYS_{t}").ToArray();
                string? surfaceName = ResolveMeshSurfaceName(mesh, entity, physicalMap);
                int faceCount = 0;
                double area = 0;
                if (surfaceName != null && mesh.Surfaces.TryGetValue(surfaceName, out var surface))
                {
                    area = double.IsFinite(surface.Area) && surface.Area > 0 ? surface.Area : ComputeSurfaceArea(mesh, surface);
                    faceCount = CountSurfaceFaces(mesh, surface);
                }
                faces.Add(new(entity.Tag, surfaceName, entity.Bounds, BoundsToDimensions(entity.Bounds) ?? [0, 0, 0],
                    entity.BoundaryTags.Select(Math.Abs).Distinct().Order().ToArray(), phys, faceCount, area));
                topoBounds = MergeBounds(topoBounds, entity.Bounds);
            }
        }

        double[]? bounds = topoBounds ?? meshBounds;
        var gmshSetup = ProjectGmshSettings.TryRead(model) is { } s
            ? new ProjectGmshSetupSummary(s.MaximumElementSize, s.MinimumElementSize, s.Algorithm.ToString(), s.Optimize, s.SecondOrder, s.SizeBox, s.FaceSize)
            : null;
        var topoSummary = topology != null
            ? new ProjectCadTopologySummary(
                topology.Entities.Count(e => e.Dimension == 0),
                topology.Entities.Count(e => e.Dimension == 1),
                topology.Entities.Count(e => e.Dimension == 2),
                topology.Entities.Count(e => e.Dimension == 3),
                topology.PhysicalGroups.Length)
            : null;

        return new(
            HasGeometry: true,
            FileName: geometry.FileName,
            Format: format,
            Bytes: geometry.Data.LongLength,
            Sha256: sha256,
            SupportsCadEditing: IsEditableCadExtension(ext),
            SupportsFaceSizing: CadFaceSizingBinding.SupportsSource(geometry.FileName) && topology != null,
            Bounds: bounds,
            Dimensions: BoundsToDimensions(bounds),
            TotalVolume: totalVol,
            TotalSurfaceArea: totalArea,
            CenterOfMass: totalCom,
            Topology: topoSummary,
            Volumes: volumes.ToArray(),
            Faces: faces.ToArray(),
            PhysicalGroups: topology?.PhysicalGroups ?? [],
            MeshingSetup: gmshSetup,
            PartMeasurements: partMeasurements,
            ElementTypes: overallTypes,
            Capabilities: capabilities);
    }

    /// <summary>Computes a sensible default maximum element size (~diagonal / 10) for an imported CAD or STL file.</summary>
    public static async Task<double> EstimateDefaultElementSizeAsync(string sourcePath, string? configuredGmsh = null,
                                                                     CancellationToken cancellationToken = default)
    {
        string fullSource = Path.GetFullPath(sourcePath);
        string ext = Path.GetExtension(fullSource).ToLowerInvariant();
        if (!IsSupportedGeometryExtension(ext))
            throw new NotSupportedException("Select STEP, IGES, BREP, STL or Gmsh GEO geometry.");
        string gmsh = NativeTool.Resolve("gmsh", configuredGmsh);
        string tempDir = Path.Combine(Path.GetTempPath(), "mustelem-probe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string localSource = Path.Combine(tempDir, "source" + ext);
            File.Copy(fullSource, localSource);
            string topoPath = Path.Combine(tempDir, "topology.msh");
            string driver = Path.Combine(tempDir, "probe.geo");
            string load = ext == ".stl"
                ? "Merge \"source.stl\";\nClassifySurfaces{40*Pi/180, 1, 1, 180*Pi/180};\nCreateGeometry;\n"
                : ext == ".geo"
                    ? "Include \"source.geo\";\n"
                    : $"SetFactory(\"OpenCASCADE\");\nMerge \"source{ext}\";\n";
            File.WriteAllText(driver, load +
                "Mesh.MshFileVersion = 4.1;\nMesh.Binary = 0;\nMesh.SaveWithoutOrphans = 0;\nSave \"topology.msh\";\n");
            var job = new NativeJob(gmsh, [driver, "-0", "-v", "1"], tempDir, TimeSpan.FromMinutes(1), 64 * 1024);
            var run = await job.RunAsync(cancellationToken).ConfigureAwait(false);
            if (run.Status != JobStatus.OK || !File.Exists(topoPath))
                return 10.0;
            byte[] topoBytes = ProjectGmshJob.ReadTopologyBytes(topoPath, ext == ".stl");
            var topo = CadTopologyCodec.ReadGmsh(topoBytes, File.ReadAllBytes(localSource));
            double[]? bounds = null;
            foreach (var e in topo.Entities)
                if (e.Bounds.Length == 6) bounds = MergeBounds(bounds, e.Bounds);
            if (bounds == null) return 10.0;
            double dx = bounds[3] - bounds[0], dy = bounds[4] - bounds[1], dz = bounds[5] - bounds[2];
            double diag = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (!double.IsFinite(diag) || diag <= 1e-9) return 1.0;
            double raw = diag / 10.0;
            double mag = Math.Pow(10, Math.Floor(Math.Log10(raw)));
            return Math.Max(1e-6, Math.Round(raw / mag, 1) * mag);
        }
        finally { TryDeleteDirectory(tempDir); }
    }

    public static async Task<CadOperationReport> RemeshAsync(
        string sourceProject, string destination, ProjectGmshOptions options,
        ProjectGmshStructuredOptions? structured = null, string? mesher = null,
        string? configuredGmsh = null, CancellationToken cancellationToken = default)
    {
        ValidateRequestedMesher(mesher, configuredGmsh);
        var before = StaticProjectArchive.Open(sourceProject);
        var beforeCounts = TopologyCounts(before.GeometrySource?.Topology);
        var job = ProjectGmshRemesh.Prepare(sourceProject, destination, options, structured, configuredGmsh);
        var result = await job.RunAsync(cancellationToken).ConfigureAwait(false);
        ThrowIfFailed(result, structured?.TransfiniteRecombine == true
            ? "Structured transfinite hexahedral meshing failed. Transfinite hex meshing requires 6-faced structured solid blocks (split the geometry into hex-compatible blocks or use tetrahedral meshing)."
            : "Gmsh meshing failed.");
        var after = StaticProjectArchive.Open(destination);
        var afterCounts = TopologyCounts(after.GeometrySource?.Topology);
        ComputePartMeasurements(after.Model.Mesh, out _, out _, out _, out _, out var types);
        return new(
            structured?.TransfiniteRecombine == true ? "RemeshTransfiniteHex" : "Remesh",
            Path.GetExtension(after.GeometrySource?.FileName ?? ".brep").TrimStart('.').ToUpperInvariant(),
            beforeCounts.Volumes, afterCounts.Volumes, beforeCounts.Surfaces, afterCounts.Surfaces,
            beforeCounts.Curves, afterCounts.Curves, beforeCounts.Points, afterCounts.Points,
            FaceSizingInvalidated: false,
            Warnings: [],
            Nodes: after.Model.Mesh.Nodes.Count,
            Elements: after.Model.Mesh.Elements.Count,
            ElementTypes: types);
    }

    public static async Task<CadOperationReport> TransformAsync(
        string sourceProject, string destination, CadTransformSettings settings,
        ProjectGmshOptions? optionsOverride = null, ProjectGmshStructuredOptions? structured = null,
        string? configuredGmsh = null, CancellationToken cancellationToken = default)
    {
        string op = (settings.Operation ?? "").Trim().ToUpperInvariant();
        if (op is not ("TRANSLATE" or "ROTATE" or "SCALE" or "MIRROR"))
            throw new ArgumentException("Choose Translate, Rotate, Scale or Mirror.");
        double[] values = [settings.Dx, settings.Dy, settings.Dz, settings.OriginX, settings.OriginY, settings.OriginZ,
            settings.AxisX, settings.AxisY, settings.AxisZ, settings.AngleDeg, settings.ScaleX, settings.ScaleY, settings.ScaleZ];
        if (values.Any(v => !double.IsFinite(v)))
            throw new ArgumentException("All CAD transform parameters must be finite numbers.");

        var project = StaticProjectArchive.Open(sourceProject);
        var geometry = RequireEditableCad(project);
        var topology = geometry.Topology ?? throw new NotSupportedException("Capture CAD topology before transforming geometry.");
        var volumeTags = ResolveTargetVolumes(topology, settings.VolumeTags);
        string tagList = string.Join(", ", volumeTags.Select(t => t.ToString(CultureInfo.InvariantCulture)));
        string targetExpr = settings.Copy ? $"Duplicata{{ Volume{{{tagList}}}; }}" : $"Volume{{{tagList}}};";

        string transformLine;
        if (op == "TRANSLATE")
        {
            transformLine = $"Translate {{ {Num(settings.Dx)}, {Num(settings.Dy)}, {Num(settings.Dz)} }} {{ {targetExpr} }}";
        }
        else if (op == "ROTATE")
        {
            double norm = Math.Sqrt(settings.AxisX * settings.AxisX + settings.AxisY * settings.AxisY + settings.AxisZ * settings.AxisZ);
            if (!double.IsFinite(norm) || norm <= 1e-12)
                throw new ArgumentException("Rotation axis direction vector must be non-zero.");
            double rad = settings.AngleDeg * Math.PI / 180.0;
            transformLine = $"Rotate {{ {{{Num(settings.AxisX / norm)}, {Num(settings.AxisY / norm)}, {Num(settings.AxisZ / norm)}}}, {{{Num(settings.OriginX)}, {Num(settings.OriginY)}, {Num(settings.OriginZ)}}}, {Num(rad)} }} {{ {targetExpr} }}";
        }
        else if (op == "SCALE")
        {
            if (settings.ScaleX <= 1e-9 || settings.ScaleY <= 1e-9 || settings.ScaleZ <= 1e-9)
                throw new ArgumentException("CAD scale factors must be strictly positive.");
            transformLine = $"Dilate {{ {{{Num(settings.OriginX)}, {Num(settings.OriginY)}, {Num(settings.OriginZ)}}}, {{{Num(settings.ScaleX)}, {Num(settings.ScaleY)}, {Num(settings.ScaleZ)}}} }} {{ {targetExpr} }}";
        }
        else
        {
            double norm = Math.Sqrt(settings.AxisX * settings.AxisX + settings.AxisY * settings.AxisY + settings.AxisZ * settings.AxisZ);
            if (!double.IsFinite(norm) || norm <= 1e-12)
                throw new ArgumentException("Mirror plane normal vector must be non-zero.");
            double nx = settings.AxisX / norm, ny = settings.AxisY / norm, nz = settings.AxisZ / norm;
            double d = -(nx * settings.OriginX + ny * settings.OriginY + nz * settings.OriginZ);
            transformLine = $"Symmetry {{ {Num(nx)}, {Num(ny)}, {Num(nz)}, {Num(d)} }} {{ {targetExpr} }}";
        }

        return await RunCadTransformAndRemeshAsync(
            sourceProject, project, geometry, destination, op, transformLine,
            optionsOverride, structured, configuredGmsh, cancellationToken).ConfigureAwait(false);
    }

    public static async Task<CadOperationReport> EditAsync(
        string sourceProject, string destination, CadEditSettings settings,
        ProjectGmshOptions? optionsOverride = null, ProjectGmshStructuredOptions? structured = null,
        string? configuredGmsh = null, CancellationToken cancellationToken = default)
    {
        string op = (settings.Operation ?? "").Trim().ToUpperInvariant();
        if (op is not ("SPLITBYPLANE" or "BOOLEANFUSE" or "BOOLEANFRAGMENT" or "BOOLEANCUT" or "REPAIRHEAL" or "DELETEVOLUME" or "SWEEPFACE" or "REVOLVEFACE"))
            throw new ArgumentException("Choose SplitByPlane, BooleanFuse, BooleanFragment, BooleanCut, RepairHeal, DeleteVolume, SweepFace or RevolveFace.");

        var project = StaticProjectArchive.Open(sourceProject);
        var geometry = RequireEditableCad(project);
        var topology = geometry.Topology ?? throw new NotSupportedException("Capture CAD topology before editing geometry.");
        var allVolumes = topology.Entities.Where(e => e.Dimension == 3).Select(e => e.Tag).Order().ToArray();
        if (allVolumes.Length == 0)
            throw new NotSupportedException("Retained CAD topology contains no solid volumes to edit.");

        if (op is "SWEEPFACE" or "REVOLVEFACE")
        {
            return await RunFaceExtrudeAndMeshAsync(
                sourceProject, project, geometry, topology, destination, op, settings,
                optionsOverride, configuredGmsh, cancellationToken).ConfigureAwait(false);
        }

        string editScript;
        if (op == "SPLITBYPLANE")
        {
            if (!new[] { settings.OriginX, settings.OriginY, settings.OriginZ, settings.NormalX, settings.NormalY, settings.NormalZ }.All(double.IsFinite))
                throw new ArgumentException("Split plane point and normal must be finite numbers.");
            double norm = Math.Sqrt(settings.NormalX * settings.NormalX + settings.NormalY * settings.NormalY + settings.NormalZ * settings.NormalZ);
            if (norm <= 1e-12) throw new ArgumentException("Split plane normal vector must be non-zero.");
            double nx = settings.NormalX / norm, ny = settings.NormalY / norm, nz = settings.NormalZ / norm;
            // Construct orthonormal basis (u, v) in the plane
            double refX = Math.Abs(nx) < 0.9 ? 1 : 0, refY = Math.Abs(nx) < 0.9 ? 0 : 1, refZ = 0;
            double ux = ny * refZ - nz * refY, uy = nz * refX - nx * refZ, uz = nx * refY - ny * refX;
            double uNorm = Math.Sqrt(ux * ux + uy * uy + uz * uz);
            ux /= uNorm; uy /= uNorm; uz /= uNorm;
            double vx = ny * uz - nz * uy, vy = nz * ux - nx * uz, vz = nx * uy - ny * ux;

            var targets = ResolveTargetVolumes(topology, settings.VolumeTags);
            double[]? bounds = null;
            foreach (var e in topology.Entities.Where(e => e.Dimension == 3 && targets.Contains(e.Tag)))
                bounds = MergeBounds(bounds, e.Bounds);
            double dx = (bounds?[3] ?? 1) - (bounds?[0] ?? 0);
            double dy = (bounds?[4] ?? 1) - (bounds?[1] ?? 0);
            double dz = (bounds?[5] ?? 1) - (bounds?[2] ?? 0);
            double span = Math.Max(1.0, Math.Sqrt(dx * dx + dy * dy + dz * dz) * 3.0);
            (double X, double Y, double Z) Corner(double su, double sv) =>
                (settings.OriginX + su * span * ux + sv * span * vx,
                 settings.OriginY + su * span * uy + sv * span * vy,
                 settings.OriginZ + su * span * uz + sv * span * vz);
            var c1 = Corner(-1, -1); var c2 = Corner(1, -1); var c3 = Corner(1, 1); var c4 = Corner(-1, 1);
            string tagList = string.Join(", ", targets.Select(t => t.ToString(CultureInfo.InvariantCulture)));
            editScript =
                $"mustelemP1 = newp; Point(mustelemP1) = {{{Num(c1.X)}, {Num(c1.Y)}, {Num(c1.Z)}}};\n" +
                $"mustelemP2 = newp; Point(mustelemP2) = {{{Num(c2.X)}, {Num(c2.Y)}, {Num(c2.Z)}}};\n" +
                $"mustelemP3 = newp; Point(mustelemP3) = {{{Num(c3.X)}, {Num(c3.Y)}, {Num(c3.Z)}}};\n" +
                $"mustelemP4 = newp; Point(mustelemP4) = {{{Num(c4.X)}, {Num(c4.Y)}, {Num(c4.Z)}}};\n" +
                "mustelemL1 = newl; Line(mustelemL1) = {mustelemP1, mustelemP2};\n" +
                "mustelemL2 = newl; Line(mustelemL2) = {mustelemP2, mustelemP3};\n" +
                "mustelemL3 = newl; Line(mustelemL3) = {mustelemP3, mustelemP4};\n" +
                "mustelemL4 = newl; Line(mustelemL4) = {mustelemP4, mustelemP1};\n" +
                "mustelemCL = newcl; Curve Loop(mustelemCL) = {mustelemL1, mustelemL2, mustelemL3, mustelemL4};\n" +
                "mustelemCutS = news; Plane Surface(mustelemCutS) = {mustelemCL};\n" +
                $"BooleanFragments{{ Volume{{{tagList}}}; Delete; }}{{ Surface{{mustelemCutS}}; Delete; }}\n" +
                RemoveFreeSurfacesScript();
        }
        else if (op == "BOOLEANFUSE")
        {
            var targets = ResolveTargetVolumes(topology, settings.VolumeTags);
            if (targets.Length < 2)
                throw new ArgumentException("Boolean Fuse requires at least two CAD volumes.");
            string first = targets[0].ToString(CultureInfo.InvariantCulture);
            string rest = string.Join(", ", targets.Skip(1).Select(t => t.ToString(CultureInfo.InvariantCulture)));
            editScript = $"BooleanUnion{{ Volume{{{first}}}; Delete; }}{{ Volume{{{rest}}}; Delete; }}\n" + RemoveFreeSurfacesScript();
        }
        else if (op == "BOOLEANFRAGMENT")
        {
            var targets = ResolveTargetVolumes(topology, settings.VolumeTags);
            if (targets.Length < 2)
                throw new ArgumentException("Boolean Fragment requires at least two CAD volumes.");
            string allList = string.Join(", ", targets.Select(t => t.ToString(CultureInfo.InvariantCulture)));
            editScript = $"BooleanFragments{{ Volume{{{allList}}}; Delete; }}{{}}\n" + RemoveFreeSurfacesScript();
        }
        else if (op == "BOOLEANCUT")
        {
            var objects = ResolveTargetVolumes(topology, settings.VolumeTags);
            var tools = ResolveTargetVolumes(topology, settings.ToolVolumeTags);
            if (objects.Intersect(tools).Any())
                throw new ArgumentException("Target and tool volumes for Boolean Cut must be distinct.");
            string objList = string.Join(", ", objects.Select(t => t.ToString(CultureInfo.InvariantCulture)));
            string toolList = string.Join(", ", tools.Select(t => t.ToString(CultureInfo.InvariantCulture)));
            editScript = $"BooleanDifference{{ Volume{{{objList}}}; Delete; }}{{ Volume{{{toolList}}}; Delete; }}\n" + RemoveFreeSurfacesScript();
        }
        else if (op == "REPAIRHEAL")
        {
            if (!double.IsFinite(settings.Tolerance) || settings.Tolerance <= 0 || settings.Tolerance > 1.0)
                throw new ArgumentException("Healing tolerance must be finite and within (0, 1].");
            editScript = $"Geometry.OCCAutoFix = 1;\nGeometry.OCCFixDegenerated = 1;\nGeometry.OCCFixSmallEdges = 1;\n" +
                $"Geometry.OCCFixSmallFaces = 1;\nGeometry.OCCSewFaces = 1;\nGeometry.Tolerance = {Num(settings.Tolerance)};\n" +
                (allVolumes.Length > 1 ? "Coherence;\n" : "") + RemoveFreeSurfacesScript();
        }
        else // DELETEVOLUME
        {
            if (settings.VolumeTags is not { Length: > 0 })
                throw new ArgumentException("Select at least one CAD volume tag to delete.");
            var toDelete = ResolveTargetVolumes(topology, settings.VolumeTags);
            if (toDelete.Length >= allVolumes.Length)
                throw new ArgumentException("Cannot delete all CAD volumes; keep at least one solid volume.");
            string delList = string.Join(", ", toDelete.Select(t => t.ToString(CultureInfo.InvariantCulture)));
            editScript = $"Recursive Delete {{ Volume{{{delList}}}; }}\n";
        }

        return await RunCadTransformAndRemeshAsync(
            sourceProject, project, geometry, destination, op, editScript,
            optionsOverride, structured, configuredGmsh, cancellationToken).ConfigureAwait(false);
    }

    public static async Task ExportCadAsync(
        string sourceProject, string outputPath, string format, int? volumeTag = null,
        double? stlMeshSize = null, string? configuredGmsh = null, CancellationToken cancellationToken = default)
    {
        var project = StaticProjectArchive.Open(sourceProject);
        var geometry = project.GeometrySource ?? throw new NotSupportedException("This project has no retained CAD geometry to export.");
        string normalizedFormat = (format ?? "source").Trim().ToLowerInvariant();
        if (normalizedFormat is not ("source" or "step" or "brep" or "iges" or "stl"))
            throw new ArgumentException("Supported CAD export formats are source, step, brep, iges and stl.");

        string destination = Path.GetFullPath(outputPath);
        if (File.Exists(destination)) throw new IOException("Export destination already exists.");

        if (normalizedFormat == "source" && volumeTag == null)
        {
            string temp = destination + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllBytes(temp, geometry.Data);
                File.Move(temp, destination, false);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
            return;
        }

        string ext = Path.GetExtension(geometry.FileName).ToLowerInvariant();
        if (!IsEditableCadExtension(ext) && !(ext == ".stl" && normalizedFormat == "stl" && volumeTag == null))
            throw new NotSupportedException("CAD conversion and per-volume export require retained STEP, IGES or BREP geometry.");
        if (ext == ".stl" && normalizedFormat == "stl" && volumeTag == null)
        {
            File.WriteAllBytes(destination, geometry.Data);
            return;
        }

        if (volumeTag is { } targetTag)
        {
            var topo = geometry.Topology ?? throw new NotSupportedException("Per-volume export requires retained CAD topology.");
            if (!topo.Entities.Any(e => e.Dimension == 3 && e.Tag == targetTag))
                throw new ArgumentException($"CAD volume {targetTag} does not exist in retained topology.");
        }

        string gmsh = NativeTool.Resolve("gmsh", configuredGmsh);
        string tempDir = Path.Combine(Path.GetTempPath(), "mustelem-cad-export-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllBytes(Path.Combine(tempDir, "source" + ext), geometry.Data);
            string filterScript = "";
            if (volumeTag is { } keepTag && geometry.Topology != null)
            {
                var others = geometry.Topology.Entities.Where(e => e.Dimension == 3 && e.Tag != keepTag).Select(e => e.Tag).ToArray();
                if (others.Length > 0)
                    filterScript = $"Recursive Delete {{ Volume{{{string.Join(", ", others.Select(t => t.ToString(CultureInfo.InvariantCulture)))}}}; }}\n";
            }
            string outExt = normalizedFormat switch { "step" => ".step", "iges" => ".iges", "stl" => ".stl", _ => ".brep" };
            string exportedPath = Path.Combine(tempDir, "exported" + outExt);
            string driver = Path.Combine(tempDir, "export.geo");
            List<string> args;
            if (normalizedFormat == "stl")
            {
                double size = stlMeshSize ?? ProjectGmshSettings.TryRead(project.Model)?.MaximumElementSize ?? 10.0;
                if (!double.IsFinite(size) || size <= 0) throw new ArgumentException("STL tessellation size must be positive.");
                File.WriteAllText(driver, $"SetFactory(\"OpenCASCADE\");\nMerge \"source{ext}\";\n{filterScript}");
                args = [driver, "-2", "-format", "stl", "-o", exportedPath, "-clmax", Num(size), "-nt", "1", "-v", "2"];
            }
            else
            {
                File.WriteAllText(driver, $"SetFactory(\"OpenCASCADE\");\nMerge \"source{ext}\";\n{filterScript}Save \"exported{outExt}\";\n");
                args = [driver, "-0", "-v", "2"];
            }
            var job = new NativeJob(gmsh, args, tempDir, TimeSpan.FromMinutes(2), 128 * 1024);
            var run = await job.RunAsync(cancellationToken).ConfigureAwait(false);
            if (run.Status == JobStatus.Killed) throw new OperationCanceledException("CAD export was cancelled.");
            if (run.Status == JobStatus.TimedOut) throw new TimeoutException("CAD export timed out.");
            if (run.Status != JobStatus.OK || !File.Exists(exportedPath) || new FileInfo(exportedPath).Length == 0)
                throw new InvalidDataException("Gmsh/OpenCASCADE could not export the requested CAD format.");
            File.Move(exportedPath, destination, false);
        }
        finally { TryDeleteDirectory(tempDir); }
    }

    private static async Task<CadOperationReport> RunCadTransformAndRemeshAsync(
        string sourceProject, ReopenedStaticProject project, ProjectGeometrySource geometry,
        string destination, string op, string occBody,
        ProjectGmshOptions? optionsOverride, ProjectGmshStructuredOptions? structured,
        string? configuredGmsh, CancellationToken cancellationToken)
    {
        var (youngsModulus, poissonsRatio) = ProjectGmshRemesh.ExtractElasticMaterial(project.Model);
        var storedOptions = ProjectGmshSettings.TryRead(project.Model);
        var baseOptions = optionsOverride ?? storedOptions ?? new ProjectGmshOptions(10.0);
        // Any CAD topology edit or transform explicitly invalidates previous topology-bound face sizing.
        bool faceSizingInvalidated = baseOptions.FaceSize != null || storedOptions?.FaceSize != null;
        var nextOptions = baseOptions with { FaceSize = null };
        nextOptions.Validate();
        structured?.Validate();

        var beforeCounts = TopologyCounts(geometry.Topology);
        string gmsh = NativeTool.Resolve("gmsh", configuredGmsh);
        string tempDir = Path.Combine(Path.GetTempPath(), "mustelem-cad-edit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string ext = Path.GetExtension(geometry.FileName).ToLowerInvariant();
            File.WriteAllBytes(Path.Combine(tempDir, "source" + ext), geometry.Data);
            string brepOut = Path.Combine(tempDir, "edited.brep");
            string topoOut = Path.Combine(tempDir, "edited_topo.msh");
            string driver = Path.Combine(tempDir, "edit.geo");
            File.WriteAllText(driver,
                $"SetFactory(\"OpenCASCADE\");\nMerge \"source{ext}\";\n{occBody}\n" +
                "Save \"edited.brep\";\n" +
                "Mesh.MshFileVersion = 4.1;\nMesh.Binary = 0;\nMesh.SaveWithoutOrphans = 0;\nSave \"edited_topo.msh\";\n");

            var editJob = new NativeJob(gmsh, [driver, "-0", "-v", "2"], tempDir, TimeSpan.FromMinutes(2), 256 * 1024);
            var editRun = await editJob.RunAsync(cancellationToken).ConfigureAwait(false);
            if (editRun.Status == JobStatus.Killed) throw new OperationCanceledException("CAD operation was cancelled.");
            if (editRun.Status == JobStatus.TimedOut) throw new TimeoutException("CAD operation timed out.");
            if (editRun.Status != JobStatus.OK || !File.Exists(brepOut) || !File.Exists(topoOut))
                throw new InvalidDataException($"OpenCASCADE CAD operation '{op}' failed. The current project is unchanged.");

            byte[] brepBytes = File.ReadAllBytes(brepOut);
            var newTopology = CadTopologyCodec.ReadGmsh(File.ReadAllBytes(topoOut), brepBytes);
            var afterCounts = TopologyCounts(newTopology);
            if (afterCounts.Volumes == 0)
                throw new InvalidDataException($"CAD operation '{op}' produced no solid volumes. The current project is unchanged.");

            var warnings = new List<string>();
            if (op == "SPLITBYPLANE" && afterCounts.Volumes <= beforeCounts.Volumes)
                warnings.Add("Cutting plane did not divide any solid volume; verify plane origin and normal intersect the solid.");
            if (faceSizingInvalidated)
                warnings.Add("Previous CAD face mesh sizing was cleared because CAD geometry or topology changed.");
            if (!string.IsNullOrWhiteSpace(editRun.Process?.StandardError))
            {
                foreach (string line in editRun.Process.StandardError.Split('\n'))
                    if (line.TrimStart().StartsWith("Warning", StringComparison.OrdinalIgnoreCase) && warnings.Count < 8)
                        warnings.Add(line.Trim());
            }

            string baseName = Path.GetFileNameWithoutExtension(geometry.FileName);
            string nextFileName = (string.IsNullOrWhiteSpace(baseName) ? "geometry" : baseName) + ".brep";
            var updatedGeometry = new ProjectGeometrySource(nextFileName, brepBytes, newTopology);
            var meshJob = new ProjectGmshJob(sourceProject, updatedGeometry, destination,
                youngsModulus, poissonsRatio, nextOptions, gmsh, structured);
            var meshRun = await meshJob.RunAsync(cancellationToken).ConfigureAwait(false);
            ThrowIfFailed(meshRun, $"Meshing after CAD operation '{op}' failed. The current project is unchanged.");

            var reopened = StaticProjectArchive.Open(destination);
            ComputePartMeasurements(reopened.Model.Mesh, out _, out _, out _, out _, out var types);
            return new(op, "BREP",
                beforeCounts.Volumes, afterCounts.Volumes,
                beforeCounts.Surfaces, afterCounts.Surfaces,
                beforeCounts.Curves, afterCounts.Curves,
                beforeCounts.Points, afterCounts.Points,
                faceSizingInvalidated, warnings.ToArray(),
                reopened.Model.Mesh.Nodes.Count, reopened.Model.Mesh.Elements.Count, types);
        }
        finally { TryDeleteDirectory(tempDir); }
    }

    private static async Task<CadOperationReport> RunFaceExtrudeAndMeshAsync(
        string sourceProject, ReopenedStaticProject project, ProjectGeometrySource geometry, ProjectCadTopology topology,
        string destination, string op, CadEditSettings settings, ProjectGmshOptions? optionsOverride,
        string? configuredGmsh, CancellationToken cancellationToken)
    {
        int faceTag = settings.FaceTag ?? throw new ArgumentException("Select a CAD face tag to extrude.");
        if (!topology.Entities.Any(e => e.Dimension == 2 && e.Tag == faceTag))
            throw new ArgumentException($"CAD face {faceTag} does not exist in retained topology.");
        if (settings.Layers is < 1 or > 50)
            throw new ArgumentException("Extrusion layer count must be between 1 and 50.");

        string extrudeClause;
        if (op == "SWEEPFACE")
        {
            if (!new[] { settings.Dx, settings.Dy, settings.Dz }.All(double.IsFinite))
                throw new ArgumentException("Sweep vector components must be finite.");
            if (Math.Sqrt(settings.Dx * settings.Dx + settings.Dy * settings.Dy + settings.Dz * settings.Dz) <= 1e-9)
                throw new ArgumentException("Sweep vector must be non-zero.");
            extrudeClause = $"Extrude {{ {Num(settings.Dx)}, {Num(settings.Dy)}, {Num(settings.Dz)} }}";
        }
        else
        {
            if (!new[] { settings.OriginX, settings.OriginY, settings.OriginZ, settings.AxisX, settings.AxisY, settings.AxisZ, settings.AngleDeg }.All(double.IsFinite))
                throw new ArgumentException("Revolve origin, axis and angle must be finite.");
            double norm = Math.Sqrt(settings.AxisX * settings.AxisX + settings.AxisY * settings.AxisY + settings.AxisZ * settings.AxisZ);
            if (norm <= 1e-12) throw new ArgumentException("Revolve axis direction must be non-zero.");
            if (Math.Abs(settings.AngleDeg) <= 1e-6 || Math.Abs(settings.AngleDeg) >= 360.0)
                throw new ArgumentException("Revolve angle must be non-zero and strictly less than 360 degrees.");
            double rad = settings.AngleDeg * Math.PI / 180.0;
            extrudeClause = $"Extrude {{ {{{Num(settings.AxisX / norm)}, {Num(settings.AxisY / norm)}, {Num(settings.AxisZ / norm)}}}, {{{Num(settings.OriginX)}, {Num(settings.OriginY)}, {Num(settings.OriginZ)}}}, {Num(rad)} }}";
        }

        var (youngsModulus, poissonsRatio) = ProjectGmshRemesh.ExtractElasticMaterial(project.Model);
        var storedOptions = ProjectGmshSettings.TryRead(project.Model);
        var baseOptions = optionsOverride ?? storedOptions ?? new ProjectGmshOptions(10.0);
        // Recombine extrusions of triangular faces generate wedges; portable core stores quadratic C3D15 wedges (2nd order)
        // and linear/quadratic C3D8/C3D20 hexahedra. Enforce 2nd order when recombining triangular faces cleanly.
        bool forceSecondOrder = settings.Recombine && !baseOptions.SecondOrder;
        bool faceSizingInvalidated = baseOptions.FaceSize != null || storedOptions?.FaceSize != null;
        var nextOptions = baseOptions with { FaceSize = null, SecondOrder = baseOptions.SecondOrder || forceSecondOrder };
        nextOptions.Validate();

        var beforeCounts = TopologyCounts(topology);
        string gmsh = NativeTool.Resolve("gmsh", configuredGmsh);
        string tempDir = Path.Combine(Path.GetTempPath(), "mustelem-cad-extrude-" + Guid.NewGuid().ToString("N"));
        string stagedProject = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(destination))!,
            "." + Path.GetFileNameWithoutExtension(destination) + ".mustelem-" + Guid.NewGuid().ToString("N") + ".pma");
        Directory.CreateDirectory(tempDir);
        try
        {
            string ext = Path.GetExtension(geometry.FileName).ToLowerInvariant();
            File.WriteAllBytes(Path.Combine(tempDir, "source" + ext), geometry.Data);
            string brepOut = Path.Combine(tempDir, "extruded.brep");
            string topoOut = Path.Combine(tempDir, "topology.msh");
            string meshOut = Path.Combine(tempDir, "volume.msh");
            string driver = Path.Combine(tempDir, "extrude.geo");
            string recombine = settings.Recombine ? " Recombine;" : "";
            string script =
                $"SetFactory(\"OpenCASCADE\");\nMerge \"source{ext}\";\n" +
                $"{extrudeClause} {{ Surface{{{faceTag.ToString(CultureInfo.InvariantCulture)}}}; Layers{{{settings.Layers.ToString(CultureInfo.InvariantCulture)}}};{recombine} }}\n" +
                "Save \"extruded.brep\";\n" +
                "Mesh.MshFileVersion = 4.1;\nMesh.Binary = 0;\nMesh.SaveWithoutOrphans = 0;\nSave \"topology.msh\";\n" +
                "Mesh.MshFileVersion = 2.2;\n";
            File.WriteAllText(driver, script);

            var args = new List<string>
            {
                driver, "-3", "-format", "msh2", "-o", meshOut,
                "-order", nextOptions.SecondOrder ? "2" : "1", "-nt", "1",
                "-clmax", Num(nextOptions.MaximumElementSize), "-v", "2",
                "-setnumber", "Mesh.SecondOrderLinear", "1",
                "-setnumber", "Mesh.SecondOrderIncomplete", "1"
            };
            if (nextOptions.MinimumElementSize is { } minSize)
            {
                args.Add("-clmin"); args.Add(Num(minSize));
            }
            if (nextOptions.Optimize) args.Add("-optimize");

            var job = new NativeJob(gmsh, args, tempDir, TimeSpan.FromMinutes(3), 256 * 1024);
            var run = await job.RunAsync(cancellationToken).ConfigureAwait(false);
            if (run.Status == JobStatus.Killed) throw new OperationCanceledException("CAD extrusion was cancelled.");
            if (run.Status == JobStatus.TimedOut) throw new TimeoutException("CAD extrusion timed out.");
            if (run.Status != JobStatus.OK || !File.Exists(brepOut) || !File.Exists(topoOut) || !File.Exists(meshOut))
                throw new InvalidDataException($"CAD face extrusion '{op}' failed. Ensure the face does not self-intersect the sweep/revolve path.");

            byte[] brepBytes = File.ReadAllBytes(brepOut);
            var newTopology = CadTopologyCodec.ReadGmsh(File.ReadAllBytes(topoOut), brepBytes);
            string baseName = Path.GetFileNameWithoutExtension(geometry.FileName);
            var updatedGeometry = new ProjectGeometrySource((string.IsNullOrWhiteSpace(baseName) ? "geometry" : baseName) + ".brep", brepBytes, newTopology);
            ProjectMeshImport.Import(meshOut, stagedProject, youngsModulus, poissonsRatio, updatedGeometry, nextOptions);
            var rebindWarnings = ProjectModelRebinder.RebindFile(sourceProject, stagedProject, updatedGeometry);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(stagedProject, Path.GetFullPath(destination), false);

            var reopened = StaticProjectArchive.Open(destination);
            var afterCounts = TopologyCounts(newTopology);
            ComputePartMeasurements(reopened.Model.Mesh, out _, out _, out _, out _, out var types);
            var warnings = new List<string>();
            warnings.AddRange(rebindWarnings);
            if (forceSecondOrder)
                warnings.Add("Upgraded element order to 2nd order so structured extruded wedges/hexahedra map cleanly to CalculiX C3D15/C3D20.");
            if (faceSizingInvalidated)
                warnings.Add("Previous CAD face mesh sizing was cleared because CAD topology changed.");
            return new(op, "BREP",
                beforeCounts.Volumes, afterCounts.Volumes,
                beforeCounts.Surfaces, afterCounts.Surfaces,
                beforeCounts.Curves, afterCounts.Curves,
                beforeCounts.Points, afterCounts.Points,
                faceSizingInvalidated, warnings.ToArray(),
                reopened.Model.Mesh.Nodes.Count, reopened.Model.Mesh.Elements.Count, types);
        }
        finally
        {
            TryDeleteDirectory(tempDir);
            try { if (File.Exists(stagedProject)) File.Delete(stagedProject); } catch { }
        }
    }

    private static ProjectGeometrySource RequireEditableCad(ReopenedStaticProject project)
    {
        var geometry = project.GeometrySource ?? throw new NotSupportedException("This project has no retained CAD geometry.");
        string ext = Path.GetExtension(geometry.FileName).ToLowerInvariant();
        if (!IsEditableCadExtension(ext))
            throw new NotSupportedException("CAD transforms and topology edits require retained STEP, IGES or BREP geometry.");
        return geometry;
    }

    private static int[] ResolveTargetVolumes(ProjectCadTopology topology, int[]? requested)
    {
        var all = topology.Entities.Where(e => e.Dimension == 3).Select(e => e.Tag).Order().ToArray();
        if (all.Length == 0) throw new NotSupportedException("Retained CAD topology contains no solid volumes.");
        if (requested == null || requested.Length == 0) return all;
        var valid = all.ToHashSet();
        var chosen = requested.Distinct().Order().ToArray();
        if (chosen.Any(tag => !valid.Contains(tag)))
            throw new ArgumentException("One or more requested CAD volume tags do not exist in retained topology.");
        return chosen;
    }

    private static string RemoveFreeSurfacesScript() =>
        "mustelemAllS() = Surface{:};\n" +
        "mustelemVolS() = Boundary{ Volume{:}; };\n" +
        "For mustelemI In {0:#mustelemAllS()-1}\n" +
        "  mustelemS = mustelemAllS(mustelemI);\n" +
        "  mustelemFound = 0;\n" +
        "  For mustelemJ In {0:#mustelemVolS()-1}\n" +
        "    If (mustelemS == Fabs(mustelemVolS(mustelemJ)))\n" +
        "      mustelemFound = 1;\n" +
        "    EndIf\n" +
        "  EndFor\n" +
        "  If (mustelemFound == 0)\n" +
        "    Recursive Delete { Surface{mustelemS}; }\n" +
        "  EndIf\n" +
        "EndFor\n";

    private static void ThrowIfFailed(ProjectGmshResult result, string fallbackMessage)
    {
        if (result.Status == ProjectGmshStatus.Succeeded) return;
        if (result.Status == ProjectGmshStatus.Cancelled) throw new OperationCanceledException("Meshing operation was cancelled.");
        if (result.Status == ProjectGmshStatus.TimedOut) throw new TimeoutException("Meshing operation timed out.");
        if (result.Error is ArgumentException or NotSupportedException or InvalidDataException)
            throw result.Error;
        throw new InvalidDataException(result.Error?.Message ?? fallbackMessage);
    }

    private static (int Points, int Curves, int Surfaces, int Volumes) TopologyCounts(ProjectCadTopology? topo) =>
        topo == null ? (0, 0, 0, 0) : (
            topo.Entities.Count(e => e.Dimension == 0),
            topo.Entities.Count(e => e.Dimension == 1),
            topo.Entities.Count(e => e.Dimension == 2),
            topo.Entities.Count(e => e.Dimension == 3));

    internal static string? ResolveMeshSurfaceName(FeMesh mesh, CadEntity faceEntity,
                                                   Dictionary<(int Dimension, int Tag), string> physicalMap)
    {
        foreach (int ptag in faceEntity.PhysicalTags)
        {
            if (physicalMap.TryGetValue((2, ptag), out string? raw))
            {
                string sanitized = SanitizeGmshName(raw, $"CAD_FACE_{faceEntity.Tag}");
                if (mesh.Surfaces.ContainsKey(sanitized)) return sanitized;
            }
        }
        string fallback = $"CAD_FACE_{faceEntity.Tag}";
        return mesh.Surfaces.ContainsKey(fallback) ? fallback : null;
    }

    private static string SanitizeGmshName(string raw, string fallback)
    {
        string candidate = new(raw.Select(c => char.IsLetterOrDigit(c) || c is '_' or '-' or '(' or ')' ? c : '_').ToArray());
        if (!candidate.Any(char.IsLetter)) candidate = fallback + "_" + candidate;
        if (candidate.Length > 64) candidate = candidate[..64];
        return candidate;
    }

    private static PartMeasurementInfo[] ComputePartMeasurements(
        FeMesh mesh, out double totalVolume, out double totalSurfaceArea,
        out double[]? totalCom, out double[]? totalBounds, out ElementTypeCount[] overallTypes)
    {
        totalVolume = 0;
        totalSurfaceArea = 0;
        double weightedX = 0, weightedY = 0, weightedZ = 0;
        totalBounds = null;
        var globalTypeCounts = new Dictionary<string, (string Ccx, int Count)>();
        var parts = new List<PartMeasurementInfo>();

        // Precompute exterior boundary face area per part via element-face incidence
        var faceOwnership = new Dictionary<string, List<(int PartId, FeElement Element, FeFaceName Face)>>();
        foreach (var element in mesh.Elements.Values)
        {
            foreach (var face in SolidFaceNames(element))
            {
                int[] fn = element.GetNodeIdsFromFaceName(face);
                int cornerCount = fn.Length switch { 6 => 3, 8 => 4, _ => fn.Length };
                string key = string.Join(",", fn.Take(cornerCount).Order());
                if (!faceOwnership.TryGetValue(key, out var list)) faceOwnership[key] = list = [];
                list.Add((element.PartId, element, face));
            }
        }
        var partAreas = new Dictionary<int, double>();
        foreach (var owners in faceOwnership.Values)
        {
            if (owners.Count == 1)
            {
                var (partId, element, face) = owners[0];
                double a = element.GetArea(face, mesh.Nodes);
                if (double.IsFinite(a) && a > 0)
                    partAreas[partId] = partAreas.GetValueOrDefault(partId) + a;
            }
            else if (owners.Count == 2 && owners[0].PartId != owners[1].PartId)
            {
                foreach (var (partId, element, face) in owners)
                {
                    double a = element.GetArea(face, mesh.Nodes);
                    if (double.IsFinite(a) && a > 0)
                        partAreas[partId] = partAreas.GetValueOrDefault(partId) + a;
                }
            }
        }

        foreach (var part in mesh.Parts.Values)
        {
            double partVol = 0, px = 0, py = 0, pz = 0;
            double[]? pBounds = null;
            var partTypes = new Dictionary<string, (string Ccx, int Count)>();
            foreach (int eid in part.Labels)
            {
                if (!mesh.Elements.TryGetValue(eid, out var element)) continue;
                var (typeName, ccxName) = ElementTypeLabels(element, part as MeshPart);
                partTypes[typeName] = (ccxName, partTypes.GetValueOrDefault(typeName).Count + 1);
                globalTypeCounts[typeName] = (ccxName, globalTypeCounts.GetValueOrDefault(typeName).Count + 1);

                double[] cg = element.GetCG(mesh.Nodes, out double vol);
                if (double.IsFinite(vol) && vol > 0 && cg.Length == 3 && cg.All(double.IsFinite))
                {
                    partVol += vol;
                    px += cg[0] * vol; py += cg[1] * vol; pz += cg[2] * vol;
                }
            }
            foreach (int nid in part.NodeLabels)
            {
                if (!mesh.Nodes.TryGetValue(nid, out var node)) continue;
                pBounds = MergePoint(pBounds, node.X, node.Y, node.Z);
            }
            totalBounds = MergeBounds(totalBounds, pBounds);
            double pArea = partAreas.GetValueOrDefault(part.PartId);
            totalVolume += partVol;
            totalSurfaceArea += pArea;
            weightedX += px; weightedY += py; weightedZ += pz;
            double[] com = partVol > 0 ? [px / partVol, py / partVol, pz / partVol] : [0, 0, 0];
            parts.Add(new(part.Name, part.PartId, part.Labels.Length, part.NodeLabels.Length,
                partVol, pArea, com, pBounds ?? [0, 0, 0, 0, 0, 0],
                partTypes.OrderBy(k => k.Key).Select(k => new ElementTypeCount(k.Key, k.Value.Ccx, k.Value.Count)).ToArray()));
        }

        totalCom = totalVolume > 0 ? [weightedX / totalVolume, weightedY / totalVolume, weightedZ / totalVolume] : null;
        overallTypes = globalTypeCounts.OrderBy(k => k.Key).Select(k => new ElementTypeCount(k.Key, k.Value.Ccx, k.Value.Count)).ToArray();
        return parts.ToArray();
    }

    private static (string Name, string CalculixType) ElementTypeLabels(FeElement element, MeshPart? part) => element switch
    {
        LinearTetraElement => ("LinearTetra", (part?.LinearTetraType ?? FeElementTypeLinearTetra.C3D4).ToString()),
        ParabolicTetraElement => ("ParabolicTetra", (part?.ParabolicTetraType ?? FeElementTypeParabolicTetra.C3D10).ToString()),
        LinearHexaElement => ("LinearHexa", (part?.LinearHexaType ?? FeElementTypeLinearHexa.C3D8).ToString()),
        ParabolicHexaElement => ("ParabolicHexa", (part?.ParabolicHexaType ?? FeElementTypeParabolicHexa.C3D20).ToString()),
        ParabolicWedgeElement => ("ParabolicWedge", (part?.ParabolicWedgeType ?? FeElementTypeParabolicWedge.C3D15).ToString()),
        _ => (element.GetType().Name, element.GetType().Name)
    };

    private static FeFaceName[] SolidFaceNames(FeElement element) => element switch
    {
        LinearTetraElement or ParabolicTetraElement => [FeFaceName.S1, FeFaceName.S2, FeFaceName.S3, FeFaceName.S4],
        ParabolicWedgeElement => [FeFaceName.S1, FeFaceName.S2, FeFaceName.S3, FeFaceName.S4, FeFaceName.S5],
        LinearHexaElement or ParabolicHexaElement => [FeFaceName.S1, FeFaceName.S2, FeFaceName.S3, FeFaceName.S4, FeFaceName.S5, FeFaceName.S6],
        _ => []
    };

    private static int CountSurfaceFaces(FeMesh mesh, FeSurface surface)
    {
        if (surface.Type != FeSurfaceType.Element || surface.ElementFaces == null) return 0;
        int count = 0;
        foreach (string setName in surface.ElementFaces.Values)
            if (mesh.ElementSets.TryGetValue(setName, out var set)) count += set.Labels.Length;
        return count;
    }

    private static double ComputeSurfaceArea(FeMesh mesh, FeSurface surface)
    {
        if (surface.Type != FeSurfaceType.Element || surface.ElementFaces == null) return 0;
        double sum = 0;
        foreach (var entry in surface.ElementFaces)
        {
            if (!mesh.ElementSets.TryGetValue(entry.Value, out var set)) continue;
            foreach (int eid in set.Labels)
            {
                if (!mesh.Elements.TryGetValue(eid, out var element)) continue;
                double a = element.GetArea(entry.Key, mesh.Nodes);
                if (double.IsFinite(a) && a > 0) sum += a;
            }
        }
        return sum;
    }

    private static double[]? MergePoint(double[]? bounds, double x, double y, double z)
    {
        if (bounds == null) return [x, y, z, x, y, z];
        return [Math.Min(bounds[0], x), Math.Min(bounds[1], y), Math.Min(bounds[2], z),
                Math.Max(bounds[3], x), Math.Max(bounds[4], y), Math.Max(bounds[5], z)];
    }

    private static double[]? MergeBounds(double[]? a, double[]? b)
    {
        if (b == null || b.Length != 6) return a;
        if (a == null || a.Length != 6) return b.ToArray();
        return [Math.Min(a[0], b[0]), Math.Min(a[1], b[1]), Math.Min(a[2], b[2]),
                Math.Max(a[3], b[3]), Math.Max(a[4], b[4]), Math.Max(a[5], b[5])];
    }

    private static double[]? BoundsToDimensions(double[]? bounds) =>
        bounds is { Length: 6 } ? [bounds[3] - bounds[0], bounds[4] - bounds[1], bounds[5] - bounds[2]] : null;

    private static string Num(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static string? TryResolveTool(string toolName, string? configured = null)
    {
        try { return NativeTool.Resolve(toolName, configured); }
        catch { return null; }
    }

    private static MesherToolStatus ProbeOptionalTool(string id, string name, string[] binaries, string blockedReason)
    {
        foreach (string binary in binaries)
        {
            string? resolved = TryResolveTool(binary);
            if (resolved != null)
                return new(id, name, true, "installed_unwired", "installed", null,
                    $"{name} binary found on PATH, but portable web execution adapter is not yet wired.", []);
        }
        return new(id, name, false, "blocked_unavailable", null, null, blockedReason, []);
    }

    private static (string? Version, string? OccVersion, string BuildOptions) ReadGmshInfo(string gmshPath)
    {
        try
        {
            var job = new NativeJob(gmshPath, ["-info"], Path.GetTempPath(), TimeSpan.FromSeconds(10), 64 * 1024);
            var run = job.RunAsync(CancellationToken.None).GetAwaiter().GetResult();
            string text = (run.Process?.StandardOutput ?? "") + "\n" + (run.Process?.StandardError ?? "");
            string? version = Regex.Match(text, @"^Version\s*:\s*(.+)$", RegexOptions.Multiline).Groups[1].Value.Trim();
            string? occ = Regex.Match(text, @"^OCC version\s*:\s*(.+)$", RegexOptions.Multiline).Groups[1].Value.Trim();
            string opts = Regex.Match(text, @"^Build options\s*:\s*(.+)$", RegexOptions.Multiline).Groups[1].Value.Trim();
            return (string.IsNullOrEmpty(version) ? null : version, string.IsNullOrEmpty(occ) ? null : occ, opts);
        }
        catch { return (null, null, ""); }
    }

    private static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
