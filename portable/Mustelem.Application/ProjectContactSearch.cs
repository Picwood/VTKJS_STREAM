using CaeGlobals;
using CaeMesh;
using CaeMesh.ContactSearchNamespace;
using CaeModel;
using Mustelem.Persistence;

namespace Mustelem.Application;

public sealed record DetectedContactPairView(
    string Name,
    string MasterPart,
    string SlavePart,
    string MasterSurfaceName,
    string SlaveSurfaceName,
    int MasterFaceCount,
    int SlaveFaceCount);

public sealed record ContactAutoDetectReport(
    DetectedContactPairView[] Pairs,
    string? CreatedInteraction,
    int CreatedCount);

/// <summary>
/// Wraps upstream <see cref="ContactSearch"/> for multi-body assembly gap/clearance contact detection
/// and optional surface + surface-interaction + contact-pair creation.
/// </summary>
public static class ProjectContactSearch
{
    public static ContactAutoDetectReport Detect(
        FeModel model,
        double tolerance = 0.25,
        double angleDeg = 35.0,
        bool groupByParts = true)
    {
        ArgumentNullException.ThrowIfNull(model);
        var results = RunSearch(model, tolerance, angleDeg, groupByParts);
        return new ContactAutoDetectReport(
            results.Select(r => new DetectedContactPairView(
                r.Name, r.MasterPart, r.SlavePart, r.MasterSurface, r.SlaveSurface,
                r.MasterFaceIds.Length, r.SlaveFaceIds.Length)).ToArray(),
            null,
            0);
    }

    public static ContactAutoDetectReport AutoDetectAndCreateCopy(
        string source,
        string destination,
        double tolerance = 0.25,
        double angleDeg = 35.0,
        bool groupByParts = true,
        double? frictionCoefficient = null)
    {
        var project = StaticProjectArchive.Open(source);
        var model = project.Model;
        if (model.CalculixUserKeywords?.Count > 0)
            throw new NotSupportedException("Clear custom CalculiX user keywords before auto-creating contact pairs.");

        var detected = RunSearch(model, tolerance, angleDeg, groupByParts);
        if (detected.Count == 0)
        {
            ProjectEdits.SaveNew(destination, project);
            return new ContactAutoDetectReport([], null, 0);
        }

        string interactionName = "AutoContact_Interaction";
        if (!model.SurfaceInteractions.ContainsKey(interactionName))
        {
            var interaction = new SurfaceInteraction(interactionName);
            interaction.AddProperty(new SurfaceBehavior { PressureOverclosureType = PressureOverclosureEnum.Hard });
            if (frictionCoefficient.HasValue && frictionCoefficient.Value > 0)
                interaction.AddProperty(new Friction(frictionCoefficient.Value, double.NaN));
            model.SurfaceInteractions.Add(interaction.Name, interaction);
        }

        var views = new List<DetectedContactPairView>();
        int created = 0;
        foreach (var item in detected)
        {
            string masterSurfName = UniqueSurfaceName(model.Mesh, item.MasterSurface);
            string slaveSurfName = UniqueSurfaceName(model.Mesh, item.SlaveSurface, masterSurfName);

            var masterFaces = item.MasterFaceIds
                .Select(id => new ProjectElementFace(id / 10, FeElement.FaceNameFromVtkCellId(id % 10).ToString()));
            var slaveFaces = item.SlaveFaceIds
                .Select(id => new ProjectElementFace(id / 10, FeElement.FaceNameFromVtkCellId(id % 10).ToString()));

            var masterSurf = ProjectSurfaces.Build(model.Mesh, masterSurfName, masterFaces);
            model.Mesh.Surfaces.Add(masterSurf.Name, masterSurf);
            var slaveSurf = ProjectSurfaces.Build(model.Mesh, slaveSurfName, slaveFaces);
            model.Mesh.Surfaces.Add(slaveSurf.Name, slaveSurf);

            string pairName = UniquePairName(model, item.Name);
            var pair = new ContactPair(pairName, interactionName, ContactPairMethod.SurfaceToSurface,
                smallSliding: false, adjust: false, adjustmentSize: double.NaN,
                masterSurfName, RegionTypeEnum.SurfaceName,
                slaveSurfName, RegionTypeEnum.SurfaceName)
            { Active = true };
            model.ContactPairs.Add(pair.Name, pair);

            created++;
            views.Add(new DetectedContactPairView(
                pairName, item.MasterPart, item.SlavePart, masterSurfName, slaveSurfName,
                item.MasterFaceIds.Length, item.SlaveFaceIds.Length));
        }

        ProjectEdits.SaveNew(destination, project);
        return new ContactAutoDetectReport(views.ToArray(), interactionName, created);
    }

