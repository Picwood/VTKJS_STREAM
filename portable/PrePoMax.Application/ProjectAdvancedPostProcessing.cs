using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using CaeGlobals;
using CaeMesh;
using CaeModel;
using CaeResults;
using PrePoMax.Persistence;

namespace PrePoMax.Application;

public sealed record DerivedFieldStatus(
    string Name,
    string Kind,
    bool Valid,
    string? Error,
    string[] Components,
    DerivedFieldDefinition Definition);

public sealed record DerivedHistoryStatus(
    string Name,
    string Kind,
    bool Valid,
    string? Error,
    string XAxisLabel,
    string XAxisUnit,
    string YAxisUnit,
    int SampleCount,
    DerivedHistoryDefinition Definition);

public sealed record ComplexResultStatus(
    bool HasComplex,
    string ActiveType,
    double AngleDeg,
    string[] AvailableTypes);

public sealed record ExplodedViewRequest(
    double ScaleFactor = 1.0,
    string Method = "AssemblyCenter",
    double Magnification = 2.0,
    string Axes = "XYZ",
    double[]? Center = null,
    bool? StepByStep = null,
    double? Tolerance = null);

public sealed record ExplodedPartOffset(string PartName, double Dx, double Dy, double Dz);

public sealed record ExplodedViewResult(
    bool Active,
    string Method,
    double ScaleFactor,
    double Magnification,
    string Axes,
    ExplodedPartOffset[] Offsets);

public sealed record TransformationMatrixResult(
    string Name,
    string Kind,
    bool Visible,
    double[][] Matrices);

public sealed record ResolvedAnnotation(
    string Id,
    string Name,
    string Kind,
    int NodeId,
    string Text,
    float Value,
    string Units,
    double X,
    double Y,
    double Z,
    double DeformedX,
    double DeformedY,
    double DeformedZ,
    bool Visible,
    double[]? Offset);

public sealed record HistoryJournalReplayReport(
    int ReplayedCount,
    int ActiveDerivedHistoryCount,
    string[] AppliedNames);

public sealed record CompositeLayerPartInfo(
    string PartName,
    string SectionName,
    int LayerNumber,
    string MaterialName,
    double AngleDeg,
    double Thickness,
    int ElementCount,
    string ElementSetName);

public sealed record CompositeLayerGroup(
    string GroupName,
    string ModelPartName,
    CompositeLayerPartInfo[] Layers);

public sealed record CompositeLayersResult(
    bool HasShellResults,
    string? Warning,
    CompositeLayerGroup[] Groups,
    string[] LayerElementSets);

public sealed record PostProcessingOverview(
    ComplexResultStatus Complex,
    DerivedFieldStatus[] DerivedFields,
    DerivedHistoryStatus[] DerivedHistories,
    HistoryCommandRecord[] HistoryJournal,
    ResultAnnotationDefinition[] Annotations,
    TransformationMatrixResult[] Transformations,
    ResultViewSettings ViewSettings);

/// <summary>
/// M09 advanced post-processing engine: derived fields (equation, limit, envelope, CS transform, spatial filters),
/// complex result evaluation, all seven PrePoMax derived history families + command journal replay,
/// result transformations (symmetry, linear/circular patterns), exploded-view offsets, and 3D physical annotations.
/// Source FRD/DAT payloads remain strictly immutable.
/// </summary>
public static partial class ProjectAdvancedPostProcessing
{
    public const string AllElementsKey = "All elements";
    private static readonly Regex ValidNamePattern = new(@"^[A-Za-z0-9_][A-Za-z0-9_\-\. ]{0,79}$", RegexOptions.Compiled);
    private static readonly Regex HistoryParamRegex = new(@"\b([A-Za-z_][A-Za-z0-9_\-]*)\.([A-Za-z_][A-Za-z0-9_\-]*)\.([A-Za-z0-9_\-]+)\b", RegexOptions.Compiled);

    private static readonly HashSet<string> InternalComplexFieldNames = FeResults.ComplexFieldNames
        .SelectMany(row => row.Skip(1))
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    public static readonly string[] ComplexResultTypes =
        ["Real", "Imaginary", "Magnitude", "Phase", "RealAtAngle", "Max", "Min"];

    public static readonly string[] SupportedColorMaps =
        ["CoolToWarm", "Rainbow", "Viridis", "Plasma", "Grayscale"];

    private static readonly object NCalcGate = new();

    public static readonly string[] SupportedPlotModes =
        ["ColorContours", "Deformed", "Undeformed"];

    internal static bool IsInternalComplexHelper(string fieldName)
        => InternalComplexFieldNames.Contains(fieldName);

    public static void ValidateName(string? name, string paramName = "name")
    {
        if (string.IsNullOrEmpty(name))
            throw new ArgumentException($"Argument '{paramName}' must be a non-empty name.", paramName);
        if (name != name.Trim())
            throw new ArgumentException($"Argument '{paramName}' cannot have leading or trailing whitespace.", paramName);
        if (name.IndexOfAny(['#', '/', '\\', ',', ';', '\t', '\r', '\n']) >= 0 || !ValidNamePattern.IsMatch(name))
            throw new ArgumentException($"Argument '{paramName}' contains unsupported characters or is too long.", paramName);
    }

    // =========================================================================
    // 1. HYDRATION (Complex results + Local CS/Sets + Derived Fields)
    // =========================================================================

    public static FeResults HydrateResults(ReopenedStaticProject project, PostProcessingState? state,
        out DerivedFieldStatus[] derivedFieldStatuses, out bool hasComplex)
    {
        return HydrateResults(project, state, out derivedFieldStatuses, out hasComplex, out _);
    }

    public static FeResults HydrateResults(ReopenedStaticProject project, PostProcessingState? state,
        out DerivedFieldStatus[] derivedFieldStatuses, out bool hasComplex, out CompositeLayersResult compositeLayers)
    {
        ArgumentNullException.ThrowIfNull(project);
        var effective = PostProcessingState.Normalize(state ?? project.PostProcessing);
        var results = ProjectResults.ReadRaw(project);
        AttachModelRegionsAndCoordinateSystems(results, project.Model);
        compositeLayers = AttachShellResultData(results, project.Model);

        // Prepare complex results if present in the FRD
        results.PrepareComplexResults();
        hasComplex = results.ContainsComplexResults();
        if (hasComplex)
        {
            var complexType = ParseComplexResultType(effective.Complex.Type);
            float angle = (float)effective.Complex.AngleDeg;
            if (!float.IsFinite(angle)) angle = 0f;
            results.SetComplexResultTypeAndAngle(complexType, angle);
        }

        // Apply derived fields in topological order (retaining per-item validity without crashing whole view)
        var statuses = new List<DerivedFieldStatus>(effective.DerivedFields.Length);
        var ordered = OrderDerivedFields(effective.DerivedFields);
        var statusByName = new Dictionary<string, DerivedFieldStatus>(StringComparer.OrdinalIgnoreCase);

        lock (NCalcGate)
        {
            foreach (var def in ordered)
            {
                try
                {
                    var rfo = BuildResultFieldOutput(def, results);
                    results.AddResultFieldOutput(rfo);
                    if (def.RemovedComponents is { Length: > 0 } removed)
                        results.RemoveResultFieldOutputComponents(def.Name, removed);
                    // Force eager computation on first available increment to validate & populate components
                    var comps = ForceEvaluateDerivedField(results, def.Name);
                    statusByName[def.Name] = new DerivedFieldStatus(def.Name, def.Kind, true, null, comps, def);
                }
                catch (Exception ex)
                {
                    try
                    {
                        if (results.ContainsResultFieldOutput(def.Name))
                            results.RemoveResultFieldOutputs([def.Name]);
                    }
                    catch { }
                    statusByName[def.Name] = new DerivedFieldStatus(def.Name, def.Kind, false, ex.Message, [], def);
                }
            }
        }

        foreach (var def in effective.DerivedFields)
            statuses.Add(statusByName.TryGetValue(def.Name, out var s)
                ? s : new DerivedFieldStatus(def.Name, def.Kind, false, "Unresolved derived field.", [], def));

        derivedFieldStatuses = statuses.ToArray();
        return results;
    }

    public static CompositeLayersResult ReadCompositeLayers(ReopenedStaticProject project, PostProcessingState? state = null)
    {
        if (project.Frd == null && project.BinaryResults == null)
            return new CompositeLayersResult(false, null, [], []);
        _ = HydrateResults(project, state ?? project.PostProcessing, out _, out _, out var layers);
        return layers;
    }

    private static CompositeLayersResult AttachShellResultData(FeResults results, FeModel? model)
    {
        if (model?.Mesh == null || results.Mesh == null || !model.Mesh.Elements.Values.Any(e => e is FeElement2D))
            return new CompositeLayersResult(false, null, [], []);

        ShellResultData data;
        string? warning = null;
        var createdLayerSets = new List<string>();
        var layerGroups = new List<CompositeLayerGroup>();

        lock (StaticModelMetadata.EquationLock)
        {
            if (model.Parameters.Values.Count > 0) model.UpdateNCalcParameters();
            model.GetSectionAssignments(out var elementIdSectionId, out var sections);
            var elementOrientations = model.GetElementMaterialOrientations();

            data = new ShellResultData();
            foreach (var entry in model.Materials)
            {
                if (entry.Value.GetProperty<CompositeStrength>() is not CompositeStrength strength) continue;
                try
                {
                    data.PlyStrengths[entry.Key] = new PlyStrength(
                        strength.TensileStrength1.Value,
                        strength.CompressiveStrength1.Value,
                        strength.TensileStrength2.Value,
                        strength.CompressiveStrength2.Value,
                        strength.ShearStrength12.Value,
                        strength.ShearStrength23.Value,
                        strength.TsaiWuCoefficient.Value);
                }
                catch { }
            }

            int numOfCompositeLayers = 0;
            var compositeShellElementIds = new List<int>();
            foreach (var entry in elementIdSectionId.OrderBy(pair => pair.Key))
            {
                if (entry.Value < 0) continue;
                var section = sections[entry.Value];
                if (section is not ShellSection || !model.Mesh.Elements.TryGetValue(entry.Key, out var shellElement) ||
                    !MaterialOrientationCalculator.IsShellElement(shellElement))
                    continue;

                if (section is CompositeShellSection css && css.GetSolverLayers().Count > 1)
                {
                    compositeShellElementIds.Add(entry.Key);
                    numOfCompositeLayers += css.GetSolverLayers().Count;
                }
                else if (section is CompositeShellSection single)
                {
                    if (!results.Mesh.Elements.ContainsKey(entry.Key)) continue;
                    var layer = single.GetSolverLayers()[0];
                    AddShellResultElement(model, data, entry.Key, entry.Key, single, 0, layer.MaterialName,
                        layer.Angle.Value, elementOrientations);
                }
                else if (results.Mesh.Elements.ContainsKey(entry.Key))
                {
                    AddShellResultElement(model, data, entry.Key, entry.Key, section, 0, section.MaterialName, 0,
                        elementOrientations);
                }
            }

            if (compositeShellElementIds.Count > 0)
            {
                var newIds = results.Mesh.Elements.Keys
                    .Where(id => !model.Mesh.Elements.ContainsKey(id))
                    .Order()
                    .ToList();
                if (newIds.Count < numOfCompositeLayers ||
                    newIds[^1] - newIds[newIds.Count - numOfCompositeLayers] != numOfCompositeLayers - 1)
                {
                    warning = "Composite shell results: the result elements of the layers were not found, so the outputs in material axes and the composite failure criteria cannot be computed.";
                }
                else
                {
                    int resultElementId = newIds[newIds.Count - numOfCompositeLayers];
                    var layerElementIds = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
                    var layerMetaByKey = new Dictionary<string, (string SectionName, int LayerNumber, string MaterialName, double AngleDeg, double Thickness, string SetName)>(StringComparer.OrdinalIgnoreCase);
                    bool mappingValid = true;
                    foreach (int shellElementId in compositeShellElementIds)
                    {
                        var css = (CompositeShellSection)sections[elementIdSectionId[shellElementId]];
                        var layers = css.GetSolverLayers();
                        for (int i = 0; i < layers.Count; i++)
                        {
                            if (!IsLayerOfShellElement(model.Mesh, results.Mesh, resultElementId, shellElementId, css))
                            {
                                warning = $"Composite shell results: the result element {resultElementId} does not lie on the shell element {shellElementId}, so the layers cannot be mapped.";
                                foreach (var id in data.Elements.Keys.Where(id => data.Elements[id].LayerNumber > 0).ToArray())
                                    data.Elements.Remove(id);
                                mappingValid = false;
                                break;
                            }
                            AddShellResultElement(model, data, resultElementId, shellElementId, css, i + 1,
                                layers[i].MaterialName, layers[i].Angle.Value, elementOrientations);
                            string layerSetName = css.Name + "_LAYER-" + (i + 1);
                            if (!layerElementIds.TryGetValue(layerSetName, out var list))
                            {
                                layerElementIds[layerSetName] = list = new List<int>();
                                layerMetaByKey[$"{css.Name}|{i + 1}"] = (css.Name, i + 1, layers[i].MaterialName,
                                    layers[i].Angle.Value, layers[i].Thickness.Value, layerSetName);
                            }
                            list.Add(resultElementId);
                            resultElementId++;
                        }
                        if (!mappingValid) break;
                    }

                    if (mappingValid)
                    {
                        var actualSetNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var entry in layerElementIds)
                        {
                            string name = results.Mesh.ElementSets.ContainsKey(entry.Key)
                                ? results.Mesh.ElementSets.GetNextNumberedKey(entry.Key)
                                : entry.Key;
                            results.Mesh.AddElementSet(new FeElementSet(name, entry.Value.ToArray()));
                            createdLayerSets.Add(name);
                            actualSetNames[entry.Key] = name;
                        }
                        layerGroups.AddRange(GroupCompositeLayerResultParts(model, results.Mesh, data, layerMetaByKey, actualSetNames));
                    }
                }
            }
        }

