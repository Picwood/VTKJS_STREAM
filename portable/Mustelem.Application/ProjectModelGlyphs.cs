using CaeGlobals;
using CaeMesh;
using CaeModel;

namespace Mustelem.Application;

public sealed record ModelSetupGlyphView(
    string Name,
    string Category,
    string Kind,
    double[][] Points,
    double[][] Directions,
    int[] Rgba,
    double SymbolSize,
    bool Invert = false);

/// <summary>
/// Extracts lightweight persistent 3D glyph overlays (BCs, Forces, Pressures, Gravity, Contacts)
/// directly from the active <see cref="FeModel"/> mesh regions for the 1. Model viewport.
/// </summary>
public static class ProjectModelGlyphs
{
    private const int MaxSamplesPerEntity = 12;

    public static ModelSetupGlyphView[] Build(FeModel model, string? stepName = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        var mesh = model.Mesh;
        if (mesh.Nodes.Count == 0) return [];
        double diag = mesh.BoundingBox.GetDiagonal();
        double symbolSize = double.IsFinite(diag) && diag > 0 ? Math.Max(diag * 0.045, 1e-4) : 1.0;

        var glyphs = new List<ModelSetupGlyphView>();
        var steps = string.IsNullOrWhiteSpace(stepName)
            ? model.StepCollection.StepsList.Where(s => s.Active).ToArray()
            : model.StepCollection.StepsList.Where(s => s.Name.Equals(stepName, StringComparison.OrdinalIgnoreCase)).ToArray();

        foreach (var step in steps)
        {
            foreach (var bc in step.BoundaryConditions.Values)
            {
                if (!bc.Active) continue;
                AddBoundaryGlyphs(mesh, step.Name, bc, symbolSize, glyphs);
            }
            foreach (var load in step.Loads.Values)
            {
                if (!load.Active) continue;
                AddLoadGlyphs(mesh, step.Name, load, symbolSize, glyphs);
            }
        }

        foreach (var pair in model.ContactPairs.Values)
        {
            if (!pair.Active) continue;
            AddSurfaceMarkerGlyph(mesh, $"Contact · {pair.Name} (Master)", "contact-master",
                pair.MasterRegionType, pair.MasterRegionName, [217, 119, 6, 255], symbolSize * 0.85, invert: false, glyphs);
            AddSurfaceMarkerGlyph(mesh, $"Contact · {pair.Name} (Slave)", "contact-slave",
                pair.SlaveRegionType, pair.SlaveRegionName, [8, 145, 178, 255], symbolSize * 0.85, invert: true, glyphs);
        }

        return glyphs.ToArray();
    }

    private static void AddBoundaryGlyphs(FeMesh mesh, string stepName, BoundaryCondition bc, double symbolSize, List<ModelSetupGlyphView> glyphs)
    {
        var pts = SampleRegionPoints(mesh, bc.RegionType, bc.RegionName);
        if (pts.Length == 0) return;

        double[] dir = bc switch
        {
            FixedBC => [0, 0, 1],
            DisplacementRotation dr => new double[]
            {
                !double.IsNaN(dr.U1.Value) ? 1 : 0,
                !double.IsNaN(dr.U2.Value) ? 1 : 0,
                !double.IsNaN(dr.U3.Value) ? 1 : 0,
            },
            _ => [0, 0, 1],
        };
        if (dir[0] == 0 && dir[1] == 0 && dir[2] == 0) dir = [0, 0, 1];
        NormalizeSafe(dir);
        var dirs = Enumerable.Range(0, pts.Length).Select(_ => (double[])dir.Clone()).ToArray();
        glyphs.Add(new ModelSetupGlyphView(
            $"BC · {stepName} · {bc.Name}",
            "boundary",
            bc is FixedBC ? "general-cone" : "displacement-cone",
            pts,
            dirs,
            [22, 163, 74, 255],
            symbolSize));
    }

    private static void AddLoadGlyphs(FeMesh mesh, string stepName, Load load, double symbolSize, List<ModelSetupGlyphView> glyphs)
    {
        switch (load)
        {
            case CLoad c:
            {
                var pts = SampleRegionPoints(mesh, c.RegionType, c.RegionName);
                if (pts.Length == 0) return;
                double[] dir = [c.F1.Value, c.F2.Value, c.F3.Value];
                NormalizeSafe(dir);
                var dirs = Enumerable.Range(0, pts.Length).Select(_ => (double[])dir.Clone()).ToArray();
                glyphs.Add(new ModelSetupGlyphView($"Force · {stepName} · {c.Name}", "force", "oriented-arrow",
                    pts, dirs, [220, 38, 38, 255], symbolSize));
                break;
            }
            case STLoad st:
            {
                var pts = SampleRegionPoints(mesh, st.RegionType, st.SurfaceName);
                if (pts.Length == 0) return;
                double[] dir = [st.F1.Value, st.F2.Value, st.F3.Value];
                NormalizeSafe(dir);
                var dirs = Enumerable.Range(0, pts.Length).Select(_ => (double[])dir.Clone()).ToArray();
                glyphs.Add(new ModelSetupGlyphView($"Traction · {stepName} · {st.Name}", "force", "oriented-arrow",
                    pts, dirs, [234, 88, 12, 255], symbolSize));
                break;
            }
            case GravityLoad g:
            {
                var bb = mesh.BoundingBox;
                double[] center = [(bb.MinX + bb.MaxX) * 0.5, (bb.MinY + bb.MaxY) * 0.5, (bb.MinZ + bb.MaxZ) * 0.5];
                double[] dir = [g.F1.Value, g.F2.Value, g.F3.Value];
                NormalizeSafe(dir);
                glyphs.Add(new ModelSetupGlyphView($"Gravity · {stepName} · {g.Name}", "gravity", "oriented-arrow",
                    [center], [dir], [13, 148, 136, 255], symbolSize * 1.4));
                break;
            }
            case DLoad p when p.GetType() == typeof(DLoad):
            {
                var samples = SampleSurfaceFaces(mesh, p.SurfaceName);
                if (samples.Length == 0) return;
                double sign = p.Magnitude.Value >= 0 ? -1.0 : 1.0;
                var pts = samples.Select(s => s.Center).ToArray();
                var dirs = samples.Select(s => new[] { s.Normal[0] * sign, s.Normal[1] * sign, s.Normal[2] * sign }).ToArray();
                glyphs.Add(new ModelSetupGlyphView($"Pressure · {stepName} · {p.Name}", "pressure", "oriented-arrow",
                    pts, dirs, [37, 99, 235, 255], symbolSize, Invert: true));
                break;
            }
        }
    }