    private sealed record ResolvedSearchCandidate(
        string Name,
        string MasterPart,
        string SlavePart,
        string MasterSurface,
        string SlaveSurface,
        int[] MasterFaceIds,
        int[] SlaveFaceIds);

    private static List<ResolvedSearchCandidate> RunSearch(FeModel model, double tolerance, double angleDeg, bool groupByParts)
    {
        if (!double.IsFinite(tolerance) || tolerance < 0)
            throw new ArgumentOutOfRangeException(nameof(tolerance), "Gap tolerance must be non-negative and finite.");
        if (!double.IsFinite(angleDeg) || angleDeg is < 0 or > 90)
            throw new ArgumentOutOfRangeException(nameof(angleDeg), "Angle tolerance must be between 0 and 90 degrees.");

        var mesh = model.Mesh;
        foreach (var part in mesh.Parts.Values)
        {
            if (part.Visualization.Cells == null || part.Visualization.CellIdsByFace == null)
                mesh.ExtractPartVisualization(part, false, Globals.EdgeAngle);
        }

        var search = new ContactSearch(mesh, model.Geometry)
        {
            GroupContactPairsBy = groupByParts ? GroupContactPairsByEnum.ByParts : GroupContactPairsByEnum.None
        };
        var items = search.FindContactPairs(tolerance, angleDeg,
            GeometryFilterEnum.Solid | GeometryFilterEnum.Shell | GeometryFilterEnum.IgnoreHidden, true) ?? [];

        var output = new List<ResolvedSearchCandidate>();
        int idx = 1;
        foreach (var item in items)
        {
            if (item.Unresolved || item.MasterGeometryIds == null || item.SlaveGeometryIds == null) continue;
            int[] masterFaces = mesh.GetIdsFromGeometryIds(item.MasterGeometryIds.ToArray(), vtkSelectItem.Surface);
            int[] slaveFaces = mesh.GetIdsFromGeometryIds(item.SlaveGeometryIds.ToArray(), vtkSelectItem.Surface);
            if (masterFaces.Length == 0 || slaveFaces.Length == 0) continue;

            string baseName = SanitizeIdentifier($"Auto_{item.MasterName}_{item.SlaveName}_{idx++}");
            output.Add(new ResolvedSearchCandidate(
                baseName,
                item.MasterName,
                item.SlaveName,
                SanitizeIdentifier($"AutoSurf_M_{item.MasterName}_{idx}"),
                SanitizeIdentifier($"AutoSurf_S_{item.SlaveName}_{idx}"),
                masterFaces,
                slaveFaces));
        }
        return output;
    }

    private static string UniqueSurfaceName(FeMesh mesh, string baseName, string? reserved = null)
    {
        string name = baseName;
        int suffix = 2;
        while (mesh.Surfaces.ContainsKey(name) || string.Equals(name, reserved, StringComparison.OrdinalIgnoreCase))
            name = $"{baseName}_{suffix++}";
        return name;
    }

    private static string UniquePairName(FeModel model, string baseName)
    {
        string name = baseName;
        int suffix = 2;
        while (model.ContactPairs.ContainsKey(name))
            name = $"{baseName}_{suffix++}";
        return name;
    }

    private static string SanitizeIdentifier(string raw)
    {
        var chars = raw.Select(c => char.IsLetterOrDigit(c) || c == '_' ? c : '_').ToArray();
        string cleaned = new string(chars).Trim('_');
        if (cleaned.Length == 0 || !char.IsLetter(cleaned[0])) cleaned = "S_" + cleaned;
        return cleaned.Length > 48 ? cleaned[..48] : cleaned;
    }
}