        if (data.Elements.Count > 0)
            results.ShellResultData = data;
        return new CompositeLayersResult(data.Elements.Count > 0, warning, layerGroups.ToArray(), createdLayerSets.ToArray());
    }

    private static void AddShellResultElement(FeModel model, ShellResultData data, int resultElementId, int shellElementId,
        Section section, int layerNumber, string materialName, double layerAngle,
        Dictionary<int, MaterialOrientation> elementOrientations)
    {
        if (!elementOrientations.TryGetValue(shellElementId, out var orientation))
            orientation = new MaterialOrientation(section.Name, null, RegionTypeEnum.None);
        if (orientation.CoordinateSystemName != CoordinateSystem.DefaultCoordinateSystemName &&
            !model.Mesh.CoordinateSystems.ContainsKey(orientation.CoordinateSystemName))
            return;

        double[][]? axes = orientation.GetElementAxes(model.Mesh, model.Mesh.Elements[shellElementId], layerAngle, out _);
        if (axes == null) return;
        data.Elements[resultElementId] = new ShellResultElement(
            shellElementId, section.Name, layerNumber, materialName, axes[0], axes[1], axes[2]);
    }

    private static bool IsLayerOfShellElement(FeMesh modelMesh, FeMesh resultMesh, int resultElementId, int shellElementId,
        CompositeShellSection section)
    {
        if (!resultMesh.Elements.TryGetValue(resultElementId, out var resultElement)) return false;
        double[] shellCenter = modelMesh.Elements[shellElementId].GetCG(modelMesh.Nodes, out double shellSize);
        double[] resultCenter = resultElement.GetCG(resultMesh.Nodes, out _);
        double dx = shellCenter[0] - resultCenter[0];
        double dy = shellCenter[1] - resultCenter[1];
        double dz = shellCenter[2] - resultCenter[2];
        double distance = Math.Sqrt(dx * dx + dy * dy + dz * dz);
        double thickness = section.GetTotalThickness() * (1 + 2 * Math.Abs(section.Offset.Value));
        return distance <= shellSize + thickness;
    }

    private static List<CompositeLayerGroup> GroupCompositeLayerResultParts(
        FeModel model, FeMesh resultMesh, ShellResultData data,
        Dictionary<string, (string SectionName, int LayerNumber, string MaterialName, double AngleDeg, double Thickness, string SetName)> layerMetaByKey,
        Dictionary<string, string> actualSetNames)
    {
        var modelPartNames = new Dictionary<int, string?>();
        var modelPartLayerParts = new Dictionary<string, List<(string PartName, string SectionName, int LayerNumber, int ElementCount)>>(StringComparer.Ordinal);

        foreach (BasePart part in resultMesh.Parts.Values.ToArray())
        {
            if (part is not ResultPart || part.Labels == null || part.Labels.Length == 0) continue;
            string? partLayerKey = null;
            string? modelPartName = null;
            ShellResultElement? layer = null;
            foreach (int elementId in part.Labels)
            {
                if (!data.Elements.TryGetValue(elementId, out layer) || layer.LayerNumber <= 0)
                {
                    partLayerKey = null;
                    break;
                }
                if (!modelPartNames.TryGetValue(layer.ShellElementId, out modelPartName))
                {
                    modelPartName = null;
                    if (model.Mesh.Elements.TryGetValue(layer.ShellElementId, out var shellElement))
                    {
                        var modelPart = model.Mesh.GetPartFromId(shellElement.PartId);
                        if (modelPart != null) modelPartName = modelPart.Name;
                    }
                    modelPartNames.Add(layer.ShellElementId, modelPartName);
                }
                if (modelPartName == null)
                {
                    partLayerKey = null;
                    break;
                }
                string layerKey = modelPartName + "|" + layer.SectionName + "|" + layer.LayerNumber;
                if (partLayerKey == null) partLayerKey = layerKey;
                else if (partLayerKey != layerKey)
                {
                    partLayerKey = null;
                    break;
                }
            }
            if (partLayerKey == null || modelPartName == null || layer == null) continue;
            if (!modelPartLayerParts.TryGetValue(modelPartName, out var list))
                modelPartLayerParts[modelPartName] = list = new();
            list.Add((part.Name, layer.SectionName, layer.LayerNumber, part.Labels.Length));
        }

        var groups = new List<CompositeLayerGroup>();
        foreach (var entry in modelPartLayerParts)
        {
            bool oneSection = entry.Value.Select(lp => lp.SectionName).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1;
            var layerInfos = new List<CompositeLayerPartInfo>();
            foreach (var lp in entry.Value.OrderBy(item => item.SectionName, StringComparer.Ordinal).ThenBy(item => item.LayerNumber))
            {
                string name = entry.Key + (oneSection ? "" : "_" + lp.SectionName) + "_Layer-" + lp.LayerNumber;
                if (!StringComparer.OrdinalIgnoreCase.Equals(name, lp.PartName))
                {
                    if (resultMesh.Parts.ContainsKey(name)) name = resultMesh.Parts.GetNextNumberedKey(name);
                    BasePart part = resultMesh.Parts[lp.PartName];
                    part.Name = name;
                    resultMesh.Parts.Replace(lp.PartName, name, part);
                }
                layerMetaByKey.TryGetValue($"{lp.SectionName}|{lp.LayerNumber}", out var meta);
                string setName = meta.SetName != null && actualSetNames.TryGetValue(meta.SetName, out var actual)
                    ? actual
                    : $"{lp.SectionName}_LAYER-{lp.LayerNumber}";
                layerInfos.Add(new CompositeLayerPartInfo(
                    name, lp.SectionName, lp.LayerNumber,
                    meta.MaterialName ?? "", meta.AngleDeg, meta.Thickness, lp.ElementCount, setName));
            }
            string groupName = resultMesh.Parts.ContainsKey(entry.Key) ? entry.Key + "_Layers" : entry.Key;
            groups.Add(new CompositeLayerGroup(groupName, entry.Key, layerInfos.ToArray()));
        }
        return groups;
    }

    private static void AttachModelRegionsAndCoordinateSystems(FeResults results, FeModel? model)
    {
        if (model?.Mesh == null || results.Mesh == null) return;
        foreach (var kv in model.Mesh.CoordinateSystems)
        {
            if (!results.Mesh.CoordinateSystems.ContainsKey(kv.Key))
                results.Mesh.CoordinateSystems.Add(kv.Key, kv.Value);
        }
        foreach (var kv in model.Mesh.NodeSets)
        {
            if (!results.Mesh.NodeSets.ContainsKey(kv.Key))
                results.Mesh.NodeSets.Add(kv.Key, kv.Value);
        }
        foreach (var kv in model.Mesh.ElementSets)
        {
            if (!results.Mesh.ElementSets.ContainsKey(kv.Key))
                results.Mesh.ElementSets.Add(kv.Key, kv.Value);
        }
        foreach (var kv in model.Mesh.Surfaces)
        {
            if (!results.Mesh.Surfaces.ContainsKey(kv.Key))
                results.Mesh.Surfaces.Add(kv.Key, kv.Value);
        }
    }

    private static string[] ForceEvaluateDerivedField(FeResults results, string fieldName)
    {
        var matching = results.GetAllFieldData()
            .Where(fd => string.Equals(fd.Name, fieldName, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (matching.Length == 0)
            throw new InvalidOperationException($"Derived field '{fieldName}' produced no frames.");
        string[]? comps = null;
        foreach (var fd in matching)
        {
            var field = results.GetField(fd, true);
            if (field == null)
                throw new InvalidOperationException($"Derived field '{fieldName}' failed to compute frame {fd.StepId}.{fd.StepIncrementId}.");
            comps ??= field.GetComponentNames();
        }
        return comps ?? [];
    }

    // =========================================================================
    // 2. DERIVED FIELD OUTPUTS (M09-T01)
    // =========================================================================

    public static PostProcessingState AddDerivedField(ReopenedStaticProject project, PostProcessingState state, DerivedFieldDefinition draft)
    {
        state = PostProcessingState.Normalize(state);
        var normalized = NormalizeDerivedField(draft, project, state, existingName: null);
        var next = state with { DerivedFields = [.. state.DerivedFields, normalized] };
        VerifyDerivedFieldState(project, next, normalized.Name);
        return next;
    }

    public static PostProcessingState ReplaceDerivedField(ReopenedStaticProject project, PostProcessingState state,
        string existingName, DerivedFieldDefinition replacement)
    {
        state = PostProcessingState.Normalize(state);
        int idx = FindDerivedFieldIndex(state.DerivedFields, existingName);
        if (idx < 0) throw new ArgumentException($"Derived field '{existingName}' was not found.");
        var current = state.DerivedFields[idx];
        if (!string.Equals(current.Kind, NormalizeFieldKind(replacement.Kind), StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"Cannot replace derived field '{current.Name}' of type '{current.Kind}' with type '{replacement.Kind}'. Delete and recreate instead.");

        var normalized = NormalizeDerivedField(replacement, project, state, existingName: current.Name);
        var list = state.DerivedFields.ToList();
        list[idx] = normalized;
        var next = state with { DerivedFields = list.ToArray() };
        if (!string.Equals(current.Name, normalized.Name, StringComparison.Ordinal))
            next = RewriteDerivedFieldReferences(next, current.Name, normalized.Name);
        VerifyDerivedFieldState(project, next, normalized.Name);
        return next;
    }

    public static PostProcessingState RenameDerivedField(ReopenedStaticProject project, PostProcessingState state,
        string oldName, string newName)
    {
        state = PostProcessingState.Normalize(state);
        ValidateName(newName, "newName");
        int idx = FindDerivedFieldIndex(state.DerivedFields, oldName);
        if (idx < 0) throw new ArgumentException($"Derived field '{oldName}' was not found.");
        var current = state.DerivedFields[idx];
        if (string.Equals(current.Name, newName, StringComparison.Ordinal))
            return state;

        EnsureFieldNameAvailable(project, state, newName, ignoreDerivedName: current.Name);
        var list = state.DerivedFields.ToList();
        list[idx] = current with { Name = newName };
        var next = RewriteDerivedFieldReferences(state with { DerivedFields = list.ToArray() }, current.Name, newName);
        VerifyDerivedFieldState(project, next, newName);
        return next;
    }

    public static PostProcessingState DuplicateDerivedField(ReopenedStaticProject project, PostProcessingState state,
        string sourceName, string? copyName = null)
    {
        state = PostProcessingState.Normalize(state);
        int idx = FindDerivedFieldIndex(state.DerivedFields, sourceName);
        if (idx < 0) throw new ArgumentException($"Derived field '{sourceName}' was not found.");
        var source = state.DerivedFields[idx];
        string targetName = copyName ?? GenerateUniqueFieldName(project, state, source.Name);
        ValidateName(targetName, "name");
        EnsureFieldNameAvailable(project, state, targetName, ignoreDerivedName: null);
        var copy = source with { Name = targetName };
        var next = state with { DerivedFields = [.. state.DerivedFields, copy] };
        VerifyDerivedFieldState(project, next, targetName);
        return next;
    }

    public static PostProcessingState RemoveDerivedFieldComponents(ReopenedStaticProject project, PostProcessingState state,
        string fieldName, string[] componentNames)
    {
        state = PostProcessingState.Normalize(state);
        if (componentNames == null || componentNames.Length == 0)
            throw new ArgumentException("Select at least one component to remove.");
        int idx = FindDerivedFieldIndex(state.DerivedFields, fieldName);
        if (idx < 0)
            throw new ArgumentException($"Only user-defined derived fields support component removal; '{fieldName}' is not a derived field.");

        var current = state.DerivedFields[idx];
        var results = HydrateResults(project, state, out var statuses, out _);
        var status = statuses.FirstOrDefault(s => string.Equals(s.Name, current.Name, StringComparison.OrdinalIgnoreCase));
        if (status == null || !status.Valid)
            throw new ArgumentException($"Derived field '{current.Name}' is not valid.");

        var toRemove = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string comp in componentNames)
        {
            string? match = status.Components.FirstOrDefault(c => string.Equals(c, comp, StringComparison.OrdinalIgnoreCase));
            if (match == null)
                throw new ArgumentException($"Component '{comp}' does not exist on derived field '{current.Name}'.");
            toRemove.Add(match);
        }
        if (toRemove.Count >= status.Components.Length)
            throw new ArgumentException("Cannot remove every component from a derived field; delete the field output instead.");

        var merged = (current.RemovedComponents ?? []).Concat(toRemove)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var list = state.DerivedFields.ToList();
        list[idx] = current with { RemovedComponents = merged };
        var next = state with { DerivedFields = list.ToArray() };
        VerifyDerivedFieldState(project, next, current.Name);
        return next;
    }

    public static PostProcessingState DeleteDerivedField(PostProcessingState state, string name)
    {
        state = PostProcessingState.Normalize(state);
        int idx = FindDerivedFieldIndex(state.DerivedFields, name);
        if (idx < 0) throw new ArgumentException($"Derived field '{name}' was not found.");
        string canonical = state.DerivedFields[idx].Name;

        // Guard dependents in other derived fields & derived histories
        var dependents = new List<string>();
        foreach (var df in state.DerivedFields)
        {
            if (string.Equals(df.Name, canonical, StringComparison.OrdinalIgnoreCase)) continue;
            if (GetDerivedFieldParents(df).Any(p => string.Equals(p, canonical, StringComparison.OrdinalIgnoreCase)))
                dependents.Add($"Derived field '{df.Name}'");
        }
        foreach (var dh in state.DerivedHistories)
        {
            if (!string.IsNullOrWhiteSpace(dh.FieldName) &&
                string.Equals(dh.FieldName, canonical, StringComparison.OrdinalIgnoreCase))
                dependents.Add($"Derived history '{dh.Name}'");
        }
        if (dependents.Count > 0)
            throw new ArgumentException($"Cannot delete derived field '{canonical}' because it is referenced by: {string.Join(", ", dependents)}.");

        var list = state.DerivedFields.ToList();
        list.RemoveAt(idx);
        return state with { DerivedFields = list.ToArray() };
    }

    public static byte[] ExportFieldToCsv(ReopenedStaticProject project, PostProcessingState? state,
        string fieldName, int stepId, int incrementId, string delimiter = ",")
    {
        if (delimiter is not ("," or ";" or "\t"))
            throw new ArgumentException("Delimiter must be comma, semicolon, or tab.");
        var results = HydrateResults(project, state, out _, out _);
        var fieldData = results.GetAllFieldData().FirstOrDefault(fd =>
            string.Equals(fd.Name, fieldName, StringComparison.OrdinalIgnoreCase) &&
            fd.StepId == stepId && fd.StepIncrementId == incrementId);
        if (fieldData == null)
            throw new ArgumentException($"Field '{fieldName}' was not found at step {stepId}, increment {incrementId}.");
        var field = results.GetField(fieldData, true)
            ?? throw new InvalidDataException($"Field '{fieldName}' could not be evaluated.");
        string[] components = field.GetComponentNames();
        if (components.Length == 0)
            throw new InvalidDataException($"Field '{fieldName}' contains no components.");

        int[] nodeIds = results.Mesh.Nodes.Keys.Order().ToArray();
        var compArrays = components.Select(c => results.GetValues(
            results.GetFieldData(fieldData.Name, c, stepId, incrementId, true), nodeIds)).ToArray();

        var sb = new StringBuilder();
        var inv = CultureInfo.InvariantCulture;
        sb.Append(string.Join(delimiter, new[] { "NodeId", "X", "Y", "Z" }
            .Concat(components.Select(c =>
            {
                string unit = results.GetFieldUnitAbbreviation(results.GetFieldData(fieldData.Name, c, stepId, incrementId, true));
                return string.IsNullOrEmpty(unit) ? c : $"{c} [{unit}]";
            }))));
        sb.Append('\n');
        for (int i = 0; i < nodeIds.Length; i++)
        {
            var n = results.Mesh.Nodes[nodeIds[i]];
            sb.Append(nodeIds[i].ToString(inv));
            sb.Append(delimiter); sb.Append(n.X.ToString("G9", inv));
            sb.Append(delimiter); sb.Append(n.Y.ToString("G9", inv));
            sb.Append(delimiter); sb.Append(n.Z.ToString("G9", inv));
            for (int c = 0; c < components.Length; c++)
            {
                sb.Append(delimiter);
                float v = compArrays[c] != null && i < compArrays[c]!.Length ? compArrays[c]![i] : float.NaN;
                sb.Append(float.IsNaN(v) ? "NaN" : v.ToString("G9", inv));
            }
            sb.Append('\n');
        }
        return new UTF8Encoding(false).GetBytes(sb.ToString());
    }

    private static string NormalizeFieldKind(string? kind) => (kind ?? "").Trim().ToLowerInvariant() switch
    {
        "equation" => "equation",
        "limit" => "limit",
        "envelope" => "envelope",
        "coordinate_system_transform" or "cstransform" or "transform" => "coordinate_system_transform",
        "material_axes" or "materialaxes" or "ply_stresses" => "material_axes",
        "shell_plane_stress" or "shellplanestress" or "plane_stress" => "shell_plane_stress",
        "composite_failure" or "compositefailure" or "failure" => "composite_failure",
        _ => throw new ArgumentException($"Unsupported derived field kind '{kind}'. Expected equation, limit, envelope, coordinate_system_transform, material_axes, shell_plane_stress, or composite_failure.")
    };

    private static FieldFilterDefinition? NormalizeFieldFilter(FieldFilterDefinition? f, string paramName)
    {
        if (f == null || string.IsNullOrWhiteSpace(f.Type) || string.Equals(f.Type, "None", StringComparison.OrdinalIgnoreCase))
            return null;
        string type = f.Type.Trim().ToLowerInvariant() switch
        {
            "median" => "Median",
            "average" => "Average",
            "smooth" => "Smooth",
            _ => throw new ArgumentException($"Invalid {paramName} type '{f.Type}'. Expected None, Median, Average, or Smooth.")
        };
        string source = (f.Source ?? "AllNodes").Trim().ToLowerInvariant() switch
        {
            "allnodes" => "AllNodes",
            "surfacenodes" => "SurfaceNodes",
            _ => throw new ArgumentException($"Invalid {paramName} source '{f.Source}'. Expected AllNodes or SurfaceNodes.")
        };
        if (f.NumberOfLayers < 1 || f.NumberOfLayers > 20)
            throw new ArgumentException($"Argument '{paramName}.numberOfLayers' must be between 1 and 20.");
        if (f.NumberOfIterations < 1 || f.NumberOfIterations > 50)
            throw new ArgumentException($"Argument '{paramName}.numberOfIterations' must be between 1 and 50.");
        return new FieldFilterDefinition(type, source, f.NumberOfLayers, f.NumberOfIterations);
    }

    private static DerivedFieldDefinition NormalizeDerivedField(DerivedFieldDefinition draft,
        ReopenedStaticProject project, PostProcessingState state, string? existingName)
    {
        ValidateName(draft.Name, "name");
        string kind = NormalizeFieldKind(draft.Kind);
        EnsureFieldNameAvailable(project, state, draft.Name, ignoreDerivedName: existingName);
        var f1 = NormalizeFieldFilter(draft.Filter1, "filter1");
        var f2 = NormalizeFieldFilter(draft.Filter2, "filter2");

        var results = HydrateResults(project, state, out _, out _);
        var allFields = results.GetAllFieldData().Select(fd => fd.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        string CanonicalField(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) throw new ArgumentException("A source field name is required.");
            return allFields.FirstOrDefault(n => string.Equals(n, raw.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException($"Source field '{raw}' does not exist in the current result.");
        }

        string CanonicalComponent(string fieldName, string? rawComp)
        {
            if (string.IsNullOrWhiteSpace(rawComp)) throw new ArgumentException("A source component name is required.");
            var comps = results.GetFieldComponentNames(fieldName) ?? [];
            return comps.FirstOrDefault(c => string.Equals(c, rawComp.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException($"Component '{rawComp}' does not exist on field '{fieldName}'.");
        }

        switch (kind)
        {
            case "equation":
            {
                string eq = (draft.Equation ?? "").Trim();
                if (string.IsNullOrWhiteSpace(eq))
                    throw new ArgumentException("Derived field equation cannot be empty.");
                if (!eq.StartsWith('=')) eq = "=" + eq;
                string unit = string.IsNullOrWhiteSpace(draft.Unit) ? "/" : draft.Unit.Trim();
                return new DerivedFieldDefinition(draft.Name, "equation", Equation: eq, Unit: unit, Filter1: f1, Filter2: f2,
                    RemovedComponents: draft.RemovedComponents);
            }
            case "limit":
            {
                string sf = CanonicalField(draft.FieldName);
                string sc = CanonicalComponent(sf, draft.ComponentName);
                string basedOn = (draft.BasedOn ?? "AllElements").Trim().ToLowerInvariant() switch
                {
                    "allelements" => "AllElements",
                    "parts" => "Parts",
                    "elementsets" => "ElementSets",
                    _ => throw new ArgumentException($"Invalid basedOn '{draft.BasedOn}'. Expected AllElements, Parts, or ElementSets.")
                };
                if (draft.ItemLimits == null || draft.ItemLimits.Count == 0)
                    throw new ArgumentException("Provide at least one item limit value.");
                var canonicalLimits = new Dictionary<string, double>(StringComparer.Ordinal);
                var seenCi = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var kv in draft.ItemLimits)
                {
                    if (!double.IsFinite(kv.Value) || kv.Value <= 0)
                        throw new ArgumentException($"Item limit for '{kv.Key}' must be a positive finite number.");
                    string key;
                    if (basedOn == "AllElements")
                    {
                        if (!string.Equals(kv.Key.Trim(), AllElementsKey, StringComparison.OrdinalIgnoreCase))
                            throw new ArgumentException($"AllElements limit expects the key '{AllElementsKey}'.");
                        key = AllElementsKey;
                    }
                    else if (basedOn == "Parts")
                    {
                        key = results.Mesh.Parts.Keys.FirstOrDefault(p => string.Equals(p, kv.Key.Trim(), StringComparison.OrdinalIgnoreCase))
                            ?? throw new ArgumentException($"Part '{kv.Key}' does not exist in the result mesh.");
                    }
                    else
                    {
                        key = string.Equals(kv.Key.Trim(), AllElementsKey, StringComparison.OrdinalIgnoreCase)
                            ? AllElementsKey
                            : results.Mesh.ElementSets.Keys.FirstOrDefault(es => string.Equals(es, kv.Key.Trim(), StringComparison.OrdinalIgnoreCase))
                                ?? throw new ArgumentException($"Element set '{kv.Key}' does not exist in the model.");
                    }
                    if (!seenCi.Add(key))
                        throw new ArgumentException($"Duplicate 'item_limits' entry for '{key}'.");
                    canonicalLimits[key] = kv.Value;
                }
                return new DerivedFieldDefinition(draft.Name, "limit", FieldName: sf, ComponentName: sc,
                    BasedOn: basedOn, ItemLimits: canonicalLimits, Filter1: f1, Filter2: f2,
                    RemovedComponents: draft.RemovedComponents);
            }
            case "envelope":
            {
                string sf = CanonicalField(draft.FieldName);
                string sc = CanonicalComponent(sf, draft.ComponentName);
                return new DerivedFieldDefinition(draft.Name, "envelope", FieldName: sf, ComponentName: sc,
                    Filter1: f1, Filter2: f2, RemovedComponents: draft.RemovedComponents);
            }
            case "coordinate_system_transform":
            {
                string sf = CanonicalField(draft.FieldName);
                if (string.IsNullOrWhiteSpace(draft.CoordinateSystemName))
                    throw new ArgumentException("Select a local coordinate system for field transformation.");
                string cs = results.Mesh.CoordinateSystems.Keys.FirstOrDefault(
                    k => string.Equals(k, draft.CoordinateSystemName.Trim(), StringComparison.OrdinalIgnoreCase))
                    ?? throw new ArgumentException($"Coordinate system '{draft.CoordinateSystemName}' does not exist in the model.");
                // Verify vector or tensor data type
                var sampleFd = results.GetAllFieldData().First(fd => string.Equals(fd.Name, sf, StringComparison.OrdinalIgnoreCase));
                var sampleField = results.GetField(sampleFd, true);
                if (sampleField.DataType is not (DataTypeEnum.Vector or DataTypeEnum.Tensor))
                    throw new ArgumentException($"Coordinate system transform requires a Vector or Tensor field; '{sf}' is {sampleField.DataType}.");
                return new DerivedFieldDefinition(draft.Name, "coordinate_system_transform", FieldName: sf,
                    CoordinateSystemName: cs, Filter1: f1, Filter2: f2, RemovedComponents: draft.RemovedComponents);
            }
            case "material_axes":
            {
                if (!results.HasShellResultData())
                    throw new ArgumentException("Material-axes output requires shell or composite shell result data.");
                if (string.IsNullOrWhiteSpace(draft.FieldName))
                    throw new ArgumentException("Argument 'field_name' is required for material-axes output.");
                string sf = CanonicalField(draft.FieldName);
                var sampleFd = results.GetAllFieldData().First(fd => string.Equals(fd.Name, sf, StringComparison.OrdinalIgnoreCase));
                var sampleField = results.GetField(sampleFd, true);
                if (sampleField.DataType != DataTypeEnum.Tensor)
                    throw new ArgumentException($"Argument 'field_name' must reference a Tensor field; '{sf}' is {sampleField.DataType}.");
                return new DerivedFieldDefinition(draft.Name, "material_axes", FieldName: sf,
                    Filter1: f1, Filter2: f2, RemovedComponents: draft.RemovedComponents);
            }
            case "shell_plane_stress":
            {
                if (!results.HasShellResultData())
                    throw new ArgumentException("Shell plane-stress output requires shell or composite shell result data.");
                if (string.IsNullOrWhiteSpace(draft.FieldName))
                    throw new ArgumentException("Argument 'field_name' is required for shell plane-stress output.");
                string sf = CanonicalField(draft.FieldName);
                bool isMaterialAxes = state.DerivedFields.Any(df =>
                    string.Equals(df.Name, sf, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(df.Kind, "material_axes", StringComparison.OrdinalIgnoreCase));
                if (isMaterialAxes)
                    throw new ArgumentException($"Argument 'field_name' must reference a global Tensor stress field, not material-axes field '{sf}'.");
                var sampleFd = results.GetAllFieldData().First(fd => string.Equals(fd.Name, sf, StringComparison.OrdinalIgnoreCase));
                var sampleField = results.GetField(sampleFd, true);
                if (sampleField.DataType != DataTypeEnum.Tensor)
                    throw new ArgumentException($"Argument 'field_name' must reference a Tensor field; '{sf}' is {sampleField.DataType}.");
                return new DerivedFieldDefinition(draft.Name, "shell_plane_stress", FieldName: sf,
                    Filter1: f1, Filter2: f2, RemovedComponents: draft.RemovedComponents);
            }
            case "composite_failure":
            {
                if (!results.HasShellResultData())
                    throw new ArgumentException("Composite failure output requires shell or composite shell result data.");
                if (string.IsNullOrWhiteSpace(draft.FieldName))
                    throw new ArgumentException("Argument 'field_name' is required for composite failure output.");
                string sf = CanonicalField(draft.FieldName);
                bool isMaterialAxes = state.DerivedFields.Any(df =>
                    string.Equals(df.Name, sf, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(df.Kind, "material_axes", StringComparison.OrdinalIgnoreCase));
                if (isMaterialAxes)
                    throw new ArgumentException($"Argument 'field_name' must reference a global Tensor stress field, not material-axes field '{sf}'.");
                var sampleFd = results.GetAllFieldData().First(fd => string.Equals(fd.Name, sf, StringComparison.OrdinalIgnoreCase));
                var sampleField = results.GetField(sampleFd, true);
                if (sampleField.DataType != DataTypeEnum.Tensor)
                    throw new ArgumentException($"Argument 'field_name' must reference a Tensor field; '{sf}' is {sampleField.DataType}.");
                if (string.IsNullOrWhiteSpace(draft.Criterion) ||
                    !Enum.TryParse<CompositeFailureCriterionEnum>(draft.Criterion.Trim(), ignoreCase: true, out var criterion) ||
                    !Enum.IsDefined(criterion))
                    throw new ArgumentException($"Invalid argument 'criterion' '{draft.Criterion}'. Expected MaxStress, TsaiHill, TsaiWu, or Hashin.");
                return new DerivedFieldDefinition(draft.Name, "composite_failure", FieldName: sf,
                    Criterion: criterion.ToString(), Filter1: f1, Filter2: f2, RemovedComponents: draft.RemovedComponents);
            }
            default:
                throw new ArgumentException($"Unsupported derived field kind '{kind}'.");
        }
    }

    private static void EnsureFieldNameAvailable(ReopenedStaticProject project, PostProcessingState state,
        string name, string? ignoreDerivedName)
    {
        if (state.DerivedFields.Any(d =>
            !string.Equals(d.Name, ignoreDerivedName, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException($"A derived field named '{name}' already exists.");

        if (project.Frd != null || project.BinaryResults != null)
        {
            var raw = ProjectResults.ReadRaw(project);
            if (raw.GetAllFieldData().Any(fd => string.Equals(fd.Name, name, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException($"Field name '{name}' collides with a source result field.");
        }
    }

    private static string GenerateUniqueFieldName(ReopenedStaticProject project, PostProcessingState state, string baseName)
    {
        for (int i = 1; i <= 999; i++)
        {
            string candidate = $"{baseName}-{i}";
            try { EnsureFieldNameAvailable(project, state, candidate, null); return candidate; }
            catch { }
        }
        throw new InvalidOperationException("Unable to allocate a unique copy name.");
    }

    private static void VerifyDerivedFieldState(ReopenedStaticProject project, PostProcessingState state, string focusName)
    {
        DetectDerivedFieldCycles(state.DerivedFields);
        _ = HydrateResults(project, state, out var statuses, out _);
        var focused = statuses.FirstOrDefault(s => string.Equals(s.Name, focusName, StringComparison.OrdinalIgnoreCase));
        if (focused == null || !focused.Valid)
            throw new ArgumentException(focused?.Error ?? $"Derived field '{focusName}' failed validation.");
    }

    private static ResultFieldOutput BuildResultFieldOutput(DerivedFieldDefinition def, FeResults results)
    {
        ResultFieldOutput rfo;
        switch (NormalizeFieldKind(def.Kind))
        {
            case "equation":
            {
                string eq = def.Equation ?? "";
                string? err = results.CheckResultFieldOutputEquation(eq, out var parents, out _);
                if (!string.IsNullOrEmpty(err))
                    throw new ArgumentException($"Invalid field equation: {err}");
                var eqOut = new ResultFieldOutputEquation(def.Name, eq)
                {
                    Unit = string.IsNullOrWhiteSpace(def.Unit) ? "/" : def.Unit
                };
                eqOut.SetParentNames(parents.ToArray());
                rfo = eqOut;
                break;
            }
            case "limit":
            {
                var limitOut = new ResultFieldOutputLimit(def.Name, def.FieldName!, def.ComponentName!)
                {
                    LimitPlotBasedOn = def.BasedOn switch
                    {
                        "Parts" => LimitPlotBasedOnEnum.Parts,
                        "ElementSets" => LimitPlotBasedOnEnum.ElementSets,
                        _ => LimitPlotBasedOnEnum.AllElements
                    }
                };
                foreach (var kv in def.ItemLimits ?? [])
                    limitOut.ItemNameLimit.Add(kv.Key, kv.Value);
                rfo = limitOut;
                break;
            }
            case "envelope":
                rfo = new ResultFieldOutputEnvelope(def.Name, def.FieldName!, def.ComponentName!);
                break;
            case "coordinate_system_transform":
                rfo = new ResultFieldOutputCoordinateSystemTransform(def.Name, def.FieldName!, def.CoordinateSystemName!);
                break;
            case "material_axes":
                rfo = new ResultFieldOutputMaterialAxes(def.Name, def.FieldName!);
                break;
            case "shell_plane_stress":
                rfo = new ResultFieldOutputShellPlaneStress(def.Name, def.FieldName!);
                break;
            case "composite_failure":
            {
                if (!Enum.TryParse<CompositeFailureCriterionEnum>(def.Criterion, ignoreCase: true, out var criterion) ||
                    !Enum.IsDefined(criterion))
                    throw new ArgumentException($"Invalid composite failure criterion '{def.Criterion}'.");
                rfo = new ResultFieldOutputCompositeFailure(def.Name, def.FieldName!, criterion);
                break;
            }
            default:
                throw new ArgumentException($"Unsupported derived field kind '{def.Kind}'.");
        }
        if (def.Filter1 != null) rfo.Filter1 = ToFieldResultFilter(def.Filter1);
        if (def.Filter2 != null) rfo.Filter2 = ToFieldResultFilter(def.Filter2);
        return rfo;
    }

    private static FieldResultFilter ToFieldResultFilter(FieldFilterDefinition def) => new()
    {
        Type = def.Type switch
        {
            "Median" => FieldResultFilterTypeEnum.Median,
            "Average" => FieldResultFilterTypeEnum.Average,
            "Smooth" => FieldResultFilterTypeEnum.Smooth,
            _ => FieldResultFilterTypeEnum.None
        },
        SourceType = string.Equals(def.Source, "SurfaceNodes", StringComparison.OrdinalIgnoreCase)
            ? FieldResultFilterSourceTypeEnum.SurfaceNodes : FieldResultFilterSourceTypeEnum.AllNodes,
        NumberOfNeighbouringLayers = Math.Max(1, def.NumberOfLayers),
        NumberOfIterations = Math.Max(1, def.NumberOfIterations),
    };

    private static string[] GetDerivedFieldParents(DerivedFieldDefinition def)
    {
        if (string.Equals(def.Kind, "equation", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(def.Equation))
        {
            var matches = Regex.Matches(def.Equation, @"\b([A-Za-z_][A-Za-z0-9_\-]*)\.[A-Za-z0-9_\-]+\b");
            return matches.Select(m => m.Groups[1].Value).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }
        return string.IsNullOrWhiteSpace(def.FieldName) ? [] : [def.FieldName];
    }

    private static void DetectDerivedFieldCycles(DerivedFieldDefinition[] defs)
    {
        var map = defs.ToDictionary(d => d.Name, StringComparer.OrdinalIgnoreCase);
        var state = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        void Visit(string name)
        {
            if (state.TryGetValue(name, out int st))
            {
                if (st == 1) throw new ArgumentException($"Cyclic derived field dependency detected involving '{name}'.");
                return;
            }
            state[name] = 1;
            if (map.TryGetValue(name, out var def))
                foreach (string parent in GetDerivedFieldParents(def))
                    if (map.ContainsKey(parent)) Visit(parent);
            state[name] = 2;
        }
        foreach (var def in defs) Visit(def.Name);
    }

    private static DerivedFieldDefinition[] OrderDerivedFields(DerivedFieldDefinition[] defs)
    {
        var map = defs.ToDictionary(d => d.Name, StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ordered = new List<DerivedFieldDefinition>(defs.Length);
        void Visit(string name)
        {
            if (!visited.Add(name)) return;
            if (!map.TryGetValue(name, out var def)) return;
            foreach (string parent in GetDerivedFieldParents(def))
                if (map.ContainsKey(parent)) Visit(parent);
            ordered.Add(def);
        }
        foreach (var def in defs) Visit(def.Name);
        return ordered.ToArray();
    }

    private static PostProcessingState RewriteDerivedFieldReferences(PostProcessingState state, string oldName, string newName)
    {
        var fieldPattern = new Regex($@"\b{Regex.Escape(oldName)}\.", RegexOptions.IgnoreCase);
        var nextFields = state.DerivedFields.Select(df =>
        {
            var updated = df;
            if (string.Equals(df.FieldName, oldName, StringComparison.OrdinalIgnoreCase))
                updated = updated with { FieldName = newName };
            if (!string.IsNullOrWhiteSpace(df.Equation))
                updated = updated with { Equation = fieldPattern.Replace(df.Equation, newName + ".") };
            return updated;
        }).ToArray();
        var nextHistories = state.DerivedHistories.Select(dh =>
            string.Equals(dh.FieldName, oldName, StringComparison.OrdinalIgnoreCase)
                ? dh with { FieldName = newName } : dh).ToArray();
        return state with { DerivedFields = nextFields, DerivedHistories = nextHistories };
    }

    private static int FindDerivedFieldIndex(DerivedFieldDefinition[] list, string name)
        => Array.FindIndex(list, d => string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase));

    // =========================================================================
    // 3. COMPLEX RESULTS (M09-T01)
    // =========================================================================

    public static ComplexResultTypeEnum ParseComplexResultType(string? raw) => (raw ?? "Real").Trim().ToLowerInvariant() switch
    {
        "real" => ComplexResultTypeEnum.Real,
        "imaginary" => ComplexResultTypeEnum.Imaginary,
        "magnitude" => ComplexResultTypeEnum.Magnitude,
        "phase" => ComplexResultTypeEnum.Phase,
        "realatangle" => ComplexResultTypeEnum.RealAtAngle,
        "max" => ComplexResultTypeEnum.Max,
        "min" => ComplexResultTypeEnum.Min,
        "angleatmax" => ComplexResultTypeEnum.AngleAtMax,
        "angleatmin" => ComplexResultTypeEnum.AngleAtMin,
        _ => throw new ArgumentException($"Unsupported complex result type '{raw}'. Expected Real, Imaginary, Magnitude, Phase, RealAtAngle, Max, or Min.")
    };

    public static PostProcessingState SetComplexSettings(PostProcessingState state, string type, double angleDeg)
    {
        state = PostProcessingState.Normalize(state);
        var parsed = ParseComplexResultType(type);
        if (!double.IsFinite(angleDeg) || Math.Abs(angleDeg) > 36000)
            throw new ArgumentException("Complex phase angle must be a finite number in degrees.");
        double normalizedAngle = ((angleDeg % 360.0) + 360.0) % 360.0;
        return state with { Complex = new ComplexViewSettings(parsed.ToString(), normalizedAngle) };
    }

    // =========================================================================
    // 4. DERIVED HISTORIES & COMMAND JOURNAL (M09-T02)
    // =========================================================================

    public static HistoryResults BuildCombinedHistories(ReopenedStaticProject project, FeResults? hydratedResults,
        PostProcessingState? state, out string[] diagnostics, out DerivedHistoryStatus[] derivedStatuses,
        out Dictionary<string, (string XLabel, string XUnit)> xAxisMeta)
    {
        var effective = PostProcessingState.Normalize(state ?? project.PostProcessing);
        var combined = new HistoryResults("History");
        diagnostics = [];
        xAxisMeta = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);

        if (project.Dat is { Length: > 0 } dat)
        {
            string dir = Path.Combine(Path.GetTempPath(), "prepomax-hist-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string datPath = Path.Combine(dir, "results.dat");
                File.WriteAllBytes(datPath, dat);
                var rawHist = DatFileReader.Read(datPath, out diagnostics);
                if (rawHist != null)
                {
                    foreach (var kv in rawHist.Sets)
                        combined.Sets.Add(kv.Key, kv.Value);
                }
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        if (hydratedResults == null && (project.Frd != null || project.BinaryResults != null))
            hydratedResults = HydrateResults(project, effective, out _, out _);

        var statusByName = new Dictionary<string, DerivedHistoryStatus>(StringComparer.OrdinalIgnoreCase);
        var ordered = OrderDerivedHistories(effective.DerivedHistories);
        foreach (var def in ordered)
        {
            try
            {
                var set = EvaluateDerivedHistory(def, project, hydratedResults, combined, effective, out string xLabel, out string xUnit);
                if (combined.Sets.ContainsKey(set.Name)) combined.Sets.Remove(set.Name);
                combined.Sets.Add(set.Name, set);
                xAxisMeta[set.Name] = (xLabel, xUnit);

                var firstComp = set.Fields.Values.FirstOrDefault()?.Components.Values.FirstOrDefault();
                int samples = firstComp?.Entries.Values.Sum(e => e.Values.Count) ?? 0;
                string yUnit = firstComp?.Unit ?? "/";
                statusByName[def.Name] = new DerivedHistoryStatus(def.Name, def.Kind, true, null, xLabel, xUnit, yUnit, samples, def);
            }
            catch (Exception ex)
            {
                statusByName[def.Name] = new DerivedHistoryStatus(def.Name, def.Kind, false, ex.Message, "Time", "s", "/", 0, def);
            }
        }

        derivedStatuses = effective.DerivedHistories.Select(def =>
            statusByName.TryGetValue(def.Name, out var s)
                ? s : new DerivedHistoryStatus(def.Name, def.Kind, false, "Unresolved derived history.", "Time", "s", "/", 0, def))
            .ToArray();
        return combined;
    }

    public static PostProcessingState AddDerivedHistory(ReopenedStaticProject project, PostProcessingState state,
        DerivedHistoryDefinition draft, string? resultSetName = null, bool recordJournal = true)
    {
        state = PostProcessingState.Normalize(state);
        var normalized = NormalizeDerivedHistory(draft, project, state, existingName: null);
        var next = state with { DerivedHistories = [.. state.DerivedHistories, normalized] };
        VerifyDerivedHistoryState(project, next, normalized.Name);
        if (recordJournal)
            next = AppendJournal(next, "add", normalized.Name, null, normalized, resultSetName);
        return next;
    }

    public static PostProcessingState ReplaceDerivedHistory(ReopenedStaticProject project, PostProcessingState state,
        string existingName, DerivedHistoryDefinition replacement, string? resultSetName = null, bool recordJournal = true)
    {
        state = PostProcessingState.Normalize(state);
        int idx = FindDerivedHistoryIndex(state.DerivedHistories, existingName);
        if (idx < 0) throw new ArgumentException($"Derived history '{existingName}' was not found.");
        var current = state.DerivedHistories[idx];
        if (!string.Equals(current.Kind, NormalizeHistoryKind(replacement.Kind), StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"Cannot replace derived history '{current.Name}' of type '{current.Kind}' with '{replacement.Kind}'.");

        var normalized = NormalizeDerivedHistory(replacement, project, state, existingName: current.Name);
        var list = state.DerivedHistories.ToList();
        list[idx] = normalized;
        var next = state with { DerivedHistories = list.ToArray() };
        if (!string.Equals(current.Name, normalized.Name, StringComparison.Ordinal))
            next = RewriteDerivedHistoryReferences(next, current.Name, normalized.Name);
        VerifyDerivedHistoryState(project, next, normalized.Name);
        if (recordJournal)
            next = AppendJournal(next, "replace", current.Name, normalized.Name, normalized, resultSetName);
        return next;
    }

    public static PostProcessingState RenameDerivedHistory(ReopenedStaticProject project, PostProcessingState state,
        string oldName, string newName, string? resultSetName = null, bool recordJournal = true)
    {
        state = PostProcessingState.Normalize(state);
        ValidateName(newName, "newName");
        int idx = FindDerivedHistoryIndex(state.DerivedHistories, oldName);
        if (idx < 0) throw new ArgumentException($"Derived history '{oldName}' was not found.");
        var current = state.DerivedHistories[idx];
        if (string.Equals(current.Name, newName, StringComparison.Ordinal)) return state;
        EnsureHistoryNameAvailable(project, state, newName, ignoreName: current.Name);
        var list = state.DerivedHistories.ToList();
        list[idx] = current with { Name = newName };
        var next = RewriteDerivedHistoryReferences(state with { DerivedHistories = list.ToArray() }, current.Name, newName);
        VerifyDerivedHistoryState(project, next, newName);
        if (recordJournal)
            next = AppendJournal(next, "rename", current.Name, newName, null, resultSetName);
        return next;
    }

    public static PostProcessingState DuplicateDerivedHistory(ReopenedStaticProject project, PostProcessingState state,
        string sourceName, string? copyName = null, string? resultSetName = null, bool recordJournal = true)
    {
        state = PostProcessingState.Normalize(state);
        int idx = FindDerivedHistoryIndex(state.DerivedHistories, sourceName);
        if (idx < 0) throw new ArgumentException($"Derived history '{sourceName}' was not found.");
        var source = state.DerivedHistories[idx];
        string targetName = copyName ?? GenerateUniqueHistoryName(project, state, source.Name);
        ValidateName(targetName, "name");
        EnsureHistoryNameAvailable(project, state, targetName, ignoreName: null);
        var copy = source with { Name = targetName };
        var next = state with { DerivedHistories = [.. state.DerivedHistories, copy] };
        VerifyDerivedHistoryState(project, next, targetName);
        if (recordJournal)
            next = AppendJournal(next, "duplicate", source.Name, targetName, null, resultSetName);
        return next;
    }

    public static PostProcessingState DeleteDerivedHistory(PostProcessingState state, string name,
        string? resultSetName = null, bool recordJournal = true)
    {
        state = PostProcessingState.Normalize(state);
        int idx = FindDerivedHistoryIndex(state.DerivedHistories, name);
        if (idx < 0) throw new ArgumentException($"Derived history '{name}' was not found.");
        string canonical = state.DerivedHistories[idx].Name;

        var dependents = state.DerivedHistories
            .Where(dh => !string.Equals(dh.Name, canonical, StringComparison.OrdinalIgnoreCase) &&
                         GetDerivedHistoryParents(dh).Any(p => string.Equals(p, canonical, StringComparison.OrdinalIgnoreCase)))
            .Select(dh => dh.Name).ToArray();
        if (dependents.Length > 0)
            throw new ArgumentException($"Cannot delete derived history '{canonical}' because it is referenced by: {string.Join(", ", dependents)}.");

        var list = state.DerivedHistories.ToList();
        list.RemoveAt(idx);
        var next = state with { DerivedHistories = list.ToArray() };
        if (recordJournal)
            next = AppendJournal(next, "remove", canonical, null, null, resultSetName);
        return next;
    }

    public static (PostProcessingState State, HistoryJournalReplayReport Report) ReplayHistoryJournal(
        ReopenedStaticProject project, PostProcessingState state, HistoryCommandRecord[]? externalJournal = null,
        string? resultSetName = null)
    {
        state = PostProcessingState.Normalize(state);
        var journal = externalJournal ?? state.HistoryJournal;
        if (journal.Length == 0)
            throw new ArgumentException("History command journal is empty; nothing to replay.");

        // Replay cleanly from an empty derived-history list onto the current result set (atomic: throws without mutating on failure)
        var working = state with { DerivedHistories = [] };
        int replayed = 0;
        foreach (var cmd in journal)
        {
            switch (cmd.Operation.ToLowerInvariant())
            {
                case "add":
                    if (cmd.Definition == null) throw new InvalidDataException($"Journal command {cmd.CommandId} is missing its definition.");
                    working = AddDerivedHistory(project, working, cmd.Definition, resultSetName, recordJournal: false);
                    break;
                case "replace":
                    if (cmd.Definition == null) throw new InvalidDataException($"Journal command {cmd.CommandId} is missing its replacement definition.");
                    working = ReplaceDerivedHistory(project, working, cmd.TargetName, cmd.Definition, resultSetName, recordJournal: false);
                    break;
                case "rename":
                    working = RenameDerivedHistory(project, working, cmd.TargetName, cmd.NewName ?? "", resultSetName, recordJournal: false);
                    break;
                case "duplicate":
                    working = DuplicateDerivedHistory(project, working, cmd.TargetName, cmd.NewName, resultSetName, recordJournal: false);
                    break;
                case "remove":
                    working = DeleteDerivedHistory(working, cmd.TargetName, resultSetName, recordJournal: false);
                    break;
                default:
                    throw new InvalidDataException($"Unsupported journal operation '{cmd.Operation}'.");
            }
            replayed++;
        }

        var finalState = working with { HistoryJournal = journal.ToArray() };
        var report = new HistoryJournalReplayReport(replayed, finalState.DerivedHistories.Length,
            finalState.DerivedHistories.Select(d => d.Name).ToArray());
        return (finalState, report);
    }

    private static PostProcessingState AppendJournal(PostProcessingState state, string op, string targetName,
        string? newName, DerivedHistoryDefinition? def, string? resultSetName)
    {
        var rec = new HistoryCommandRecord(Guid.NewGuid(), op, targetName, newName, def, resultSetName, DateTimeOffset.UtcNow);
        var journal = state.HistoryJournal.Concat([rec]).TakeLast(500).ToArray();
        return state with { HistoryJournal = journal };
    }

    private static string NormalizeHistoryKind(string? kind) => (kind ?? "").Trim().ToLowerInvariant() switch
    {
        "from_field" or "fromfield" => "from_field",
        "from_equation" or "equation" => "from_equation",
        "from_integration" or "integration" => "from_integration",
        "from_merged_histories" or "merged" => "from_merged_histories",
        "from_extracted_entry" or "extracted" => "from_extracted_entry",
        "xy" => "xy",
        "from_table" or "table" => "from_table",
        _ => throw new ArgumentException($"Unsupported derived history kind '{kind}'.")
    };

    private static HistoryFilterDefinition? NormalizeHistoryFilter(HistoryFilterDefinition? f, string paramName)
    {
        if (f == null || string.IsNullOrWhiteSpace(f.Type) || string.Equals(f.Type, "None", StringComparison.OrdinalIgnoreCase))
            return null;
        string type = f.Type.Trim().ToLowerInvariant() switch
        {
            "minimum" => "Minimum",
            "maximum" => "Maximum",
            "sum" => "Sum",
            "average" => "Average",
            _ => throw new ArgumentException($"Invalid {paramName} type '{f.Type}'. Expected None, Minimum, Maximum, Sum, or Average.")
        };
        string rawOpt = (f.Option ?? "").Trim();
        string opt;
        if (type is "Minimum" or "Maximum")
        {
            if (string.IsNullOrEmpty(rawOpt)) opt = HistoryResultFilter.Column;
            else if (string.Equals(rawOpt, "Row", StringComparison.OrdinalIgnoreCase)) opt = HistoryResultFilter.Row;
            else if (string.Equals(rawOpt, "Column", StringComparison.OrdinalIgnoreCase)) opt = HistoryResultFilter.Column;
            else throw new ArgumentException($"Filter '{type}' requires return_value 'Row' or 'Column', not '{rawOpt}'.");
        }
        else
        {
            if (string.IsNullOrEmpty(rawOpt)) opt = HistoryResultFilter.Rows;
            else if (string.Equals(rawOpt, "Rows", StringComparison.OrdinalIgnoreCase)) opt = HistoryResultFilter.Rows;
            else if (string.Equals(rawOpt, "Columns", StringComparison.OrdinalIgnoreCase)) opt = HistoryResultFilter.Columns;
            else throw new ArgumentException($"Filter '{type}' requires operate_on 'Rows' or 'Columns', not '{rawOpt}'.");
        }
        return new HistoryFilterDefinition(type, opt);
    }

    private static HistoryResultFilter ToHistoryResultFilter(HistoryFilterDefinition def) => new()
    {
        Type = def.Type switch
        {
            "Minimum" => HistoryResultFilterTypeEnum.Minimum,
            "Maximum" => HistoryResultFilterTypeEnum.Maximum,
            "Sum" => HistoryResultFilterTypeEnum.Sum,
            "Average" => HistoryResultFilterTypeEnum.Average,
            _ => HistoryResultFilterTypeEnum.None
        },
        Option = def.Option
    };

    private static DerivedHistoryDefinition NormalizeDerivedHistory(DerivedHistoryDefinition draft,
        ReopenedStaticProject project, PostProcessingState state, string? existingName)
    {
        ValidateName(draft.Name, "name");
        string kind = NormalizeHistoryKind(draft.Kind);
        EnsureHistoryNameAvailable(project, state, draft.Name, ignoreName: existingName);
        var f1 = NormalizeHistoryFilter(draft.Filter1, "filter1");
        var f2 = NormalizeHistoryFilter(draft.Filter2, "filter2");

        switch (kind)
        {
            case "from_field":
            {
                if (project.Frd == null && project.BinaryResults == null)
                    throw new ArgumentException("From-field history requires attached FRD results.");
                var results = HydrateResults(project, state, out _, out _);
                string sf = results.GetAllFieldData().Select(fd => fd.Name)
                    .FirstOrDefault(n => string.Equals(n, draft.FieldName?.Trim(), StringComparison.OrdinalIgnoreCase))
                    ?? throw new ArgumentException($"Source field '{draft.FieldName}' does not exist in the current result.");
                var availComps = results.GetFieldComponentNames(sf) ?? [];
                if (draft.ComponentNames == null || draft.ComponentNames.Length == 0)
                    throw new ArgumentException("Select at least one component for From-field history.");
                var comps = draft.ComponentNames.Select(c =>
                    availComps.FirstOrDefault(ac => string.Equals(ac, c.Trim(), StringComparison.OrdinalIgnoreCase))
                    ?? throw new ArgumentException($"Component '{c}' does not exist on field '{sf}'."))
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                string regionType = (draft.RegionType ?? "NodeSetName").Trim() switch
                {
                    var rt when string.Equals(rt, "NodeSetName", StringComparison.OrdinalIgnoreCase) => "NodeSetName",
                    var rt when string.Equals(rt, "SurfaceName", StringComparison.OrdinalIgnoreCase) => "SurfaceName",
                    var rt when string.Equals(rt, "Selection", StringComparison.OrdinalIgnoreCase) => "Selection",
                    _ => throw new ArgumentException($"From-field history accepts NodeSetName, SurfaceName, or Selection; '{draft.RegionType}' is not supported.")
                };
                string? regionName = draft.RegionName?.Trim();
                int[]? selIds = draft.SelectionIds?.Distinct().Order().ToArray();
                ResolveNodeIdsForRegion(results.Mesh, regionType, regionName, selIds, out regionName);
                string coords = (draft.OutputNodeCoordinates ?? "Off").Trim().ToLowerInvariant() switch
                {
                    "off" => "Off",
                    "undeformed" => "Undeformed",
                    "deformed" => "Deformed",
                    _ => throw new ArgumentException($"Invalid outputNodeCoordinates '{draft.OutputNodeCoordinates}'. Expected Off, Undeformed, or Deformed.")
                };
                string complexType = ParseComplexResultType(draft.ComplexResultType ?? "Real").ToString();
                double angle = draft.ComplexAngleDeg ?? 0.0;
                if (!double.IsFinite(angle)) throw new ArgumentException("Complex angle must be finite.");
                return new DerivedHistoryDefinition(draft.Name, "from_field", FieldName: sf, ComponentNames: comps,
                    RegionType: regionType, RegionName: regionName, SelectionIds: regionType == "Selection" ? selIds : null,
                    StepId: draft.StepId ?? -1, IncrementId: draft.IncrementId ?? -1,
                    OutputNodeCoordinates: coords, ComplexResultType: complexType, ComplexAngleDeg: angle,
                    Harmonic: draft.Harmonic, Filter1: f1, Filter2: f2);
            }
            case "from_equation":
            {
                string eq = (draft.Equation ?? "").Trim();
                if (string.IsNullOrWhiteSpace(eq)) throw new ArgumentException("History equation cannot be empty.");
                if (!eq.StartsWith('=')) eq = "=" + eq;
                string unit = string.IsNullOrWhiteSpace(draft.Unit) ? "/" : draft.Unit.Trim();
                return new DerivedHistoryDefinition(draft.Name, "from_equation", Equation: eq, Unit: unit, Filter1: f1, Filter2: f2);
            }
            case "from_integration":
            {
                if (project.Frd == null && project.BinaryResults == null)
                    throw new ArgumentException("Integration history requires attached FRD results.");
                var results = HydrateResults(project, state, out _, out _);
                string intType = (draft.IntegralType ?? "Volume").Trim().ToLowerInvariant() switch
                {
                    "volume" => "Volume",
                    "surface" => "Surface",
                    "line" => "Line",
                    _ => throw new ArgumentException($"Invalid integralType '{draft.IntegralType}'. Expected Volume, Surface, or Line.")
                };
                string intResult = (draft.IntegralResult ?? "Geometry").Trim().ToLowerInvariant() switch
                {
                    "geometry" => "Geometry",
                    "field" => "Field",
                    "fieldbygeometry" => "FieldByGeometry",
                    _ => throw new ArgumentException($"Invalid integralResult '{draft.IntegralResult}'. Expected Geometry, Field, or FieldByGeometry.")
                };
                string? sf = null;
                string[]? comps = null;
                if (intResult == "Geometry")
                {
                    if (!string.IsNullOrWhiteSpace(draft.FieldName) || (draft.ComponentNames is { Length: > 0 }))
                        throw new ArgumentException("A Geometry integral does not take fieldName or componentNames.");
                }
                else
                {
                    sf = results.GetAllFieldData().Select(fd => fd.Name)
                        .FirstOrDefault(n => string.Equals(n, draft.FieldName?.Trim(), StringComparison.OrdinalIgnoreCase))
                        ?? throw new ArgumentException($"Source field '{draft.FieldName}' does not exist in the current result.");
                    var availComps = results.GetFieldComponentNames(sf) ?? [];
                    if (draft.ComponentNames == null || draft.ComponentNames.Length == 0)
                        throw new ArgumentException("Field integration requires at least one component name.");
                    comps = draft.ComponentNames.Select(c =>
                        availComps.FirstOrDefault(ac => string.Equals(ac, c.Trim(), StringComparison.OrdinalIgnoreCase))
                        ?? throw new ArgumentException($"Component '{c}' does not exist on field '{sf}'."))
                        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                }

                string deform = (draft.DeformationVariableName ?? "Displacements").Trim().ToLowerInvariant() switch
                {
                    "undeformed" => "Undeformed",
                    "displacements" => "Displacements",
                    "surfacenormals" => "SurfaceNormals",
                    _ => throw new ArgumentException($"Invalid deformationVariableName '{draft.DeformationVariableName}'. Expected Undeformed, Displacements, or SurfaceNormals.")
                };
                string crossSection = (draft.CrossSection ?? "None").Trim().ToLowerInvariant() switch
                {
                    "none" => "None",
                    "thickness" => "Thickness",
                    "axisymmetric" => "Axisymmetric",
                    _ => throw new ArgumentException($"Invalid crossSection '{draft.CrossSection}'. Expected None, Thickness, or Axisymmetric.")
                };
                if (crossSection != "Thickness" && draft.Thickness.HasValue)
                    throw new ArgumentException("Thickness is only accepted when crossSection is 'Thickness'.");
                if (crossSection == "Thickness" && (!draft.Thickness.HasValue || !double.IsFinite(draft.Thickness.Value) || draft.Thickness.Value <= 0))
                    throw new ArgumentException("CrossSection 'Thickness' requires a positive finite thickness value.");
                if (intType == "Volume" && crossSection != "None")
                    throw new ArgumentException("3D solid Volume integration does not take an out-of-plane crossSection.");

                string regionType = (draft.RegionType ?? "").Trim();
                if (string.IsNullOrEmpty(regionType))
                    throw new ArgumentException("Integration history requires a region.");
                string canonicalRt;
                string? canonicalName = draft.RegionName?.Trim();
                int[]? selIds = draft.SelectionIds?.Distinct().ToArray();

                if (intType == "Volume")
                {
                    canonicalRt = regionType.ToLowerInvariant() switch
                    {
                        "elementsetname" => "ElementSetName",
                        "partname" => "PartName",
                        "selection" => "Selection",
                        _ => throw new ArgumentException($"Volume integration requires ElementSetName, PartName, or Selection; '{regionType}' is not valid.")
                    };
                    _ = ResolveVolumeElements(results.Mesh, canonicalRt, canonicalName, selIds, out canonicalName);
                }
                else if (intType == "Surface")
                {
                    canonicalRt = regionType.ToLowerInvariant() switch
                    {
                        "surfacename" => "SurfaceName",
                        _ => throw new ArgumentException($"Surface integration requires SurfaceName; '{regionType}' is not valid.")
                    };
                    canonicalName = results.Mesh.Surfaces.Keys.FirstOrDefault(s => string.Equals(s, canonicalName, StringComparison.OrdinalIgnoreCase))
                        ?? throw new ArgumentException($"Surface '{draft.RegionName}' does not exist in the model.");
                }
                else
                {
                    canonicalRt = regionType.ToLowerInvariant() switch
                    {
                        "nodesetname" => "NodeSetName",
                        "selection" => "Selection",
                        _ => throw new ArgumentException($"Line integration requires NodeSetName or Selection; '{regionType}' is not valid.")
                    };
                    var lineNodes = ResolveNodeIdsForRegion(results.Mesh, canonicalRt, canonicalName, selIds, out canonicalName);
                    if (lineNodes.Length < 2)
                        throw new ArgumentException("Line integration requires at least 2 nodes.");
                }

                string unit = string.IsNullOrWhiteSpace(draft.Unit) ? "/" : draft.Unit.Trim();
                return new DerivedHistoryDefinition(draft.Name, "from_integration", FieldName: sf, ComponentNames: comps,
                    RegionType: canonicalRt, RegionName: canonicalName, SelectionIds: canonicalRt == "Selection" ? selIds : null,
                    IntegralType: intType, IntegralResult: intResult, DeformationVariableName: deform,
                    CrossSection: crossSection, Thickness: crossSection == "Thickness" ? draft.Thickness : null,
                    Unit: unit, Filter1: f1, Filter2: f2);
            }
            case "from_merged_histories":
            {
                if (draft.Sources == null || draft.Sources.Length < 2)
                    throw new ArgumentException("Merged history requires at least two source components.");
                var combined = BuildCombinedHistories(project, null, state, out _, out _, out _);
                var canonical = draft.Sources.Select(s => CanonicalHistorySource(combined, s)).ToArray();
                var uniqueKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var s in canonical)
                    if (!uniqueKeys.Add($"{s.Set}\0{s.Field}\0{s.Component}"))
                        throw new ArgumentException("Each merged history source must be selected only once.");
                return new DerivedHistoryDefinition(draft.Name, "from_merged_histories", Sources: canonical, Filter1: f1, Filter2: f2);
            }
            case "from_extracted_entry":
            {
                if (draft.Source == null) throw new ArgumentException("Extracted entry history requires a source component.");
                if (string.IsNullOrWhiteSpace(draft.EntryName)) throw new ArgumentException("Specify the entry name to extract.");
                var combined = BuildCombinedHistories(project, null, state, out _, out _, out _);
                var src = CanonicalHistorySource(combined, draft.Source);
                var comp = combined.Sets[src.Set].Fields[src.Field].Components[src.Component];
                string entryName = comp.Entries.Keys.FirstOrDefault(e => string.Equals(e, draft.EntryName.Trim(), StringComparison.OrdinalIgnoreCase))
                    ?? throw new ArgumentException($"Entry '{draft.EntryName}' was not found in '{src.Set}.{src.Field}.{src.Component}'.");
                return new DerivedHistoryDefinition(draft.Name, "from_extracted_entry", Source: src, EntryName: entryName, Filter1: f1, Filter2: f2);
            }
            case "xy":
            {
                if (draft.XSource == null || draft.YSource == null)
                    throw new ArgumentException("XY history requires both xSource and ySource.");
                var combined = BuildCombinedHistories(project, null, state, out _, out _, out _);
                var xSrc = CanonicalHistorySource(combined, draft.XSource);
                var ySrc = CanonicalHistorySource(combined, draft.YSource);
                var xComp = combined.Sets[xSrc.Set].Fields[xSrc.Field].Components[xSrc.Component];
                if (xComp.Entries.Count != 1)
                    throw new ArgumentException("The X history component must contain exactly one entry (extract an entry first if needed).");
                return new DerivedHistoryDefinition(draft.Name, "xy", XSource: xSrc, YSource: ySrc, Filter1: f1, Filter2: f2);
            }
            case "from_table":
            {
                if (draft.DataPoints == null || draft.DataPoints.Length == 0)
                    throw new ArgumentException("Table history requires at least one data row.");
                int width = draft.DataPoints[0]?.Length ?? 0;
                if (width < 2) throw new ArgumentException("Table rows must have X and at least one Y column.");
                int yCount = width - 1;
                foreach (var row in draft.DataPoints)
                {
                    if (row == null || row.Length != width || row.Any(v => !double.IsFinite(v)))
                        throw new ArgumentException("Every table row must have equal column count and finite numeric values.");
                }
                var colNames = new string[yCount];
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < yCount; i++)
                {
                    string col = draft.YColumnNames != null && i < draft.YColumnNames.Length && !string.IsNullOrWhiteSpace(draft.YColumnNames[i])
                        ? draft.YColumnNames[i].Trim() : $"Y{i + 1}";
                    if (!seen.Add(col)) throw new ArgumentException($"Duplicate table Y-column name '{col}'.");
                    colNames[i] = col;
                }
                string xUnit = string.IsNullOrWhiteSpace(draft.XAxisUnit) ? "/" : draft.XAxisUnit.Trim();
                string yUnit = string.IsNullOrWhiteSpace(draft.YAxisUnit) ? "/" : draft.YAxisUnit.Trim();
                return new DerivedHistoryDefinition(draft.Name, "from_table",
                    DataPoints: draft.DataPoints.Select(r => r.ToArray()).ToArray(),
                    YColumnNames: colNames, XAxisUnit: xUnit, YAxisUnit: yUnit, Filter1: f1, Filter2: f2);
            }
            default:
                throw new ArgumentException($"Unsupported derived history kind '{kind}'.");
        }
    }

    private static HistorySourceRef CanonicalHistorySource(HistoryResults histories, HistorySourceRef raw)
    {
        if (string.IsNullOrWhiteSpace(raw.Set) || string.IsNullOrWhiteSpace(raw.Field) || string.IsNullOrWhiteSpace(raw.Component))
            throw new ArgumentException("History source must specify set, field, and component.");
        string set = histories.Sets.Keys.FirstOrDefault(k => string.Equals(k, raw.Set.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"History set '{raw.Set}' was not found.");
        var setObj = histories.Sets[set];
        string field = setObj.Fields.Keys.FirstOrDefault(k => string.Equals(k, raw.Field.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"History field '{raw.Field}' was not found in set '{set}'.");
        var fieldObj = setObj.Fields[field];
        string comp = fieldObj.Components.Keys.FirstOrDefault(k => string.Equals(k, raw.Component.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"History component '{raw.Component}' was not found in '{set}.{field}'.");
        return new HistorySourceRef(set, field, comp);
    }

    private static HistoryResultSet EvaluateDerivedHistory(DerivedHistoryDefinition def, ReopenedStaticProject project,
        FeResults? results, HistoryResults existing, PostProcessingState effective, out string xLabel, out string xUnit)
    {
        xLabel = "Time";
        xUnit = project.Model.UnitSystem.TimeUnitAbbreviation ?? "s";

        HistoryResultSet set;
        switch (NormalizeHistoryKind(def.Kind))
        {
            case "from_field":
                set = EvaluateFromFieldHistory(def, results ?? throw new InvalidDataException("No results attached."),
                    effective.Complex, out xLabel, out xUnit);
                break;
            case "from_equation":
                set = EvaluateFromEquationHistory(def, existing);
                break;
            case "from_integration":
                set = EvaluateFromIntegrationHistory(def, results ?? throw new InvalidDataException("No results attached."));
                break;
            case "from_merged_histories":
                set = EvaluateMergedHistory(def, existing);
                break;
            case "from_extracted_entry":
                set = EvaluateExtractedHistory(def, existing);
                break;
            case "xy":
                set = EvaluateXYHistory(def, existing, out xLabel, out xUnit);
                break;
            case "from_table":
                xLabel = "X";
                xUnit = def.XAxisUnit ?? "/";
                set = EvaluateTableHistory(def);
                break;
            default:
                throw new ArgumentException($"Unsupported derived history kind '{def.Kind}'.");
        }
        return set;
    }

    private static HistoryResultSet EvaluateFromFieldHistory(DerivedHistoryDefinition def, FeResults results,
        ComplexViewSettings activeComplex, out string xLabel, out string xUnit)
    {
        xLabel = def.Harmonic ? "Phase angle" : "Time";
        xUnit = def.Harmonic ? "°" : (results.UnitSystem?.TimeUnitAbbreviation ?? "s");

        int[] nodeIds = ResolveNodeIdsForRegion(results.Mesh, def.RegionType ?? "NodeSetName", def.RegionName, def.SelectionIds, out _);
        var set = new HistoryResultSet(def.Name);
        var field = new HistoryResultField(def.FieldName!);

        var allSteps = results.GetAllStepIds().Order().ToArray();
        var frames = new List<(int StepId, int IncrementId, double Time)>();
        foreach (int stepId in allSteps)
        {
            if (def.StepId is > 0 && def.StepId != stepId) continue;
            foreach (int incId in results.GetStepIncrementIds(stepId).Order())
            {
                if (stepId == 1 && incId == 0) continue;
                if (def.IncrementId is > 0 && def.IncrementId != incId) continue;
                var fd = results.GetFieldData(def.FieldName!, def.ComponentNames![0], stepId, incId, true);
                if (fd != null) frames.Add((stepId, incId, fd.Time));
            }
        }
        if (frames.Count == 0)
            throw new InvalidOperationException($"Field '{def.FieldName}' has no matching frames.");

        // Optional complex override for this extraction
        bool restoreComplex = false;
        ComplexResultTypeEnum prevType = ParseComplexResultType(activeComplex.Type);
        float prevAngle = (float)activeComplex.AngleDeg;
        if (results.ContainsComplexResults() && !string.IsNullOrWhiteSpace(def.ComplexResultType))
        {
            var reqType = ParseComplexResultType(def.ComplexResultType);
            results.SetComplexResultTypeAndAngle(reqType, (float)(def.ComplexAngleDeg ?? 0.0));
            restoreComplex = true;
        }
        try
        {
            foreach (string compName in def.ComponentNames!)
            {
                var comp = new HistoryResultComponent(compName);
                var sampleFd = results.GetFieldData(def.FieldName!, compName, frames[0].StepId, frames[0].IncrementId, true);
                comp.Unit = sampleFd != null ? results.GetFieldUnitAbbreviation(sampleFd) : "/";
                foreach (int nid in nodeIds)
                    comp.Entries.Add(nid.ToString(CultureInfo.InvariantCulture), new HistoryResultEntries(nid.ToString(CultureInfo.InvariantCulture), false) { Unit = comp.Unit });

                if (def.Harmonic && results.ContainsComplexResults())
                {
                    var f0 = frames[0];
                    var fd0 = results.GetFieldData(def.FieldName!, compName, f0.StepId, f0.IncrementId, true);
                    for (int deg = 0; deg <= 360; deg += 15)
                    {
                        results.SetComplexResultTypeAndAngle(ComplexResultTypeEnum.RealAtAngle, deg, fd0);
                        float[] vals = results.GetValues(fd0, nodeIds);
                        for (int k = 0; k < nodeIds.Length; k++)
                            comp.Entries[nodeIds[k].ToString(CultureInfo.InvariantCulture)].Add(deg, vals[k]);
                    }
                }
                else
                {
                    foreach (var fr in frames)
                    {
                        var fd = results.GetFieldData(def.FieldName!, compName, fr.StepId, fr.IncrementId, true);
                        if (fd == null) continue;
                        float[] vals = results.GetValues(fd, nodeIds);
                        for (int k = 0; k < nodeIds.Length; k++)
                            comp.Entries[nodeIds[k].ToString(CultureInfo.InvariantCulture)].Add(fr.Time, vals[k]);
                    }
                }
                ApplyHistoryFilters(comp, def.Filter1, def.Filter2);
                field.Components.Add(comp.Name, comp);
            }

            // Optional node coordinates output (Undeformed / Deformed)
            if (!string.Equals(def.OutputNodeCoordinates, "Off", StringComparison.OrdinalIgnoreCase))
            {
                bool deformed = string.Equals(def.OutputNodeCoordinates, "Deformed", StringComparison.OrdinalIgnoreCase);
                string lenUnit = results.UnitSystem?.LengthUnitAbbreviation ?? "mm";
                var cx = new HistoryResultComponent("X") { Unit = lenUnit };
                var cy = new HistoryResultComponent("Y") { Unit = lenUnit };
                var cz = new HistoryResultComponent("Z") { Unit = lenUnit };
                foreach (int nid in nodeIds)
                {
                    string key = nid.ToString(CultureInfo.InvariantCulture);
                    cx.Entries.Add(key, new HistoryResultEntries(key, false) { Unit = lenUnit });
                    cy.Entries.Add(key, new HistoryResultEntries(key, false) { Unit = lenUnit });
                    cz.Entries.Add(key, new HistoryResultEntries(key, false) { Unit = lenUnit });
                }
                foreach (var fr in frames)
                {
                    float[]? u1 = null, u2 = null, u3 = null;
                    if (deformed)
                    {
                        var f1 = results.GetFieldData("DISP", "U1", fr.StepId, fr.IncrementId, true);
                        var f2 = results.GetFieldData("DISP", "U2", fr.StepId, fr.IncrementId, true);
                        var f3 = results.GetFieldData("DISP", "U3", fr.StepId, fr.IncrementId, true);
                        if (f1 != null && f2 != null && f3 != null)
                        {
                            u1 = results.GetValues(f1, nodeIds);
                            u2 = results.GetValues(f2, nodeIds);
                            u3 = results.GetValues(f3, nodeIds);
                        }
                    }
                    for (int k = 0; k < nodeIds.Length; k++)
                    {
                        var node = results.Mesh.Nodes[nodeIds[k]];
                        string key = nodeIds[k].ToString(CultureInfo.InvariantCulture);
                        cx.Entries[key].Add(fr.Time, node.X + (u1 != null ? u1[k] : 0.0));
                        cy.Entries[key].Add(fr.Time, node.Y + (u2 != null ? u2[k] : 0.0));
                        cz.Entries[key].Add(fr.Time, node.Z + (u3 != null ? u3[k] : 0.0));
                    }
                }
                field.Components.Add(cx.Name, cx);
                field.Components.Add(cy.Name, cy);
                field.Components.Add(cz.Name, cz);
            }
        }
        finally
        {
            if (restoreComplex) results.SetComplexResultTypeAndAngle(prevType, prevAngle);
        }

        set.Fields.Add(field.Name, field);
        return set;
    }

    private static HistoryResultSet EvaluateFromEquationHistory(DerivedHistoryDefinition def, HistoryResults existing)
    {
        string eq = (def.Equation ?? "").Trim();
        if (string.IsNullOrWhiteSpace(eq)) throw new ArgumentException("History equation cannot be empty.");
        if (!eq.StartsWith('=')) eq = "=" + eq;

        var matches = HistoryParamRegex.Matches(eq);
        var refs = new Dictionary<string, (HistoryResultComponent Comp, string ParamName)>(StringComparer.OrdinalIgnoreCase);
        string rewritten = eq;
        int pIdx = 0;
        foreach (Match m in matches)
        {
            string full = m.Value;
            if (refs.ContainsKey(full)) continue;
            var src = CanonicalHistorySource(existing, new HistorySourceRef(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value));
            var comp = existing.Sets[src.Set].Fields[src.Field].Components[src.Component];
            if (comp.Entries.Count == 0)
                throw new ArgumentException($"History component '{full}' has no entries.");
            string pName = $"__hparam_{pIdx++}";
            refs[full] = (comp, pName);
            rewritten = Regex.Replace(rewritten, $@"\b{Regex.Escape(full)}\b", pName);
        }

        // Determine common time grid and entry alignment
        double[] times;
        string[] entryNames;
        var paramSeries = new Dictionary<string, double[][]>(StringComparer.Ordinal);

        if (refs.Count == 0)
        {
            times = [0.0, 1.0];
            entryNames = ["VALUE"];
        }
        else
        {
            var firstComp = refs.Values.First().Comp;
            var refEntry = firstComp.Entries.First().Value;
            times = refEntry.Time.Where(double.IsFinite).ToArray();
            if (times.Length == 0) throw new InvalidOperationException("Reference history contains no finite time samples.");

            int maxCols = refs.Values.Max(r => r.Comp.Entries.Count);
            if (refs.Values.Any(r => r.Comp.Entries.Count != 1 && r.Comp.Entries.Count != maxCols))
                throw new ArgumentException("History equation operands must either have the same entry count or be single-entry series.");

            entryNames = refs.Values.First(r => r.Comp.Entries.Count == maxCols).Comp.Entries.Keys.ToArray();

            foreach (var (comp, pName) in refs.Values)
            {
                var mat = new double[maxCols][];
                var compEntries = comp.Entries.Values.ToArray();
                for (int c = 0; c < maxCols; c++)
                {
                    var srcEntry = compEntries.Length == 1 ? compEntries[0] : compEntries[c];
                    var finitePts = GetFiniteTimeValues(srcEntry);
                    mat[c] = new double[times.Length];
                    for (int t = 0; t < times.Length; t++)
                    {
                        if (!TryInterpolate(finitePts, times[t], out mat[c][t]))
                            mat[c][t] = double.NaN;
                    }
                }
                paramSeries[pName] = mat;
            }
        }

        string unit = string.IsNullOrWhiteSpace(def.Unit) ? "/" : def.Unit;
        var outComp = new HistoryResultComponent("VALUE") { Unit = unit };
        lock (NCalcGate)
        {
            var savedParams = MyNCalc.ExistingParameters.DeepCopy();
            try
            {
                for (int c = 0; c < entryNames.Length; c++)
                {
                    var entry = new HistoryResultEntries(entryNames[c], false) { Unit = unit };
                    if (refs.Count == 0)
                    {
                        double val = MyNCalc.SolveEquation(rewritten);
                        foreach (double t in times) entry.Add(t, val);
                    }
                    else
                    {
                        for (int t = 0; t < times.Length; t++)
                        {
                            bool anyNaN = false;
                            foreach (var kv in paramSeries)
                            {
                                double v = kv.Value[c][t];
                                if (!double.IsFinite(v)) { anyNaN = true; break; }
                                MyNCalc.ExistingParameters[kv.Key] = v;
                            }
                            double res = anyNaN ? double.NaN : MyNCalc.SolveEquation(rewritten);
                            if (double.IsFinite(res)) entry.Add(times[t], res);
                        }
                    }
                    if (entry.Values.Count == 0)
                        throw new InvalidOperationException("History equation produced no finite points within the common time range.");
                    outComp.Entries.Add(entry.Name, entry);
                }
            }
            finally
            {
                MyNCalc.ExistingParameters = savedParams;
            }
        }

        ApplyHistoryFilters(outComp, def.Filter1, def.Filter2);
        var outField = new HistoryResultField("EQUATION");
        outField.Components.Add(outComp.Name, outComp);
        var outSet = new HistoryResultSet(def.Name);
        outSet.Fields.Add(outField.Name, outField);
        return outSet;
    }

    private static HistoryResultSet EvaluateFromIntegrationHistory(DerivedHistoryDefinition def, FeResults results)
    {
        string intType = def.IntegralType ?? "Volume";
        string intResult = def.IntegralResult ?? "Geometry";
        bool useDisp = string.Equals(def.DeformationVariableName, "Displacements", StringComparison.OrdinalIgnoreCase);

        var allSteps = results.GetAllStepIds().Order().ToArray();
        var frames = new List<(int StepId, int IncrementId, double Time)>();
        foreach (int stepId in allSteps)
        {
            foreach (int incId in results.GetStepIncrementIds(stepId).Order())
            {
                if (stepId == 1 && incId == 0) continue;
                string probeField = intResult == "Geometry"
                    ? results.GetAllFieldData().FirstOrDefault(f => f.StepId == stepId && f.StepIncrementId == incId)?.Name ?? "DISP"
                    : def.FieldName!;
                var fd = results.GetAllFieldData().FirstOrDefault(f =>
                    string.Equals(f.Name, probeField, StringComparison.OrdinalIgnoreCase) &&
                    f.StepId == stepId && f.StepIncrementId == incId);
                if (fd != null) frames.Add((stepId, incId, fd.Time));
            }
        }
        if (frames.Count == 0) throw new InvalidOperationException("No result increments available for integration.");

        int[]? volumeElems = null;
        (int ElemId, FeFaceName Face)[]? surfFaces = null;
        int[]? lineNodes = null;
        if (intType == "Volume")
            volumeElems = ResolveVolumeElements(results.Mesh, def.RegionType!, def.RegionName, def.SelectionIds, out _);
        else if (intType == "Surface")
            surfFaces = ResolveSurfaceFaces(results.Mesh, def.RegionName!);
        else
            lineNodes = ResolveNodeIdsForRegion(results.Mesh, def.RegionType!, def.RegionName, def.SelectionIds, out _);

        string[] compNames = intResult == "Geometry" ? [intType.ToUpperInvariant()] : def.ComponentNames!;
        string fieldLabel = intResult == "Geometry" ? intType.ToUpperInvariant() : def.FieldName!;
        var outField = new HistoryResultField(fieldLabel);

        foreach (string compName in compNames)
        {
            string unit = def.Unit ?? "/";
            var outComp = new HistoryResultComponent(compName) { Unit = unit };
            string entryName = def.RegionName ?? intType;
            var entry = new HistoryResultEntries(entryName, false) { Unit = unit };

            foreach (var fr in frames)
            {
                Dictionary<int, Vector3> coords = BuildNodeCoordsAtFrame(results, fr.StepId, fr.IncrementId, useDisp);
                Dictionary<int, double>? scalarMap = null;
                if (intResult != "Geometry")
                {
                    var fd = results.GetFieldData(def.FieldName!, compName, fr.StepId, fr.IncrementId, true);
                    if (fd == null) continue;
                    int[] allNids = results.Mesh.Nodes.Keys.ToArray();
                    float[] vals = results.GetValues(fd, allNids);
                    scalarMap = new Dictionary<int, double>(allNids.Length);
                    for (int i = 0; i < allNids.Length; i++) scalarMap[allNids[i]] = vals[i];
                }

                double geomMeasure = 0.0;
                double fieldIntegral = 0.0;

                if (intType == "Volume")
                {
                    foreach (int eid in volumeElems!)
                    {
                        var el = results.Mesh.Elements[eid];
                        var (vol, fInt) = IntegrateSolidElement(el, coords, scalarMap);
                        geomMeasure += vol;
                        fieldIntegral += fInt;
                    }
                }
                else if (intType == "Surface")
                {
                    foreach (var (eid, face) in surfFaces!)
                    {
                        int[] faceNodes = results.Mesh.Elements[eid].GetNodeIdsFromFaceName(face);
                        var (area, fInt) = IntegrateFace(faceNodes, coords, scalarMap);
                        geomMeasure += area;
                        fieldIntegral += fInt;
                    }
                }
                else
                {
                    for (int i = 0; i < lineNodes!.Length - 1; i++)
                    {
                        int n0 = lineNodes[i], n1 = lineNodes[i + 1];
                        double segLen = Vector3.Distance(coords[n0], coords[n1]);
                        geomMeasure += segLen;
                        if (scalarMap != null)
                            fieldIntegral += 0.5 * (scalarMap[n0] + scalarMap[n1]) * segLen;
                    }
                }

                double resultValue = intResult switch
                {
                    "Geometry" => geomMeasure,
                    "Field" => fieldIntegral,
                    "FieldByGeometry" => geomMeasure > 1e-20 ? fieldIntegral / geomMeasure : double.NaN,
                    _ => double.NaN
                };
                if (double.IsFinite(resultValue)) entry.Add(fr.Time, resultValue);
            }

            if (entry.Values.Count == 0)
                throw new InvalidOperationException($"Integration '{def.Name}' produced no finite values.");
            outComp.Entries.Add(entry.Name, entry);
            ApplyHistoryFilters(outComp, def.Filter1, def.Filter2);
            outField.Components.Add(outComp.Name, outComp);
        }

        var outSet = new HistoryResultSet(def.Name);
        outSet.Fields.Add(outField.Name, outField);
        return outSet;
    }

    private static HistoryResultSet EvaluateMergedHistory(DerivedHistoryDefinition def, HistoryResults existing)
    {
        if (def.Sources == null || def.Sources.Length < 2)
            throw new ArgumentException("At least two history components must be selected for merging.");

        var entries = new List<(HistoryResultEntries Entry, string Name, string SourceLabel, string Unit)>();
        foreach (var rawSrc in def.Sources)
        {
            var src = CanonicalHistorySource(existing, rawSrc);
            var comp = existing.Sets[src.Set].Fields[src.Field].Components[src.Component];
            foreach (var kv in comp.Entries)
                entries.Add((kv.Value, kv.Key, $"{src.Set}.{src.Field}.{src.Component}", kv.Value.Unit ?? comp.Unit ?? ""));
        }
        if (entries.Count == 0) throw new ArgumentException("Selected merged history sources contain no entries.");

        string yUnit = entries[0].Unit;
        if (entries.Any(e => !string.Equals(e.Unit, yUnit, StringComparison.Ordinal)))
            throw new ArgumentException("All merged history entries must use the same unit.");

        var seriesPts = entries.Select(e => GetFiniteTimeValues(e.Entry)).ToArray();
        var reference = entries[0].Entry;
        int count = Math.Min(reference.Time.Count, reference.Values.Count);
        var rows = new List<double[]>();
        for (int i = 0; i < count; i++)
        {
            double time = reference.Time[i];
            double value = reference.Values[i];
            if (!double.IsFinite(time) || !double.IsFinite(value)) continue;
            var row = new double[entries.Count + 1];
            row[0] = time;
            row[1] = value;
            bool ok = true;
            for (int col = 1; col < entries.Count; col++)
            {
                if (!TryInterpolate(seriesPts[col], time, out row[col + 1])) { ok = false; break; }
            }
            if (ok) rows.Add(row);
        }
        if (rows.Count == 0)
            throw new ArgumentException("The selected history outputs have no finite points within their common time range.");

        string[] colNames = DisambiguateColumnNames(entries.Select(e => e.Name).ToArray(), entries.Select(e => e.SourceLabel).ToArray());
        return BuildTabularHistorySet(def, "MERGED", "VALUE", yUnit, colNames, rows);
    }

    private static HistoryResultSet EvaluateExtractedHistory(DerivedHistoryDefinition def, HistoryResults existing)
    {
        if (def.Source == null || string.IsNullOrWhiteSpace(def.EntryName))
            throw new ArgumentException("Extracted history requires a source and entryName.");
        var src = CanonicalHistorySource(existing, def.Source);
        var comp = existing.Sets[src.Set].Fields[src.Field].Components[src.Component];
        if (!comp.Entries.TryGetValue(def.EntryName, out var entry))
            throw new ArgumentException($"History entry '{def.EntryName}' was not found.");

        var rows = new List<double[]>();
        int count = Math.Min(entry.Time.Count, entry.Values.Count);
        for (int i = 0; i < count; i++)
            if (double.IsFinite(entry.Time[i]) && double.IsFinite(entry.Values[i]))
                rows.Add([entry.Time[i], entry.Values[i]]);
        if (rows.Count == 0) throw new ArgumentException("Selected history entry contains no finite data.");

        string unit = entry.Unit ?? comp.Unit ?? "";
        return BuildTabularHistorySet(def, "EXTRACTED", "VALUE", unit, [entry.Name], rows);
    }

    private static HistoryResultSet EvaluateXYHistory(DerivedHistoryDefinition def, HistoryResults existing,
        out string xLabel, out string xUnit)
    {
        if (def.XSource == null || def.YSource == null)
            throw new ArgumentException("XY history requires both xSource and ySource.");
        var xSrc = CanonicalHistorySource(existing, def.XSource);
        var ySrc = CanonicalHistorySource(existing, def.YSource);
        var xComp = existing.Sets[xSrc.Set].Fields[xSrc.Field].Components[xSrc.Component];
        var yComp = existing.Sets[ySrc.Set].Fields[ySrc.Field].Components[ySrc.Component];
        if (xComp.Entries.Count != 1)
            throw new ArgumentException("The X history component must contain exactly one entry.");
        if (yComp.Entries.Count == 0)
            throw new ArgumentException("The Y history component does not contain any entries.");

        var xEntry = xComp.Entries.First().Value;
        xLabel = $"{xSrc.Set}.{xSrc.Component}";
        xUnit = xEntry.Unit ?? xComp.Unit ?? "/";

        var yEntries = yComp.Entries.ToArray();
        string yUnit = yEntries[0].Value.Unit ?? yComp.Unit ?? "";
        if (yEntries.Any(e => !string.Equals(e.Value.Unit ?? yComp.Unit ?? "", yUnit, StringComparison.Ordinal)))
            throw new ArgumentException("All selected Y entries must use the same unit.");

        var yPts = yEntries.Select(e => GetFiniteTimeValues(e.Value)).ToArray();
        var rows = new List<double[]>();
        int xCount = Math.Min(xEntry.Time.Count, xEntry.Values.Count);
        for (int i = 0; i < xCount; i++)
        {
            double time = xEntry.Time[i];
            double xVal = xEntry.Values[i];
            if (!double.IsFinite(time) || !double.IsFinite(xVal)) continue;
            var row = new double[yEntries.Length + 1];
            row[0] = xVal;
            bool ok = true;
            for (int c = 0; c < yPts.Length; c++)
            {
                if (!TryInterpolate(yPts[c], time, out row[c + 1])) { ok = false; break; }
            }
            if (ok) rows.Add(row);
        }
        if (rows.Count == 0)
            throw new ArgumentException("The selected XY history sources have no finite points within their common time range.");

        return BuildTabularHistorySet(def, "XY", "VALUE", yUnit, yEntries.Select(e => e.Key).ToArray(), rows);
    }

    private static HistoryResultSet EvaluateTableHistory(DerivedHistoryDefinition def)
    {
        if (def.DataPoints == null || def.DataPoints.Length == 0)
            throw new ArgumentException("Table history requires at least one row.");
        int yCount = def.DataPoints[0].Length - 1;
        string[] cols = Enumerable.Range(0, yCount).Select(i =>
            def.YColumnNames != null && i < def.YColumnNames.Length && !string.IsNullOrWhiteSpace(def.YColumnNames[i])
                ? def.YColumnNames[i] : $"Y{i + 1}").ToArray();
        return BuildTabularHistorySet(def, "TABLE", "VALUE", def.YAxisUnit ?? "/", cols, def.DataPoints);
    }

    private static HistoryResultSet BuildTabularHistorySet(DerivedHistoryDefinition def, string fieldName,
        string componentName, string yUnit, string[] colNames, IList<double[]> rows)
    {
        var comp = new HistoryResultComponent(componentName) { Unit = yUnit };
        for (int c = 0; c < colNames.Length; c++)
        {
            var entry = new HistoryResultEntries(colNames[c], false) { Unit = yUnit };
            foreach (var row in rows) entry.Add(row[0], row[c + 1]);
            comp.Entries.Add(entry.Name, entry);
        }
        ApplyHistoryFilters(comp, def.Filter1, def.Filter2);
        var field = new HistoryResultField(fieldName);
        field.Components.Add(comp.Name, comp);
        var set = new HistoryResultSet(def.Name);
        set.Fields.Add(field.Name, field);
        return set;
    }

    private static void ApplyHistoryFilters(HistoryResultComponent comp, HistoryFilterDefinition? f1, HistoryFilterDefinition? f2)
    {
        if (f1 != null && !string.Equals(f1.Type, "None", StringComparison.OrdinalIgnoreCase))
            comp.ApplyFilter(ToHistoryResultFilter(f1));
        if (f2 != null && !string.Equals(f2.Type, "None", StringComparison.OrdinalIgnoreCase))
            comp.ApplyFilter(ToHistoryResultFilter(f2));
    }

    private static List<(double Time, double Value)> GetFiniteTimeValues(HistoryResultEntries entry)
    {
        int count = Math.Min(entry.Time.Count, entry.Values.Count);
        var pts = new List<(double Time, double Value)>(count);
        for (int i = 0; i < count; i++)
            if (double.IsFinite(entry.Time[i]) && double.IsFinite(entry.Values[i]))
                pts.Add((entry.Time[i], entry.Values[i]));
        pts.Sort((a, b) => a.Time.CompareTo(b.Time));
        return pts;
    }

    private static bool TryInterpolate(List<(double Time, double Value)> pts, double time, out double value)
    {
        value = double.NaN;
        if (pts.Count == 0) return false;
        const double eps = 1e-12;
        if (pts.Count == 1)
        {
            if (Math.Abs(pts[0].Time - time) <= eps * Math.Max(1.0, Math.Abs(time)))
            {
                value = pts[0].Value;
                return true;
            }
            return false;
        }
        if (time < pts[0].Time - eps * Math.Max(1.0, Math.Abs(pts[0].Time)) ||
            time > pts[^1].Time + eps * Math.Max(1.0, Math.Abs(pts[^1].Time)))
            return false;
        if (time <= pts[0].Time) { value = pts[0].Value; return true; }
        if (time >= pts[^1].Time) { value = pts[^1].Value; return true; }
        for (int i = 0; i < pts.Count - 1; i++)
        {
            double t0 = pts[i].Time, t1 = pts[i + 1].Time;
            if (Math.Abs(time - t0) <= eps * Math.Max(1.0, Math.Abs(time))) { value = pts[i].Value; return true; }
            if (Math.Abs(time - t1) <= eps * Math.Max(1.0, Math.Abs(time))) { value = pts[i + 1].Value; return true; }
            if (time > t0 && time < t1)
            {
                double alpha = (time - t0) / (t1 - t0);
                value = pts[i].Value + alpha * (pts[i + 1].Value - pts[i].Value);
                return true;
            }
        }
        return false;
    }

    private static string[] DisambiguateColumnNames(string[] names, string[] sources)
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (string n in names) counts[n] = counts.GetValueOrDefault(n) + 1;
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new string[names.Length];
        for (int i = 0; i < names.Length; i++)
        {
            string candidate = counts[names[i]] > 1 ? $"{sources[i]}:{names[i]}" : names[i];
            if (!used.Add(candidate))
            {
                int suffix = 2;
                while (!used.Add($"{candidate}_{suffix}")) suffix++;
                candidate = $"{candidate}_{suffix}";
            }
            result[i] = candidate;
        }
        return result;
    }

    // Geometry quadrature helpers for Volume / Surface integration
    private static Dictionary<int, Vector3> BuildNodeCoordsAtFrame(FeResults results, int stepId, int incId, bool useDisp)
    {
        int[] nids = results.Mesh.Nodes.Keys.ToArray();
        float[]? u1 = null, u2 = null, u3 = null;
        if (useDisp)
        {
            var f1 = results.GetFieldData("DISP", "U1", stepId, incId, true);
            var f2 = results.GetFieldData("DISP", "U2", stepId, incId, true);
            var f3 = results.GetFieldData("DISP", "U3", stepId, incId, true);
            if (f1 != null && f2 != null && f3 != null)
            {
                u1 = results.GetValues(f1, nids);
                u2 = results.GetValues(f2, nids);
                u3 = results.GetValues(f3, nids);
            }
        }
        var map = new Dictionary<int, Vector3>(nids.Length);
        for (int i = 0; i < nids.Length; i++)
        {
            var n = results.Mesh.Nodes[nids[i]];
            map[nids[i]] = new Vector3(
                (float)(n.X + (u1 != null ? u1[i] : 0.0)),
                (float)(n.Y + (u2 != null ? u2[i] : 0.0)),
                (float)(n.Z + (u3 != null ? u3[i] : 0.0)));
        }
        return map;
    }

    private static (double Volume, double FieldIntegral) IntegrateSolidElement(FeElement element,
        Dictionary<int, Vector3> coords, Dictionary<int, double>? scalar)
    {
        int[] n = element.NodeIds;
        int[][] tets = element switch
        {
            LinearTetraElement or ParabolicTetraElement => [[n[0], n[1], n[2], n[3]]],
            LinearWedgeElement or ParabolicWedgeElement =>
            [
                [n[0], n[1], n[2], n[3]],
                [n[1], n[2], n[3], n[4]],
                [n[2], n[3], n[4], n[5]]
            ],
            LinearHexaElement or ParabolicHexaElement =>
            [
                [n[0], n[1], n[3], n[4]],
                [n[1], n[2], n[3], n[6]],
                [n[1], n[4], n[5], n[6]],
                [n[3], n[4], n[6], n[7]],
                [n[1], n[3], n[4], n[6]]
            ],
            _ => throw new NotSupportedException($"Volume integration is not supported for element type '{element.GetType().Name}'.")
        };

        double vol = 0.0, fInt = 0.0;
        foreach (var t in tets)
        {
            Vector3 p0 = coords[t[0]], p1 = coords[t[1]], p2 = coords[t[2]], p3 = coords[t[3]];
            double tv = Math.Abs(Vector3.Dot(p1 - p0, Vector3.Cross(p2 - p0, p3 - p0))) / 6.0;
            vol += tv;
            if (scalar != null)
            {
                double avg = 0.25 * (scalar[t[0]] + scalar[t[1]] + scalar[t[2]] + scalar[t[3]]);
                fInt += avg * tv;
            }
        }
        return (vol, fInt);
    }

    private static (double Area, double FieldIntegral) IntegrateFace(int[] faceNodes,
        Dictionary<int, Vector3> coords, Dictionary<int, double>? scalar)
    {
        int[][] tris = faceNodes.Length switch
        {
            3 or 6 => [[faceNodes[0], faceNodes[1], faceNodes[2]]],
            4 or 8 => [[faceNodes[0], faceNodes[1], faceNodes[2]], [faceNodes[0], faceNodes[2], faceNodes[3]]],
            _ => throw new NotSupportedException($"Unsupported face node count {faceNodes.Length}.")
        };
        double area = 0.0, fInt = 0.0;
        foreach (var tri in tris)
        {
            Vector3 p0 = coords[tri[0]], p1 = coords[tri[1]], p2 = coords[tri[2]];
            double ta = 0.5 * Vector3.Cross(p1 - p0, p2 - p0).Length();
            area += ta;
            if (scalar != null)
            {
                double avg = (scalar[tri[0]] + scalar[tri[1]] + scalar[tri[2]]) / 3.0;
                fInt += avg * ta;
            }
        }
        return (area, fInt);
    }

    private static int[] ResolveNodeIdsForRegion(FeMesh mesh, string regionType, string? regionName, int[]? selIds, out string? canonicalName)
    {
        canonicalName = null;
        if (string.Equals(regionType, "NodeSetName", StringComparison.OrdinalIgnoreCase))
        {
            canonicalName = mesh.NodeSets.Keys.FirstOrDefault(k => string.Equals(k, regionName, StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException($"Node set '{regionName}' does not exist in the result mesh.");
            int[] ids = mesh.NodeSets[canonicalName].Labels.Where(mesh.Nodes.ContainsKey).Distinct().ToArray();
            if (ids.Length == 0) throw new ArgumentException($"Node set '{canonicalName}' contains no mesh nodes.");
            return ids;
        }
        if (string.Equals(regionType, "SurfaceName", StringComparison.OrdinalIgnoreCase))
        {
            canonicalName = mesh.Surfaces.Keys.FirstOrDefault(k => string.Equals(k, regionName, StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException($"Surface '{regionName}' does not exist in the result mesh.");
            var surf = mesh.Surfaces[canonicalName];
            int[] ids = (surf.NodeSetName != null && mesh.NodeSets.TryGetValue(surf.NodeSetName, out var ns))
                ? ns.Labels.Where(mesh.Nodes.ContainsKey).Distinct().ToArray()
                : ResolveSurfaceFaces(mesh, canonicalName)
                    .SelectMany(f => mesh.Elements[f.ElemId].GetNodeIdsFromFaceName(f.Face))
                    .Distinct().ToArray();
            if (ids.Length == 0) throw new ArgumentException($"Surface '{canonicalName}' contains no mesh nodes.");
            return ids;
        }
        if (string.Equals(regionType, "Selection", StringComparison.OrdinalIgnoreCase))
        {
            if (selIds == null || selIds.Length == 0)
                throw new ArgumentException("Selection requires at least one node ID.");
            if (selIds.Any(id => !mesh.Nodes.ContainsKey(id)))
                throw new ArgumentException("Selection references a node ID not present in the result mesh.");
            return selIds;
        }
        throw new ArgumentException($"Unsupported regionType '{regionType}'.");
    }

    private static int[] ResolveVolumeElements(FeMesh mesh, string regionType, string? regionName, int[]? selIds, out string? canonicalName)
    {
        canonicalName = null;
        int[] ids;
        if (string.Equals(regionType, "ElementSetName", StringComparison.OrdinalIgnoreCase))
        {
            canonicalName = mesh.ElementSets.Keys.FirstOrDefault(k => string.Equals(k, regionName, StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException($"Element set '{regionName}' does not exist in the result mesh.");
            ids = mesh.ElementSets[canonicalName].Labels.Where(mesh.Elements.ContainsKey).Distinct().ToArray();
        }
        else if (string.Equals(regionType, "PartName", StringComparison.OrdinalIgnoreCase))
        {
            canonicalName = mesh.Parts.Keys.FirstOrDefault(k => string.Equals(k, regionName, StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException($"Part '{regionName}' does not exist in the result mesh.");
            ids = mesh.Parts[canonicalName].Labels.Where(mesh.Elements.ContainsKey).Distinct().ToArray();
        }
        else if (string.Equals(regionType, "Selection", StringComparison.OrdinalIgnoreCase))
        {
            if (selIds == null || selIds.Length == 0)
                throw new ArgumentException("Selection requires at least one solid element ID.");
            if (selIds.Any(id => !mesh.Elements.ContainsKey(id)))
                throw new ArgumentException("Selection references an element ID not present in the result mesh.");
            ids = selIds;
        }
        else throw new ArgumentException($"Unsupported volume regionType '{regionType}'.");

        if (ids.Length == 0 || ids.Any(id => mesh.Elements[id] is not (LinearTetraElement or ParabolicTetraElement or LinearWedgeElement or ParabolicWedgeElement or LinearHexaElement or ParabolicHexaElement)))
            throw new ArgumentException("Volume integration requires a non-empty set of 3D solid elements.");
        return ids;
    }

    private static (int ElemId, FeFaceName Face)[] ResolveSurfaceFaces(FeMesh mesh, string surfaceName)
    {
        string canonical = mesh.Surfaces.Keys.FirstOrDefault(k => string.Equals(k, surfaceName, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"Surface '{surfaceName}' does not exist in the result mesh.");
        var surf = mesh.Surfaces[canonical];
        var faces = new List<(int, FeFaceName)>();
        if (surf.ElementFaces != null)
        {
            foreach (var kv in surf.ElementFaces)
            {
                if (mesh.ElementSets.TryGetValue(kv.Value, out var es))
                    foreach (int eid in es.Labels)
                        if (mesh.Elements.ContainsKey(eid)) faces.Add((eid, kv.Key));
            }
        }
        if (faces.Count == 0)
            throw new ArgumentException($"Surface '{canonical}' has no element faces available for integration.");
        return faces.ToArray();
    }

    private static void EnsureHistoryNameAvailable(ReopenedStaticProject project, PostProcessingState state,
        string name, string? ignoreName)
    {
        if (state.DerivedHistories.Any(d =>
            !string.Equals(d.Name, ignoreName, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException($"A derived history named '{name}' already exists.");
        if (project.Dat is { Length: > 0 })
        {
            var raw = BuildCombinedHistories(project, null, PostProcessingState.Empty, out _, out _, out _);
            if (raw.Sets.Keys.Any(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException($"History name '{name}' collides with a raw DAT history set.");
        }
    }

    private static string GenerateUniqueHistoryName(ReopenedStaticProject project, PostProcessingState state, string baseName)
    {
        for (int i = 1; i <= 999; i++)
        {
            string candidate = $"{baseName}-{i}";
            try { EnsureHistoryNameAvailable(project, state, candidate, null); return candidate; }
            catch { }
        }
        throw new InvalidOperationException("Unable to allocate a unique copy name.");
    }

    private static void VerifyDerivedHistoryState(ReopenedStaticProject project, PostProcessingState state, string focusName)
    {
        DetectDerivedHistoryCycles(state.DerivedHistories);
        _ = BuildCombinedHistories(project, null, state, out _, out var statuses, out _);
        var focused = statuses.FirstOrDefault(s => string.Equals(s.Name, focusName, StringComparison.OrdinalIgnoreCase));
        if (focused == null || !focused.Valid)
            throw new ArgumentException(focused?.Error ?? $"Derived history '{focusName}' failed validation.");
    }

    private static string[] GetDerivedHistoryParents(DerivedHistoryDefinition def)
    {
        var parents = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.Equals(def.Kind, "from_equation", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(def.Equation))
        {
            foreach (Match m in HistoryParamRegex.Matches(def.Equation))
                parents.Add(m.Groups[1].Value);
        }
        if (def.Sources != null)
            foreach (var s in def.Sources) parents.Add(s.Set);
        if (def.Source != null) parents.Add(def.Source.Set);
        if (def.XSource != null) parents.Add(def.XSource.Set);
        if (def.YSource != null) parents.Add(def.YSource.Set);
        return parents.ToArray();
    }

    private static void DetectDerivedHistoryCycles(DerivedHistoryDefinition[] defs)
    {
        var map = defs.ToDictionary(d => d.Name, StringComparer.OrdinalIgnoreCase);
        var visit = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        void Dfs(string name)
        {
            if (visit.TryGetValue(name, out int st))
            {
                if (st == 1) throw new ArgumentException($"Cyclic derived history dependency detected involving '{name}'.");
                return;
            }
            visit[name] = 1;
            if (map.TryGetValue(name, out var def))
                foreach (string p in GetDerivedHistoryParents(def))
                    if (map.ContainsKey(p)) Dfs(p);
            visit[name] = 2;
        }
        foreach (var def in defs) Dfs(def.Name);
    }

    private static DerivedHistoryDefinition[] OrderDerivedHistories(DerivedHistoryDefinition[] defs)
    {
        var map = defs.ToDictionary(d => d.Name, StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ordered = new List<DerivedHistoryDefinition>(defs.Length);
        void Dfs(string name)
        {
            if (!visited.Add(name)) return;
            if (!map.TryGetValue(name, out var def)) return;
            foreach (string p in GetDerivedHistoryParents(def))
                if (map.ContainsKey(p)) Dfs(p);
            ordered.Add(def);
        }
        foreach (var def in defs) Dfs(def.Name);
        return ordered.ToArray();
    }

    private static PostProcessingState RewriteDerivedHistoryReferences(PostProcessingState state, string oldName, string newName)
    {
        var eqRegex = new Regex($@"\b{Regex.Escape(oldName)}\.", RegexOptions.IgnoreCase);
        HistorySourceRef? RewriteRef(HistorySourceRef? r) =>
            r != null && string.Equals(r.Set, oldName, StringComparison.OrdinalIgnoreCase) ? r with { Set = newName } : r;

        var next = state.DerivedHistories.Select(dh => dh with
        {
            Equation = !string.IsNullOrWhiteSpace(dh.Equation) ? eqRegex.Replace(dh.Equation, newName + ".") : dh.Equation,
            Sources = dh.Sources?.Select(s => RewriteRef(s)!).ToArray(),
            Source = RewriteRef(dh.Source),
            XSource = RewriteRef(dh.XSource),
            YSource = RewriteRef(dh.YSource)
        }).ToArray();
        return state with { DerivedHistories = next };
    }

    private static int FindDerivedHistoryIndex(DerivedHistoryDefinition[] list, string name)
        => Array.FindIndex(list, d => string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase));

    // =========================================================================
    // 5. RESULT TRANSFORMATIONS (Symmetry, LinearPattern, CircularPattern)
    // =========================================================================

    public static ResultTransformationDefinition ValidateTransformation(ResultTransformationDefinition def)
    {
        ValidateName(def.Name, "name");
        string kind = (def.Kind ?? "").Trim().ToLowerInvariant() switch
        {
            "symmetry" => "Symmetry",
            "linearpattern" or "linear_pattern" or "linear" => "LinearPattern",
            "circularpattern" or "circular_pattern" or "circular" => "CircularPattern",
            _ => throw new ArgumentException($"Unsupported transformation kind '{def.Kind}'. Expected Symmetry, LinearPattern, or CircularPattern.")
        };
        if (kind == "Symmetry")
        {
            RequireFiniteVec3(def.Point, "point");
            var n = RequireFiniteVec3(def.Normal, "normal");
            if (n.Length() < 1e-12) throw new ArgumentException("Symmetry plane normal must be non-zero.");
            return new ResultTransformationDefinition(def.Name, kind, def.Visible,
                Point: def.Point!.ToArray(), Normal: def.Normal!.ToArray());
        }
        if (kind == "LinearPattern")
        {
            var p1 = RequireFiniteVec3(def.StartPoint, "startPoint");
            var p2 = RequireFiniteVec3(def.EndPoint, "endPoint");
            if ((p2 - p1).Length() < 1e-12) throw new ArgumentException("Linear pattern start and end points must differ.");
            int count = def.NumberOfItems ?? 2;
            if (count < 2 || count > 64) throw new ArgumentException("Linear pattern numberOfItems must be between 2 and 64.");
            return new ResultTransformationDefinition(def.Name, kind, def.Visible,
                StartPoint: def.StartPoint!.ToArray(), EndPoint: def.EndPoint!.ToArray(), NumberOfItems: count);
        }
        // CircularPattern
        var a1 = RequireFiniteVec3(def.AxisPoint1, "axisPoint1");
        var a2 = RequireFiniteVec3(def.AxisPoint2, "axisPoint2");
        if ((a2 - a1).Length() < 1e-12) throw new ArgumentException("Circular pattern axis points must differ.");
        double angle = def.AngleDeg ?? 0;
        if (!double.IsFinite(angle) || Math.Abs(angle) < 1e-9 || Math.Abs(angle) > 360.0)
            throw new ArgumentException("Circular pattern angleDeg must be non-zero and within ±360°.");
        int cCount = def.NumberOfItems ?? 2;
        if (cCount < 2 || cCount > 64) throw new ArgumentException("Circular pattern numberOfItems must be between 2 and 64.");
        return new ResultTransformationDefinition(def.Name, kind, def.Visible,
            AxisPoint1: def.AxisPoint1!.ToArray(), AxisPoint2: def.AxisPoint2!.ToArray(),
            AngleDeg: angle, NumberOfItems: cCount);
    }

    public static TransformationMatrixResult[] BuildTransformations(ResultTransformationDefinition[] defs)
    {
        var results = new List<TransformationMatrixResult>(defs.Length);
        foreach (var def in defs)
        {
            var matrices = new List<double[]>();
            if (string.Equals(def.Kind, "Symmetry", StringComparison.OrdinalIgnoreCase))
            {
                var p = RequireFiniteVec3(def.Point, "point");
                var n = Vector3.Normalize(RequireFiniteVec3(def.Normal, "normal"));
                // Householder reflection: x' = x - 2*((x - p)·n)*n = (I - 2 n n^T) x + 2*(p·n)*n
                double pn2 = 2.0 * (p.X * n.X + p.Y * n.Y + p.Z * n.Z);
                matrices.Add([
                    1 - 2 * n.X * n.X, -2 * n.X * n.Y, -2 * n.X * n.Z, pn2 * n.X,
                    -2 * n.Y * n.X, 1 - 2 * n.Y * n.Y, -2 * n.Y * n.Z, pn2 * n.Y,
                    -2 * n.Z * n.X, -2 * n.Z * n.Y, 1 - 2 * n.Z * n.Z, pn2 * n.Z,
                    0, 0, 0, 1
                ]);
            }
            else if (string.Equals(def.Kind, "LinearPattern", StringComparison.OrdinalIgnoreCase))
            {
                var p1 = RequireFiniteVec3(def.StartPoint, "startPoint");
                var p2 = RequireFiniteVec3(def.EndPoint, "endPoint");
                var delta = p2 - p1;
                int count = Math.Clamp(def.NumberOfItems ?? 2, 2, 64);
                for (int k = 1; k < count; k++)
                {
                    matrices.Add([
                        1, 0, 0, delta.X * k,
                        0, 1, 0, delta.Y * k,
                        0, 0, 1, delta.Z * k,
                        0, 0, 0, 1
                    ]);
                }
            }
            else if (string.Equals(def.Kind, "CircularPattern", StringComparison.OrdinalIgnoreCase))
            {
                var a1 = RequireFiniteVec3(def.AxisPoint1, "axisPoint1");
                var a2 = RequireFiniteVec3(def.AxisPoint2, "axisPoint2");
                var u = Vector3.Normalize(a2 - a1);
                int count = Math.Clamp(def.NumberOfItems ?? 2, 2, 64);
                double stepRad = (def.AngleDeg ?? 90.0) * Math.PI / 180.0;
                for (int k = 1; k < count; k++)
                {
                    double theta = stepRad * k;
                    double c = Math.Cos(theta), s = Math.Sin(theta), t = 1.0 - c;
                    double r00 = t * u.X * u.X + c,         r01 = t * u.X * u.Y - s * u.Z, r02 = t * u.X * u.Z + s * u.Y;
                    double r10 = t * u.X * u.Y + s * u.Z,   r11 = t * u.Y * u.Y + c,       r12 = t * u.Y * u.Z - s * u.X;
                    double r20 = t * u.X * u.Z - s * u.Y,   r21 = t * u.Y * u.Z + s * u.X, r22 = t * u.Z * u.Z + c;
                    double tx = a1.X - (r00 * a1.X + r01 * a1.Y + r02 * a1.Z);
                    double ty = a1.Y - (r10 * a1.X + r11 * a1.Y + r12 * a1.Z);
                    double tz = a1.Z - (r20 * a1.X + r21 * a1.Y + r22 * a1.Z);
                    matrices.Add([
                        r00, r01, r02, tx,
                        r10, r11, r12, ty,
                        r20, r21, r22, tz,
                        0, 0, 0, 1
                    ]);
                }
            }
            results.Add(new TransformationMatrixResult(def.Name, def.Kind, def.Visible, matrices.ToArray()));
        }
        return results.ToArray();
    }

    // =========================================================================
    // 6. EXPLODED VIEW COMPUTATION (M09-T03 — matches Test_Api_View_Exploded.py)
    // =========================================================================

    public static ExplodedViewResult ComputeExplodedView(FeMesh mesh, ExplodedViewRequest req)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(req);

        if (!double.IsFinite(req.ScaleFactor) || req.ScaleFactor < 0.0 || req.ScaleFactor > 1.0)
            throw new ArgumentException("Exploded view scaleFactor must be between 0 and 1.");

        string method = (req.Method ?? "AssemblyCenter").Trim().ToLowerInvariant() switch
        {
            "assemblycenter" => "AssemblyCenter",
            "centerpoint" => "CenterPoint",
            "disassembly" => "Disassembly",
            _ => throw new ArgumentException($"Unknown exploded view method '{req.Method}'. Expected AssemblyCenter, CenterPoint, or Disassembly.")
        };

        if (!double.IsFinite(req.Magnification) || req.Magnification < 1.0)
            throw new ArgumentException("Exploded view magnification must be at least 1.");
        if (method == "Disassembly" && req.Magnification > 10.0)
            throw new ArgumentException("Disassembly magnification must be at most 10.");
        if (method == "AssemblyCenter" && req.Magnification > 25.0)
            throw new ArgumentException("AssemblyCenter magnification must be at most 25.");

        string axes = (req.Axes ?? "XYZ").Trim().ToUpperInvariant();
        if (axes is not ("XYZ" or "X" or "Y" or "Z" or "XY" or "XZ" or "YZ"))
            throw new ArgumentException($"Unknown exploded view axes '{req.Axes}'. Expected XYZ, X, Y, Z, XY, XZ, or YZ.");

        if (req.Tolerance.HasValue && (!double.IsFinite(req.Tolerance.Value) || req.Tolerance.Value < 0))
            throw new ArgumentException("Exploded view tolerance must be non-negative.");
        if (method != "Disassembly" && req.StepByStep.HasValue)
            throw new ArgumentException($"Argument 'stepByStep' is only supported by the Disassembly method, not '{method}'.");
        if (method == "CenterPoint" && req.Tolerance.HasValue)
            throw new ArgumentException("Argument 'tolerance' is not supported by the CenterPoint method.");
        if (method != "CenterPoint" && req.Center != null)
            throw new ArgumentException($"Argument 'center' is only supported by the CenterPoint method, not '{method}'.");

        Vector3 origin = Vector3.Zero;
        if (method == "CenterPoint")
        {
            if (req.Center == null || req.Center.Length != 3 || req.Center.Any(v => !double.IsFinite(v)))
                throw new ArgumentException("CenterPoint method requires a finite 3-coordinate 'center' [x, y, z].");
            origin = new Vector3((float)req.Center[0], (float)req.Center[1], (float)req.Center[2]);
        }

        var partBoxes = new List<(string Name, Vector3 Min, Vector3 Max, Vector3 Center)>();
        Vector3 globalMin = new(float.PositiveInfinity), globalMax = new(float.NegativeInfinity);
        foreach (var kv in mesh.Parts)
        {
            Vector3 pMin = new(float.PositiveInfinity), pMax = new(float.NegativeInfinity);
            foreach (int nid in kv.Value.NodeLabels)
            {
                if (!mesh.Nodes.TryGetValue(nid, out var n)) continue;
                var pt = new Vector3((float)n.X, (float)n.Y, (float)n.Z);
                pMin = Vector3.Min(pMin, pt);
                pMax = Vector3.Max(pMax, pt);
            }
            if (float.IsFinite(pMin.X))
            {
                partBoxes.Add((kv.Key, pMin, pMax, 0.5f * (pMin + pMax)));
                globalMin = Vector3.Min(globalMin, pMin);
                globalMax = Vector3.Max(globalMax, pMax);
            }
        }
        if (partBoxes.Count == 0 || req.ScaleFactor == 0.0)
        {
            return new ExplodedViewResult(false, method, req.ScaleFactor, req.Magnification, axes,
                partBoxes.Select(p => new ExplodedPartOffset(p.Name, 0, 0, 0)).ToArray());
        }

        Vector3 assemblyCenter = 0.5f * (globalMin + globalMax);
        Vector3 refCenter = method == "CenterPoint" ? origin : assemblyCenter;
        bool useX = axes.Contains('X'), useY = axes.Contains('Y'), useZ = axes.Contains('Z');

        var offsets = new List<ExplodedPartOffset>(partBoxes.Count);
        if (method == "Disassembly")
        {
            // Radial/ordered layer spread scaled by global bounding span
            Vector3 span = globalMax - globalMin;
            double diag = Math.Max(span.Length(), 1e-6);
            var ordered = partBoxes
                .Select((p, idx) => (p, dist: Vector3.Distance(p.Center, assemblyCenter), idx))
                .OrderBy(item => item.dist).ToArray();
            for (int rank = 0; rank < ordered.Length; rank++)
            {
                var p = ordered[rank].p;
                Vector3 dir = p.Center - assemblyCenter;
                if (dir.Length() < 1e-6f)
                {
                    // Deterministic fallback direction when part center coincides with assembly center
                    dir = new Vector3(rank == 0 ? 0f : (rank % 2 == 0 ? 1f : -1f), 0f, 0f);
                }
                else dir = Vector3.Normalize(dir);
                double step = req.ScaleFactor * (req.Magnification - 1.0) * (0.25 * diag) * (rank + 1) / Math.Max(1, ordered.Length);
                offsets.Add(new ExplodedPartOffset(
                    p.Name,
                    useX ? dir.X * step : 0.0,
                    useY ? dir.Y * step : 0.0,
                    useZ ? dir.Z * step : 0.0));
            }
        }
        else
        {
            double factor = req.ScaleFactor * (req.Magnification - 1.0);
            foreach (var p in partBoxes)
            {
                Vector3 delta = p.Center - refCenter;
                offsets.Add(new ExplodedPartOffset(
                    p.Name,
                    useX ? delta.X * factor : 0.0,
                    useY ? delta.Y * factor : 0.0,
                    useZ ? delta.Z * factor : 0.0));
            }
        }

        bool active = offsets.Any(o => Math.Abs(o.Dx) + Math.Abs(o.Dy) + Math.Abs(o.Dz) > 1e-12);
        return new ExplodedViewResult(active, method, req.ScaleFactor, req.Magnification, axes, offsets.ToArray());
    }

    // =========================================================================
    // 7. ANNOTATIONS & VIEW SETTINGS (M09-T03)
    // =========================================================================

    public static ResolvedAnnotation[] ResolveAnnotations(ReopenedStaticProject project, PostProcessingState? state,
        ResultField selected, double deformationScale)
    {
        var effective = PostProcessingState.Normalize(state ?? project.PostProcessing);
        var values = ProjectResults.Values(project, selected, displacement: true, postProcessing: effective);
        var fp = ProjectResults.Fingerprint(values, selected);
        var results = HydrateResults(project, effective, out _, out _);

        var list = new List<ResolvedAnnotation>();
        ResolvedAnnotation MakeAnnotation(string id, string name, string kind, int nodeId, string text, bool visible, double[]? offset)
        {
            float val = values.Values.TryGetValue(nodeId, out float s) ? s : float.NaN;
            var node = results.Mesh.Nodes[nodeId];
            double dx = node.X, dy = node.Y, dz = node.Z;
            if (values.Displacements != null && values.Displacements.TryGetValue(nodeId, out var u))
            {
                dx += deformationScale * u.X;
                dy += deformationScale * u.Y;
                dz += deformationScale * u.Z;
            }
            return new ResolvedAnnotation(id, name, kind, nodeId, text, val, values.Units,
                node.X, node.Y, node.Z, dx, dy, dz, visible, offset);
        }

        if (effective.ViewSettings.ShowMinMaxAnnotations && fp.ValueCount > 0)
        {
            if (fp.MaximumNodeId > 0 && results.Mesh.Nodes.ContainsKey(fp.MaximumNodeId))
                list.Add(MakeAnnotation("__max", "Max", "max", fp.MaximumNodeId,
                    $"Max: {FormatScalar(fp.Maximum)} {fp.Units} (#{fp.MaximumNodeId})", true, [16, -24]));
            if (fp.MinimumNodeId > 0 && results.Mesh.Nodes.ContainsKey(fp.MinimumNodeId))
                list.Add(MakeAnnotation("__min", "Min", "min", fp.MinimumNodeId,
                    $"Min: {FormatScalar(fp.Minimum)} {fp.Units} (#{fp.MinimumNodeId})", true, [16, 24]));
        }

        foreach (var ann in effective.Annotations)
        {
            if (!results.Mesh.Nodes.ContainsKey(ann.NodeId)) continue;
            float val = values.Values.TryGetValue(ann.NodeId, out float s) ? s : float.NaN;
            string rendered = string.IsNullOrWhiteSpace(ann.Text)
                ? $"{ann.Name}: {FormatScalar(val)} {values.Units} (#{ann.NodeId})"
                : $"{ann.Text}\n{FormatScalar(val)} {values.Units} (#{ann.NodeId})";
            list.Add(MakeAnnotation(ann.Id, ann.Name, "node", ann.NodeId, rendered, ann.Visible, ann.Offset));
        }

        return list.ToArray();
    }

    public static ResultViewSettings ValidateViewSettings(ResultViewSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        string plotMode = SupportedPlotModes.FirstOrDefault(m => string.Equals(m, settings.PlotMode, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"Unsupported plot mode '{settings.PlotMode}'. Expected ColorContours, Deformed, or Undeformed.");
        string colorMap = SupportedColorMaps.FirstOrDefault(c => string.Equals(c, settings.ColorMap, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"Unsupported color map '{settings.ColorMap}'.");
        if (!settings.LegendAuto)
        {
            if (!settings.LegendMin.HasValue || !settings.LegendMax.HasValue ||
                !double.IsFinite(settings.LegendMin.Value) || !double.IsFinite(settings.LegendMax.Value) ||
                settings.LegendMin.Value >= settings.LegendMax.Value)
                throw new ArgumentException("Custom legend range requires finite minimum < maximum.");
        }
        int steps = Math.Clamp(settings.LegendSteps <= 0 ? 12 : settings.LegendSteps, 2, 64);
        SectionPlaneSettings? section = null;
        if (settings.SectionPlane != null)
        {
            RequireFiniteVec3(settings.SectionPlane.Point, "sectionPlane.point");
            var n = RequireFiniteVec3(settings.SectionPlane.Normal, "sectionPlane.normal");
            if (n.Length() < 1e-12) throw new ArgumentException("Section plane normal must be non-zero.");
            section = new SectionPlaneSettings(settings.SectionPlane.Enabled,
                settings.SectionPlane.Point.ToArray(), settings.SectionPlane.Normal.ToArray());
        }
        return new ResultViewSettings(plotMode, colorMap, settings.LegendAuto,
            settings.LegendAuto ? null : settings.LegendMin,
            settings.LegendAuto ? null : settings.LegendMax,
            steps, settings.ShowUndeformedOverlay, settings.ShowMinMaxAnnotations,
            settings.TransformationsVisible, section);
    }

    public static PostProcessingOverview BuildOverview(ReopenedStaticProject project, PostProcessingState? state)
    {
        var effective = PostProcessingState.Normalize(state ?? project.PostProcessing);
        DerivedFieldStatus[] fieldStatuses = [];
        bool hasComplex = false;
        FeResults? hydrated = null;
        if (project.Frd != null || project.BinaryResults != null)
        {
            hydrated = HydrateResults(project, effective, out fieldStatuses, out hasComplex);
        }
        else if (effective.DerivedFields.Length > 0)
        {
            fieldStatuses = effective.DerivedFields
                .Select(d => new DerivedFieldStatus(d.Name, d.Kind, false, "No results attached.", [], d)).ToArray();
        }

        _ = BuildCombinedHistories(project, hydrated, effective, out _, out var historyStatuses, out _);
        var transforms = BuildTransformations(effective.Transformations);
        var complexStatus = new ComplexResultStatus(hasComplex, effective.Complex.Type, effective.Complex.AngleDeg, ComplexResultTypes);

        return new PostProcessingOverview(
            complexStatus, fieldStatuses, historyStatuses, effective.HistoryJournal,
            effective.Annotations, transforms, effective.ViewSettings);
    }

    private static Vector3 RequireFiniteVec3(double[]? arr, string name)
    {
        if (arr == null || arr.Length != 3 || arr.Any(v => !double.IsFinite(v)))
            throw new ArgumentException($"Argument '{name}' must be a finite 3-element vector [x, y, z].");
        return new Vector3((float)arr[0], (float)arr[1], (float)arr[2]);
    }

    private static string FormatScalar(float v)
    {
        if (float.IsNaN(v)) return "NaN";
        if (v == 0) return "0";
        double abs = Math.Abs(v);
        return abs >= 1e5 || abs < 1e-3
            ? v.ToString("0.####E+0", CultureInfo.InvariantCulture)
            : v.ToString("G6", CultureInfo.InvariantCulture);
    }
}
