using CaeGlobals;
using CaeMesh;
using CaeModel;
using Mustelem.Persistence;

namespace Mustelem.Application;

/// <summary>
/// Preserves multi-material definitions, plasticity curves, thermal properties, parameters,
/// amplitudes, steps, BCs, loads, contacts, constraints, and keywords across CAD remeshing
/// and CAD geometry edits, automatically rebinding CAD-named regions and flagging stale raw sets.
/// </summary>
public static class ProjectModelRebinder
{
    public static string[] RebindFile(
        string previousProjectPath,
        string remeshedProjectPath,
        ProjectGeometrySource? updatedGeometry = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(previousProjectPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(remeshedProjectPath);
        var previous = StaticProjectArchive.Open(previousProjectPath);
        var remeshed = StaticProjectArchive.Open(remeshedProjectPath);
        var warnings = RebindModels(previous.Model, remeshed.Model);

        string staged = Path.Combine(
            Path.GetDirectoryName(Path.GetFullPath(remeshedProjectPath))!,
            "." + Path.GetFileNameWithoutExtension(remeshedProjectPath) + ".rebind-" + Guid.NewGuid().ToString("N") + ".pma");
        try
        {
            ProjectEdits.SaveNew(staged, previous.Model, updatedGeometry ?? remeshed.GeometrySource);
            File.Move(staged, Path.GetFullPath(remeshedProjectPath), overwrite: true);
        }
        finally
        {
            try { if (File.Exists(staged)) File.Delete(staged); } catch { }
        }
        return warnings;
    }

    public static string[] RebindModels(FeModel targetModel, FeModel freshMeshModel)
    {
        ArgumentNullException.ThrowIfNull(targetModel);
        ArgumentNullException.ThrowIfNull(freshMeshModel);
        var warnings = new List<string>();
        var oldMesh = targetModel.Mesh;
        var newMesh = freshMeshModel.Mesh;

        // Retain user-authored coordinate systems and reference points across remesh.
        foreach (var kv in oldMesh.CoordinateSystems)
        {
            if (!newMesh.CoordinateSystems.ContainsKey(kv.Key))
                newMesh.CoordinateSystems.Add(kv.Key, kv.Value);
        }
        foreach (var kv in oldMesh.ReferencePoints)
        {
            if (!newMesh.ReferencePoints.ContainsKey(kv.Key))
                newMesh.ReferencePoints.Add(kv.Key, kv.Value);
        }

        targetModel.SetMesh(newMesh);
        targetModel.UnitSystem?.SetConverterUnits();

        // Preserve default material if previous model had none at all.
        if (targetModel.Materials.Count == 0 && freshMeshModel.Materials.Count > 0)
        {
            foreach (var kv in freshMeshModel.Materials) targetModel.Materials.Add(kv.Key, kv.Value);
        }

        // Rebind or cover sections on the new mesh.
        var coveredParts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (targetModel.Sections.Count == 1 && newMesh.Parts.Count == 1)
        {
            var onlySection = targetModel.Sections.Values.First();
            var onlyPart = newMesh.Parts.Keys.First();
            if (onlySection.RegionType == RegionTypeEnum.PartName &&
                !newMesh.Parts.ContainsKey(onlySection.RegionName))
            {
                onlySection.RegionName = onlyPart;
            }
        }

        foreach (var section in targetModel.Sections.Values)
        {
            if (RegionExists(newMesh, section.RegionType, section.RegionName))
            {
                if (section.Active && section.RegionType == RegionTypeEnum.PartName)
                    coveredParts.Add(section.RegionName);
            }
            else
            {
                section.Active = false;
                warnings.Add($"Section '{section.Name}' deactivated: region '{section.RegionName}' not found after remesh.");
            }
        }

        string? fallbackMaterial = targetModel.Materials.Keys.FirstOrDefault();
        if (fallbackMaterial != null)
        {
            int nextIndex = targetModel.Sections.Count + 1;
            foreach (var part in newMesh.Parts.Values)
            {
                if (coveredParts.Contains(part.Name) ||
                    targetModel.Sections.Values.Any(s => s.RegionType == RegionTypeEnum.PartName &&
                        s.RegionName.Equals(part.Name, StringComparison.OrdinalIgnoreCase)))
                    continue;
                string secName = part.PartType == PartType.Shell ? $"shell-{nextIndex++}" : $"solid-{nextIndex++}";
                while (targetModel.Sections.ContainsKey(secName)) secName += "_";
                Section created = part.PartType == PartType.Shell
                    ? new ShellSection(secName, fallbackMaterial, part.Name, RegionTypeEnum.PartName, 1, false)
                    : new SolidSection(secName, fallbackMaterial, part.Name, RegionTypeEnum.PartName, 1, false);
                targetModel.Sections.Add(secName, created);
            }
        }

        // Validate constraints, contact pairs, initial conditions, and step children.
        foreach (var constraint in targetModel.Constraints.Values)
        {
            bool valid = constraint switch
            {
                Tie tie when tie.GetType() == typeof(Tie) =>
                    RegionExists(newMesh, tie.MasterRegionType, tie.MasterRegionName) &&
                    RegionExists(newMesh, tie.SlaveRegionType, tie.SlaveRegionName),
                RigidBody rb when rb.GetType() == typeof(RigidBody) =>
                    RegionExists(newMesh, RegionTypeEnum.ReferencePointName, rb.ReferencePointName) &&
                    RegionExists(newMesh, rb.RegionType, rb.RegionName),
                SurfaceSpring ss when ss.GetType() == typeof(SurfaceSpring) =>
                    RegionExists(newMesh, ss.RegionType, ss.RegionName),
                _ => true,
            };
            if (!valid && constraint.Active)
            {
                constraint.Active = false;
                warnings.Add($"Constraint '{constraint.Name}' deactivated: region missing after remesh.");
            }
        }

        foreach (var pair in targetModel.ContactPairs.Values)
        {
            bool valid = RegionExists(newMesh, pair.MasterRegionType, pair.MasterRegionName) &&
                         RegionExists(newMesh, pair.SlaveRegionType, pair.SlaveRegionName);
            if (!valid && pair.Active)
            {
                pair.Active = false;
                warnings.Add($"Contact pair '{pair.Name}' deactivated: master/slave surface missing after remesh.");
            }
        }

        foreach (var init in targetModel.InitialConditions.Values)
        {
            if (init is InitialTemperature it && !RegionExists(newMesh, it.RegionType, it.RegionName) && init.Active)
            {
                init.Active = false;
                warnings.Add($"Initial temperature '{init.Name}' deactivated: region '{it.RegionName}' missing after remesh.");
            }
        }

        foreach (var step in targetModel.StepCollection.StepsList)
        {
            foreach (var bc in step.BoundaryConditions.Values)
            {
                if (!RegionExists(newMesh, bc.RegionType, bc.RegionName) && bc.Active)
                {
                    bc.Active = false;
                    warnings.Add($"BC '{step.Name}.{bc.Name}' deactivated: region '{bc.RegionName}' missing after remesh.");
                }
            }
            foreach (var load in step.Loads.Values)
            {
                string regName = load switch
                {
                    DLoad d => d.SurfaceName,
                    FilmHeatTransfer f => f.SurfaceName,
                    RadiationHeatTransfer r => r.SurfaceName,
                    DFlux df => df.SurfaceName,
                    STLoad st => st.SurfaceName,
                    _ => load.RegionName,
                };
                RegionTypeEnum regType = load is DLoad or FilmHeatTransfer or RadiationHeatTransfer or DFlux or STLoad
                    ? RegionTypeEnum.SurfaceName
                    : load.RegionType;
                if (regType != RegionTypeEnum.Selection &&
                    !string.IsNullOrEmpty(regName) &&
                    !RegionExists(newMesh, regType, regName) &&
                    load.Active)
                {
                    load.Active = false;
                    warnings.Add($"Load '{step.Name}.{load.Name}' deactivated: region '{regName}' missing after remesh.");
                }
            }
            foreach (var df in step.DefinedFields.Values)
            {
                if (!RegionExists(newMesh, df.RegionType, df.RegionName) && df.Active)
                {
                    df.Active = false;
                    warnings.Add($"Defined field '{step.Name}.{df.Name}' deactivated: region '{df.RegionName}' missing after remesh.");
                }
            }
            foreach (var ho in step.HistoryOutputs.Values)
            {
                if (ho.RegionType != RegionTypeEnum.Selection &&
                    !string.IsNullOrEmpty(ho.RegionName) &&
                    !RegionExists(newMesh, ho.RegionType, ho.RegionName) &&
                    ho.Active)
                {
                    ho.Active = false;
                    warnings.Add($"History output '{step.Name}.{ho.Name}' deactivated: region '{ho.RegionName}' missing after remesh.");
                }
            }
        }

        return warnings.ToArray();
    }

    private static bool RegionExists(FeMesh mesh, RegionTypeEnum regionType, string? regionName)
    {
        if (string.IsNullOrWhiteSpace(regionName)) return false;
        return regionType switch
        {
            RegionTypeEnum.PartName => mesh.Parts.TryGetValue(regionName, out var pt) && pt.Labels.Length > 0,
            RegionTypeEnum.ElementSetName => mesh.ElementSets.TryGetValue(regionName, out var es) && es.Labels.Length > 0,
            RegionTypeEnum.NodeSetName => mesh.NodeSets.TryGetValue(regionName, out var ns) && ns.Labels.Length > 0,
            RegionTypeEnum.SurfaceName => mesh.Surfaces.TryGetValue(regionName, out var sf) &&
                ((sf.ElementFaces is { Count: > 0 } && sf.ElementFaces.Values.Any(e => mesh.ElementSets.TryGetValue(e, out var ses) && ses.Labels.Length > 0)) ||
                 (!string.IsNullOrEmpty(sf.NodeSetName) && mesh.NodeSets.TryGetValue(sf.NodeSetName, out var sns) && sns.Labels.Length > 0)),
            RegionTypeEnum.ReferencePointName => mesh.ReferencePoints.ContainsKey(regionName),
            _ => false,
        };
    }
}