    private static void AddSurfaceMarkerGlyph(FeMesh mesh, string name, string category, RegionTypeEnum regionType, string regionName,
        int[] rgba, double symbolSize, bool invert, List<ModelSetupGlyphView> glyphs)
    {
        if (regionType == RegionTypeEnum.SurfaceName)
        {
            var samples = SampleSurfaceFaces(mesh, regionName);
            if (samples.Length > 0)
            {
                glyphs.Add(new ModelSetupGlyphView(name, category, "general-cone",
                    samples.Select(s => s.Center).ToArray(),
                    samples.Select(s => s.Normal).ToArray(),
                    rgba, symbolSize, Invert: invert));
                return;
            }
        }
        var pts = SampleRegionPoints(mesh, regionType, regionName);
        if (pts.Length == 0) return;
        var dirs = Enumerable.Range(0, pts.Length).Select(_ => new[] { 0.0, 0.0, 1.0 }).ToArray();
        glyphs.Add(new ModelSetupGlyphView(name, category, "general-cone", pts, dirs, rgba, symbolSize, Invert: invert));
    }

    private static (double[] Center, double[] Normal)[] SampleSurfaceFaces(FeMesh mesh, string surfaceName)
    {
        if (!mesh.Surfaces.TryGetValue(surfaceName, out var surface) || surface.ElementFaces == null) return [];
        var list = new List<(double[] Center, double[] Normal)>();
        foreach (var kv in surface.ElementFaces)
        {
            if (!mesh.ElementSets.TryGetValue(kv.Value, out var elSet)) continue;
            int step = Math.Max(1, elSet.Labels.Length / MaxSamplesPerEntity);
            for (int i = 0; i < elSet.Labels.Length && list.Count < MaxSamplesPerEntity; i += step)
            {
                int eid = elSet.Labels[i];
                if (!mesh.Elements.ContainsKey(eid)) continue;
                try
                {
                    mesh.GetElementFaceCenterAndNormal(eid, kv.Key, out double[] c, out double[] n, out _);
                    NormalizeSafe(n);
                    list.Add((c, n));
                }
                catch { /* skip degenerate face */ }
            }
        }
        return list.ToArray();
    }

    private static double[][] SampleRegionPoints(FeMesh mesh, RegionTypeEnum regionType, string regionName)
    {
        int[]? labels = regionType switch
        {
            RegionTypeEnum.NodeSetName => mesh.NodeSets.TryGetValue(regionName, out var ns) ? ns.Labels : null,
            RegionTypeEnum.PartName => mesh.Parts.TryGetValue(regionName, out var pt) ? pt.NodeLabels : null,
            RegionTypeEnum.SurfaceName => mesh.Surfaces.TryGetValue(regionName, out var sf) && mesh.NodeSets.TryGetValue(sf.NodeSetName, out var sns) ? sns.Labels : null,
            RegionTypeEnum.ReferencePointName => mesh.ReferencePoints.TryGetValue(regionName, out var rp) ? null : null,
            _ => null,
        };
        if (regionType == RegionTypeEnum.ReferencePointName && mesh.ReferencePoints.TryGetValue(regionName, out var rpNode))
            return [new[] { rpNode.X.Value, rpNode.Y.Value, rpNode.Z.Value }];
        if (labels == null || labels.Length == 0) return [];
        int stride = Math.Max(1, labels.Length / MaxSamplesPerEntity);
        var pts = new List<double[]>();
        for (int i = 0; i < labels.Length && pts.Count < MaxSamplesPerEntity; i += stride)
        {
            if (mesh.Nodes.TryGetValue(labels[i], out var node)) pts.Add([node.X, node.Y, node.Z]);
        }
        return pts.ToArray();
    }

    private static void NormalizeSafe(double[] v)
    {
        double len = Math.Sqrt(v[0] * v[0] + v[1] * v[1] + v[2] * v[2]);
        if (len > 1e-12 && double.IsFinite(len)) { v[0] /= len; v[1] /= len; v[2] /= len; }
        else { v[0] = 0; v[1] = 0; v[2] = 1; }
    }
}
