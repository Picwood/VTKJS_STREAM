using System.Globalization;
using System.Text;
using System.Xml;
using CaeGlobals;
using CaeMesh;
using CaeModel;
using Mustelem.Persistence;

namespace Mustelem.Application;

public sealed record LaminaMaterialSummary(
    string Name,
    bool Active,
    double E1,
    double E2,
    double Nu12,
    double G12,
    double G13,
    double G23,
    double Nu23,
    double? Density);

public sealed record CompositeStrengthSummary(
    string MaterialName,
    double Xt,
    double Xc,
    double Yt,
    double Yc,
    double S12,
    double S23,
    double F12);

public sealed record ParameterSummary(
    string Name,
    string Equation,
    double Value,
    bool IsEquation);

public sealed record CompositeLayerInput(
    string MaterialName,
    string Thickness,
    string Angle);

public sealed record CompositeLayerSummary(
    string MaterialName,
    string ThicknessEquation,
    double Thickness,
    string AngleEquation,
    double AngleDeg);

public sealed record ShellSectionSummary(
    string Name,
    bool Active,
    string MaterialName,
    string RegionType,
    string RegionName,
    string ThicknessEquation,
    double Thickness,
    string OffsetEquation,
    double Offset,
    string AngleEquation,
    double AngleDeg,
    int ElementCount,
    bool Valid,
    string? Error);

public sealed record CompositeSectionSummary(
    string Name,
    bool Active,
    string MaterialName,
    string RegionType,
    string RegionName,
    bool Symmetric,
    string OffsetEquation,
    double Offset,
    double TotalThickness,
    int SolverLayerCount,
    CompositeLayerSummary[] Layers,
    int ElementCount,
    bool Valid,
    string? Error);

public sealed record MaterialOrientationSummary(
    string Name,
    bool Active,
    string RegionType,
    string RegionName,
    string CoordinateSystemName,
    string ReferenceAxis,
    string RotationAngleEquation,
    double RotationAngleDeg,
    int SymbolDensity,
    int ElementCount,
    bool Valid,
    string? Error);

public sealed record ShellPartElementTypeSummary(
    string PartName,
    bool Active,
    int ElementCount,
    double SurfaceArea,
    string LinearTriaType,
    string ParabolicTriaType,
    string LinearQuadType,
    string ParabolicQuadType,
    double? Mass,
    string[] MassWarnings);

public sealed record OrientationGlyphTriad(
    int ElementId,
    string OrientationName,
    double[] Origin,
    double[] Axis1,
    double[] Axis2,
    double[] Normal,
    double CharacteristicLength);

public sealed record GuiOnlyCompositeCommand(
    string CommandId,
    string Label,
    string Status,
    string Notes);

public sealed record DiscreteZoneSummary(
    int StackingPointId,
    string ElementSetName,
    string SectionName,
    string OrientationName,
    string CoordinateSystemName,
    int ElementCount,
    int LayerCount,
    double TotalThickness,
    double[] ReferenceDirection);

public sealed record DiscreteOrientationImportReport(
    string UnitsLength,
    string UnitsAngle,
    double[] GlobalRosette,
    int TotalShellElementsMapped,
    DiscreteZoneSummary[] Zones,
    string[] Warnings);

public sealed record CompositeOverview(
    bool HasShellMesh,
    LaminaMaterialSummary[] LaminaMaterials,
    CompositeStrengthSummary[] CompositeStrengths,
    ParameterSummary[] Parameters,
    ShellSectionSummary[] ShellSections,
    CompositeSectionSummary[] CompositeSections,
    MaterialOrientationSummary[] MaterialOrientations,
    ShellPartElementTypeSummary[] ShellParts,
    string[] AvailableMaterials,
    string[] AvailableCoordinateSystems,
    SectionRegion[] ShellRegions,
    GuiOnlyCompositeCommand[] GuiOnlyCommands);

/// <summary>
/// M10 composite modeling & material-orientation service: orthotropic ElasticLamina, CompositeStrength,
/// model parameters + batch regeneration, ShellSection / CompositeShellSection with exact sandwich mass,
/// MaterialOrientation lifecycle + 3D fiber direction glyphs, and DiscreteOrientations XML layup mapping.
/// </summary>
public static class ProjectComposites
{
    public static readonly GuiOnlyCompositeCommand[] GuiOnlyInventory =
    [
        new("discrete-orientations-xml", "Import Discrete Orientations XML", "implemented_web",
            "Parses <DiscreteOrientations> XML via DiscreteOrientationsXmlReader and maps nearest <StackingPoint> layup zones and MaterialRefDir / GlobalRosette orientations onto shell elements."),
        new("composite-layup-editor", "Interactive Ply-Stack / Sandwich Builder", "implemented_web",
            "Authors parametric [thickness, material, angle] layups with Symmetric mirroring, Offset, S8R/S6 enforcement, live sandwich mass & missing-density warnings, and 3D fiber glyphs."),
        new("acp-hdf5-drape-import", "ANSYS ACP / HDF5 Drape & Ply-Drop Import", "deferred_gui_only",
            "Desktop HDF5 / ACP composite drape table import requires native HDF5 bindings and interactive ply-drop mesh remapping not yet ported to web."),
        new("catia-cpd-cad-projection", "CATIA CPD / CAD Rosette Surface Projection", "deferred_gui_only",
            "Direct CAD rosette projection onto NURBS surfaces depends on desktop CAD/OCC rosette transfer workflows not exposed in the portable kernel.")
    ];

    public static CompositeOverview ReadOverview(string path)
        => ReadOverview(StaticProjectArchive.Open(path).Model);

    public static CompositeOverview ReadOverview(FeModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        lock (StaticModelMetadata.EquationLock)
        {
            if (model.Parameters.Values.Count > 0) model.UpdateNCalcParameters();

            bool hasShellMesh = model.Mesh.Elements.Values.Any(e => e is FeElement2D);

            var laminae = new List<LaminaMaterialSummary>();
            var strengths = new List<CompositeStrengthSummary>();
            foreach (var mat in model.Materials.Values)
            {
                var densityProp = mat.Properties.OfType<Density>().SingleOrDefault();
                double? rho = densityProp != null && densityProp.DensityTemp.Length > 0
                    ? densityProp.DensityTemp[0][0].Value
                    : null;
                if (mat.Properties.OfType<ElasticLamina>().SingleOrDefault() is { } lamina &&
                    lamina.LaminaConstantsTemp.Length > 0)
                {
                    var r = lamina.LaminaConstantsTemp[0];
                    laminae.Add(new LaminaMaterialSummary(
                        mat.Name, mat.Active,
                        r[ElasticLamina.YoungsModulus1Id].Value,
                        r[ElasticLamina.YoungsModulus2Id].Value,
                        r[ElasticLamina.PoissonsRatio12Id].Value,
                        r[ElasticLamina.ShearModulus12Id].Value,
                        r[ElasticLamina.ShearModulus13Id].Value,
                        r[ElasticLamina.ShearModulus23Id].Value,
                        lamina.GetPoissonsRatio23(0),
                        rho));
                }
                if (mat.Properties.OfType<CompositeStrength>().SingleOrDefault() is { } cs)
                {
                    strengths.Add(new CompositeStrengthSummary(
                        mat.Name,
                        cs.TensileStrength1.Value,
                        cs.CompressiveStrength1.Value,
                        cs.TensileStrength2.Value,
                        cs.CompressiveStrength2.Value,
                        cs.ShearStrength12.Value,
                        cs.ShearStrength23.Value,
                        cs.TsaiWuCoefficient.Value));
                }
            }

            var parameters = model.Parameters.Values
                .Select(p => new ParameterSummary(
                    p.Name,
                    p.Equation.IsEquation() ? p.Equation.String : p.Value.ToString("G15", CultureInfo.InvariantCulture),
                    p.Value,
                    p.Equation.IsEquation()))
                .ToArray();

            var shellSections = new List<ShellSectionSummary>();
            var compositeSections = new List<CompositeSectionSummary>();
            foreach (var section in model.Sections.Values)
            {
                if (section is CompositeShellSection css)
                {
                    int[] elemIds = TryResolveShellElementIds(model, css.RegionType, css.RegionName, out string? regionErr);
                    string? err = regionErr;
                    if (err == null)
                    {
                        var mats = css.GetMaterialNames();
                        if (mats.Count == 0 || mats.Any(m => !model.Materials.ContainsKey(m)))
                            err = "One or more composite layer materials are missing.";
                        else if (model.GetCompositeShellElementTypeError(elemIds) is { } typeErr)
                            err = typeErr;
                    }
                    var layers = css.Layers.Select(l => new CompositeLayerSummary(
                        l.MaterialName,
                        l.Thickness.IsEquation() ? l.Thickness.String : l.Thickness.Value.ToString("G15", CultureInfo.InvariantCulture),
                        l.Thickness.Value,
                        l.Angle.IsEquation() ? l.Angle.String : l.Angle.Value.ToString("G15", CultureInfo.InvariantCulture),
                        l.Angle.Value)).ToArray();
                    compositeSections.Add(new CompositeSectionSummary(
                        css.Name, css.Active, css.MaterialName ?? (layers.Length > 0 ? layers[0].MaterialName : ""),
                        css.RegionType.ToString(), css.RegionName,
                        css.Symmetric,
                        css.Offset.IsEquation() ? css.Offset.String : css.Offset.Value.ToString("G15", CultureInfo.InvariantCulture),
                        css.Offset.Value,
                        css.GetTotalThickness(),
                        css.GetSolverLayers().Count,
                        layers,
                        elemIds.Length,
                        err == null,
                        err));
                }
                else if (section is ShellSection sh)
                {
                    int[] elemIds = TryResolveShellElementIds(model, sh.RegionType, sh.RegionName, out string? regionErr);
                    string? err = regionErr;
                    if (err == null && (string.IsNullOrEmpty(sh.MaterialName) || !model.Materials.ContainsKey(sh.MaterialName)))
                        err = "Assigned material is missing.";
                    shellSections.Add(new ShellSectionSummary(
                        sh.Name, sh.Active, sh.MaterialName ?? "",
                        sh.RegionType.ToString(), sh.RegionName,
                        sh.Thickness.IsEquation() ? sh.Thickness.String : sh.Thickness.Value.ToString("G15", CultureInfo.InvariantCulture),
                        sh.Thickness.Value,
                        sh.Offset.IsEquation() ? sh.Offset.String : sh.Offset.Value.ToString("G15", CultureInfo.InvariantCulture),
                        sh.Offset.Value,
                        sh.Angle.IsEquation() ? sh.Angle.String : sh.Angle.Value.ToString("G15", CultureInfo.InvariantCulture),
                        sh.Angle.Value,
                        elemIds.Length,
                        err == null,
                        err));
                }
            }

            var orientations = new List<MaterialOrientationSummary>();
            foreach (var o in model.MaterialOrientations.Values)
            {
                int[] elemIds = TryResolveShellElementIds(model, o.RegionType, o.RegionName, out string? err);
                if (err == null &&
                    o.CoordinateSystemName != CoordinateSystem.DefaultCoordinateSystemName &&
                    !model.Mesh.CoordinateSystems.ContainsKey(o.CoordinateSystemName))
                    err = $"Coordinate system '{o.CoordinateSystemName}' does not exist.";
                orientations.Add(new MaterialOrientationSummary(
                    o.Name, o.Active, o.RegionType.ToString(), o.RegionName,
                    o.CoordinateSystemName, o.ReferenceAxis.ToString(),
                    o.RotationAngle.IsEquation() ? o.RotationAngle.String : o.RotationAngle.Value.ToString("G15", CultureInfo.InvariantCulture),
                    o.RotationAngle.Value,
                    o.SymbolDensity,
                    elemIds.Length,
                    err == null,
                    err));
            }

            var shellParts = new List<ShellPartElementTypeSummary>();
            foreach (var part in model.Mesh.Parts.Values.OfType<MeshPart>().Where(p => p.PartType == PartType.Shell))
            {
                double area = ComputeShellElementsArea(model.Mesh, part.Labels);
                double? mass = EvaluatePartMass(model, part.Name, out string[] massWarnings);
                shellParts.Add(new ShellPartElementTypeSummary(
                    part.Name, part.Active, part.Labels.Length, area,
                    part.LinearTriaType.ToString(), part.ParabolicTriaType.ToString(),
                    part.LinearQuadType.ToString(), part.ParabolicQuadType.ToString(),
                    mass, massWarnings));
            }

            var shellRegions = new List<SectionRegion>();
            foreach (var part in model.Mesh.Parts.Values.Where(p => p.PartType == PartType.Shell))
                shellRegions.Add(new SectionRegion(part.Name, RegionTypeEnum.PartName.ToString(), part.Labels.Length));
            foreach (var set in model.Mesh.ElementSets.Values.Where(s => !s.Internal))
            {
                int[] ids = TryResolveShellElementIds(model, RegionTypeEnum.ElementSetName, set.Name, out string? rErr);
                if (rErr == null && ids.Length > 0)
                    shellRegions.Add(new SectionRegion(set.Name, RegionTypeEnum.ElementSetName.ToString(), ids.Length));
            }

            var coordSystems = new[] { CoordinateSystem.DefaultCoordinateSystemName }
                .Concat(model.Mesh.CoordinateSystems.Keys)
                .ToArray();

            return new CompositeOverview(
                hasShellMesh,
                laminae.ToArray(),
                strengths.ToArray(),
                parameters,
                shellSections.ToArray(),
                compositeSections.ToArray(),
                orientations.ToArray(),
                shellParts.ToArray(),
                model.Materials.Keys.ToArray(),
                coordSystems,
                shellRegions.ToArray(),
                GuiOnlyInventory);
        }
    }

    // =========================================================================
    // 1. EXACT SHELL / COMPOSITE SANDWICH MASS EVALUATION
    // =========================================================================

    public static double? EvaluatePartMass(FeModel model, string partName, out string[] warnings)
    {
        ArgumentNullException.ThrowIfNull(model);
        var warnList = new List<string>();
        if (!model.Mesh.Parts.TryGetValue(partName, out var part) || part.PartType != PartType.Shell)
        {
            warnings = [];
            return null;
        }

        lock (StaticModelMetadata.EquationLock)
        {
            if (model.Parameters.Values.Count > 0) model.UpdateNCalcParameters();
            model.GetSectionAssignments(out var elementIdSectionId, out var sections);

            double totalMass = 0;
            int weighedElements = 0;
            var missingWarnings = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (int elemId in part.Labels)
            {
                if (!model.Mesh.Elements.TryGetValue(elemId, out var elem) || elem is not FeElement2D shellElem)
                    continue;
                if (!elementIdSectionId.TryGetValue(elemId, out int secIdx) || secIdx < 0)
                    continue;

                var section = sections[secIdx];
                double area = shellElem.GetArea(FeFaceName.S2, model.Mesh.Nodes);
                if (!double.IsFinite(area) || area <= 0) continue;

                if (section is CompositeShellSection css)
                {
                    var layers = css.GetSolverLayers();
                    double massPerArea = 0;
                    bool missingDensity = false;
                    foreach (var layer in layers)
                    {
                        if (!TryGetMaterialDensity(model, layer.MaterialName, out double rho))
                        {
                            missingDensity = true;
                            missingWarnings.Add($"Material '{layer.MaterialName}' in composite section '{css.Name}' has no density defined.");
                        }
                        else
                        {
                            massPerArea += layer.Thickness.Value * rho;
                        }
                    }
                    if (!missingDensity)
                    {
                        totalMass += area * massPerArea;
                        weighedElements++;
                    }
                }
                else if (section is ShellSection sh)
                {
                    if (!TryGetMaterialDensity(model, sh.MaterialName, out double rho))
                    {
                        missingWarnings.Add($"Material '{sh.MaterialName}' in shell section '{sh.Name}' has no density defined.");
                    }
                    else
                    {
                        totalMass += area * sh.Thickness.Value * rho;
                        weighedElements++;
                    }
                }
            }

            warnList.AddRange(missingWarnings.Order(StringComparer.Ordinal));
            warnings = warnList.ToArray();
            return weighedElements > 0 && warnList.Count == 0 ? totalMass : null;
        }
    }

    private static bool TryGetMaterialDensity(FeModel model, string? materialName, out double density)
    {
        density = 0;
        if (string.IsNullOrWhiteSpace(materialName) || !model.Materials.TryGetValue(materialName, out var mat))
            return false;
        var prop = mat.Properties.OfType<Density>().SingleOrDefault();
        if (prop == null || prop.DensityTemp.Length == 0) return false;
        double val = prop.DensityTemp[0][0].Value;
        if (!double.IsFinite(val) || val <= 0) return false;
        density = val;
        return true;
    }

    private static double ComputeShellElementsArea(FeMesh mesh, int[] elementIds)
    {
        double area = 0;
        foreach (int id in elementIds)
        {
            if (mesh.Elements.TryGetValue(id, out var el) && el is FeElement2D shell)
            {
                double a = shell.GetArea(FeFaceName.S2, mesh.Nodes);
                if (double.IsFinite(a) && a > 0) area += a;
            }
        }
        return area;
    }

    // =========================================================================
    // 2. ORTHOTROPIC LAMINA & COMPOSITE STRENGTH MATERIALS
    // =========================================================================

    public static void SaveElasticLaminaCopy(string source, string destination, string materialName,
        double e1, double e2, double nu12, double g12, double g13, double g23, double? density = null)
    {
        ValidateName(materialName, "materialName");
        if (density.HasValue && (!double.IsFinite(density.Value) || density.Value <= 0))
            throw new ArgumentException("Density must be finite and positive.", nameof(density));

        var lamina = new ElasticLamina([[e1, e2, nu12, g12, g13, g23, 0d]]);
        lamina.CheckEquations(); // validates positivity, v23 = E2/(2*G23) - 1, and Cholesky positive-definiteness!

        var project = StaticProjectArchive.Open(source);
        var model = project.Model;
        if (model.Materials.TryGetValue(materialName, out var existing))
        {
            existing.Properties.RemoveAll(p => p is Elastic or ElasticLamina);
            existing.Properties.Insert(0, lamina);
            if (density.HasValue)
            {
                existing.Properties.RemoveAll(p => p is Density);
                existing.AddProperty(new Density([[density.Value, 0d]]));
            }
        }
        else
        {
            var created = new Material(materialName);
            created.AddProperty(lamina);
            if (density.HasValue)
                created.AddProperty(new Density([[density.Value, 0d]]));
            model.Materials.Add(created.Name, created);
        }
        ProjectEdits.SaveNew(destination, project);
    }

    public static void SaveCompositeStrengthCopy(string source, string destination, string materialName,
        double xt, double xc, double yt, double yc, double s12, double s23, double f12 = CompositeStrength.DefaultTsaiWuCoefficient)
    {
        var strength = new CompositeStrength(xt, xc, yt, yc, s12, s23, f12);
        strength.CheckEquations();

        var project = StaticProjectArchive.Open(source);
        if (!project.Model.Materials.TryGetValue(materialName, out var material))
            throw new ArgumentException($"Material '{materialName}' does not exist.", nameof(materialName));

        material.Properties.RemoveAll(p => p is CompositeStrength);
        material.AddProperty(strength);
        ProjectEdits.SaveNew(destination, project);
    }

    public static void RemoveCompositeStrengthCopy(string source, string destination, string materialName)
    {
        var project = StaticProjectArchive.Open(source);
        if (!project.Model.Materials.TryGetValue(materialName, out var material))
            throw new ArgumentException($"Material '{materialName}' does not exist.", nameof(materialName));
        if (material.Properties.RemoveAll(p => p is CompositeStrength) == 0)
            throw new ArgumentException($"Material '{materialName}' does not have composite strength properties.", nameof(materialName));
        ProjectEdits.SaveNew(destination, project);
    }

    // =========================================================================
    // 3. MODEL PARAMETERS & BATCH PARAMETER REGENERATION
    // =========================================================================

    public static void AddParameterCopy(string source, string destination, string name, string valueOrEquation)
    {
        ValidateParameterName(name);
        var project = StaticProjectArchive.Open(source);
        var model = project.Model;
        if (model.Parameters.TryGetValue(name, out _))
            throw new ArgumentException($"Parameter '{name}' already exists.");

        lock (StaticModelMetadata.EquationLock)
        {
            model.UpdateNCalcParameters();
            var param = new EquationParameter { Name = name };
            ApplyNumericOrEquation(param.Equation, valueOrEquation, "value");
            model.Parameters.Add(param.Name, param);
            ReevaluateModelEquations(model);
        }
        ProjectEdits.SaveNew(destination, project);
    }

    public static void ReplaceParameterCopy(string source, string destination, string name, string valueOrEquation)
    {
        var project = StaticProjectArchive.Open(source);
        var model = project.Model;
        if (!model.Parameters.TryGetValue(name, out var existing))
            throw new ArgumentException($"Parameter '{name}' does not exist.");

        lock (StaticModelMetadata.EquationLock)
        {
            model.UpdateNCalcParameters();
            var replacement = new EquationParameter { Name = existing.Name };
            ApplyNumericOrEquation(replacement.Equation, valueOrEquation, "value");
            model.Parameters.Replace(existing.Name, replacement);
            ReevaluateModelEquations(model);
        }
        ProjectEdits.SaveNew(destination, project);
    }

    public static void RemoveParameterCopy(string source, string destination, string name)
    {
        var project = StaticProjectArchive.Open(source);
        var model = project.Model;
        if (!model.Parameters.TryGetValue(name, out var existing))
            throw new ArgumentException($"Parameter '{name}' does not exist.");

        lock (StaticModelMetadata.EquationLock)
        {
            model.Parameters.Remove(existing.Name);
            try
            {
                ReevaluateModelEquations(model);
            }
            catch (Exception ex)
            {
                throw new ArgumentException($"Cannot remove parameter '{existing.Name}' because it is still referenced by an equation ({ex.Message}).", ex);
            }
        }
        ProjectEdits.SaveNew(destination, project);
    }

    /// <summary>
    /// Regenerates model parameters from either inline semicolon overrides ("T=0.3; A=-45") or
    /// Mustelem .pmp semicolon table text ("$Name;Value/Equation;Evaluates to\nT;0.3;0.3\n..."),
    /// using invariant culture regardless of host locale.
    /// </summary>
    public static int RegenerateParametersCopy(string source, string destination, string overridesText)
    {
        if (string.IsNullOrWhiteSpace(overridesText))
            throw new ArgumentException("Supply parameter overrides (for example 'T=0.3; A=-45' or .pmp text).");

        var parsed = ParseParameterOverrides(overridesText);
        if (parsed.Count == 0)
            throw new ArgumentException("No valid parameter overrides were found.");

        var project = StaticProjectArchive.Open(source);
        var model = project.Model;
        int updated = 0;

        lock (StaticModelMetadata.EquationLock)
        {
            model.UpdateNCalcParameters();
            foreach (var (paramName, expr) in parsed)
            {
                ValidateParameterName(paramName);
                if (model.Parameters.TryGetValue(paramName, out var existing))
                {
                    var replacement = new EquationParameter { Name = existing.Name };
                    ApplyNumericOrEquation(replacement.Equation, expr, $"parameter '{paramName}'");
                    model.Parameters.Replace(existing.Name, replacement);
                    updated++;
                }
                else
                {
                    var created = new EquationParameter { Name = paramName };
                    ApplyNumericOrEquation(created.Equation, expr, $"parameter '{paramName}'");
                    model.Parameters.Add(created.Name, created);
                    updated++;
                }
                model.UpdateNCalcParameters();
            }
            ReevaluateModelEquations(model);
        }

        ProjectEdits.SaveNew(destination, project);
        return updated;
    }

    private static List<(string Name, string Expr)> ParseParameterOverrides(string text)
    {
        var result = new List<(string Name, string Expr)>();
        var lines = text.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);

        bool looksLikePmp = lines.Any(l => l.TrimStart().StartsWith('$')) ||
            (lines.Length > 1 && lines.All(l => l.TrimStart().StartsWith('$') || l.Split(';').Length >= 2 && !l.Contains('=')));

        if (looksLikePmp)
        {
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith('$') || line.StartsWith('#')) continue;
                var cols = line.Split(';');
                if (cols.Length < 2)
                    throw new ArgumentException($"Invalid .pmp parameter line '{line}'. Expected 'Name;ValueOrEquation'.");
                string pName = cols[0].Trim();
                string pExpr = cols[1].Trim();
                if (string.IsNullOrWhiteSpace(pName) || string.IsNullOrWhiteSpace(pExpr))
                    throw new ArgumentException($"Invalid .pmp parameter line '{line}'.");
                result.Add((pName, pExpr));
            }
            return result;
        }

        // Inline format: "T=0.3; A=-45" (also supports newline-separated key=value pairs)
        foreach (string raw in lines)
        {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith('$')) continue;
            foreach (string token in line.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                string trimmed = token.Trim();
                if (trimmed.Length == 0) continue;
                int eq = trimmed.IndexOf('=');
                if (eq <= 0 || eq == trimmed.Length - 1)
                    throw new ArgumentException($"Cannot parse parameter override '{trimmed}'. Expected 'Name=Value'.");
                string pName = trimmed[..eq].Trim();
                string pExpr = trimmed[(eq + 1)..].Trim();
                result.Add((pName, pExpr));
            }
        }
        return result;
    }

    private static void ReevaluateModelEquations(FeModel model)
    {
        model.UpdateNCalcParameters();
        foreach (var p in model.Parameters.Values)
            p.Equation.CheckEquation();
        model.UpdateNCalcParameters();
        foreach (var s in model.Sections.Values)
            s.CheckEquations();
        foreach (var o in model.MaterialOrientations.Values)
            o.CheckEquations();
    }

    // =========================================================================
    // 4. SHELL ELEMENT TYPES, SHELL SECTIONS & COMPOSITE SHELL SECTIONS
    // =========================================================================

    public static void SetPartShellElementTypeCopy(string source, string destination, string[] partNames,
        string topologyKind, string elementType)
    {
        if (partNames == null || partNames.Length == 0)
            throw new ArgumentException("Select at least one shell part.", nameof(partNames));
        string kind = (topologyKind ?? "").Trim().ToLowerInvariant();
        string type = (elementType ?? "").Trim().ToUpperInvariant();

        var project = StaticProjectArchive.Open(source);
        var model = project.Model;

        foreach (string rawName in partNames)
        {
            if (!model.Mesh.Parts.TryGetValue(rawName, out var basePart) || basePart is not MeshPart part)
                throw new ArgumentException($"Part '{rawName}' does not exist.");
            switch (kind)
            {
                case "linear_tria":
                    part.LinearTriaType = type switch
                    {
                        "S3" => FeElementTypeLinearTria.S3,
                        _ => throw new ArgumentException($"Unsupported linear_tria shell element type '{elementType}'. Expected S3.")
                    };
                    break;
                case "parabolic_tria":
                    part.ParabolicTriaType = type switch
                    {
                        "S6" => FeElementTypeParabolicTria.S6,
                        _ => throw new ArgumentException($"Unsupported parabolic_tria shell element type '{elementType}'. Expected S6.")
                    };
                    break;
                case "linear_quad":
                    part.LinearQuadType = type switch
                    {
                        "S4" => FeElementTypeLinearQuad.S4,
                        "S4R" => FeElementTypeLinearQuad.S4R,
                        _ => throw new ArgumentException($"Unsupported linear_quad shell element type '{elementType}'. Expected S4 or S4R.")
                    };
                    break;
                case "parabolic_quad":
                    part.ParabolicQuadType = type switch
                    {
                        "S8" => FeElementTypeParabolicQuad.S8,
                        "S8R" => FeElementTypeParabolicQuad.S8R,
                        _ => throw new ArgumentException($"Unsupported parabolic_quad shell element type '{elementType}'. Expected S8 or S8R.")
                    };
                    break;
                default:
                    throw new ArgumentException($"Unsupported shell topology kind '{topologyKind}'. Expected linear_tria, parabolic_tria, linear_quad, or parabolic_quad.");
            }
        }

        ProjectEdits.SaveNew(destination, project);
    }

    public static void AddShellSectionCopy(string source, string destination, string name, string materialName,
        RegionTypeEnum regionType, string regionName, string thicknessExpr, string? offsetExpr = null, string? angleExpr = null)
    {
        ValidateName(name, "name");
        var project = StaticProjectArchive.Open(source);
        var model = project.Model;
        EnsureUniqueSectionName(model, name);
        string canonicalMaterial = RequireMaterial(model, materialName, "material_name");
        string canonicalRegion = RequireShellRegion(model, regionType, regionName, out _);

        lock (StaticModelMetadata.EquationLock)
        {
            if (model.Parameters.Values.Count > 0) model.UpdateNCalcParameters();
            var section = new ShellSection(name, canonicalMaterial, canonicalRegion, regionType, 1, false);
            ApplyNumericOrEquation(section.Thickness, thicknessExpr, "thickness");
            if (section.Thickness.Value <= 0)
                throw new ArgumentException("Argument 'thickness' must be greater than 0.");
            if (!string.IsNullOrWhiteSpace(offsetExpr))
                ApplyNumericOrEquation(section.Offset, offsetExpr, "offset");
            if (!string.IsNullOrWhiteSpace(angleExpr))
                ApplyNumericOrEquation(section.Angle, angleExpr, "angle");
            section.CheckEquations();
            model.Sections.Add(section.Name, section);
        }
        ProjectEdits.SaveNew(destination, project);
    }

    public static void ReplaceShellSectionCopy(string source, string destination, string existingName,
        string? newName = null, string? materialName = null, RegionTypeEnum? regionType = null, string? regionName = null,
        string? thicknessExpr = null, string? offsetExpr = null, string? angleExpr = null)
    {
        var project = StaticProjectArchive.Open(source);
        var model = project.Model;
        if (!model.Sections.TryGetValue(existingName, out var existing))
            throw new ArgumentException($"Section '{existingName}' does not exist.");
        if (existing is CompositeShellSection)
            throw new ArgumentException($"Section '{existing.Name}' is made by add_composite_shell and cannot be replaced as a plain shell section.");
        if (existing is not ShellSection current)
            throw new ArgumentException($"Section '{existing.Name}' is not a shell section.");

        string targetName = string.IsNullOrWhiteSpace(newName) ? current.Name : newName;
        ValidateName(targetName, "name");
        EnsureUniqueSectionName(model, targetName, except: current);

        string canonicalMaterial = string.IsNullOrWhiteSpace(materialName)
            ? current.MaterialName
            : RequireMaterial(model, materialName, "material_name");
        RegionTypeEnum targetRegionType = regionType ?? current.RegionType;
        string targetRegionName = string.IsNullOrWhiteSpace(regionName) ? current.RegionName : regionName;
        string canonicalRegion = RequireShellRegion(model, targetRegionType, targetRegionName, out _);

        lock (StaticModelMetadata.EquationLock)
        {
            if (model.Parameters.Values.Count > 0) model.UpdateNCalcParameters();
            var replacement = new ShellSection(targetName, canonicalMaterial, canonicalRegion, targetRegionType, 1, false)
            {
                Active = current.Active,
                Composites = current.Composites
            };
            if (thicknessExpr != null) ApplyNumericOrEquation(replacement.Thickness, thicknessExpr, "thickness");
            else CopyEquation(current.Thickness, replacement.Thickness);
            if (replacement.Thickness.Value <= 0)
                throw new ArgumentException("Argument 'thickness' must be greater than 0.");

            if (offsetExpr != null) ApplyNumericOrEquation(replacement.Offset, offsetExpr, "offset");
            else CopyEquation(current.Offset, replacement.Offset);

            if (angleExpr != null) ApplyNumericOrEquation(replacement.Angle, angleExpr, "angle");
            else CopyEquation(current.Angle, replacement.Angle);

            replacement.CheckEquations();
            model.Sections.Replace(current.Name, replacement.Name, replacement);
        }

        var updatedProject = current.Name == targetName
            ? project
            : project with
            {
                SectionIdentities = project.SectionIdentities.Select(id => id.Name == current.Name ? id with { Name = targetName } : id).ToArray()
            };
        ProjectEdits.SaveNew(destination, updatedProject);
    }

    public static void AddCompositeShellSectionCopy(string source, string destination, string name,
        RegionTypeEnum regionType, string regionName, CompositeLayerInput[] layers,
        bool symmetric = false, string? offsetExpr = null)
    {
        ValidateName(name, "name");
        var project = StaticProjectArchive.Open(source);
        var model = project.Model;
        EnsureUniqueSectionName(model, name);
        string canonicalRegion = RequireShellRegion(model, regionType, regionName, out int[] elementIds);

        if (model.GetCompositeShellElementTypeError(elementIds) is { } typeErr)
            throw new ArgumentException($"Invalid argument 'region': {typeErr}");

        lock (StaticModelMetadata.EquationLock)
        {
            if (model.Parameters.Values.Count > 0) model.UpdateNCalcParameters();
            var builtLayers = BuildCompositeLayers(model, layers);
            var section = new CompositeShellSection(name, canonicalRegion, regionType, builtLayers, false)
            {
                Symmetric = symmetric
            };
            if (!string.IsNullOrWhiteSpace(offsetExpr))
                ApplyNumericOrEquation(section.Offset, offsetExpr, "offset");
            section.CheckEquations();
            model.Sections.Add(section.Name, section);
        }

        ProjectEdits.SaveNew(destination, project);
    }

    public static void ReplaceCompositeShellSectionCopy(string source, string destination, string existingName,
        string? newName = null, RegionTypeEnum? regionType = null, string? regionName = null,
        CompositeLayerInput[]? layers = null, bool? symmetric = null, string? offsetExpr = null)
    {
        var project = StaticProjectArchive.Open(source);
        var model = project.Model;
        if (!model.Sections.TryGetValue(existingName, out var existing))
            throw new ArgumentException($"Section '{existingName}' does not exist.");
        if (existing is not CompositeShellSection current)
            throw new ArgumentException($"Section '{existing.Name}' is not a composite shell section.");

        string targetName = string.IsNullOrWhiteSpace(newName) ? current.Name : newName;
        ValidateName(targetName, "name");
        EnsureUniqueSectionName(model, targetName, except: current);

        RegionTypeEnum targetRegionType = regionType ?? current.RegionType;
        string targetRegionName = string.IsNullOrWhiteSpace(regionName) ? current.RegionName : regionName;
        string canonicalRegion = RequireShellRegion(model, targetRegionType, targetRegionName, out int[] elementIds);
        if (model.GetCompositeShellElementTypeError(elementIds) is { } typeErr)
            throw new ArgumentException($"Invalid argument 'region': {typeErr}");

        lock (StaticModelMetadata.EquationLock)
        {
            if (model.Parameters.Values.Count > 0) model.UpdateNCalcParameters();
            List<CompositeLayer> builtLayers = layers != null
                ? BuildCompositeLayers(model, layers)
                : current.Layers.Select(l =>
                {
                    var clone = new CompositeLayer(l.MaterialName, 1, 0);
                    CopyEquation(l.Thickness, clone.Thickness);
                    CopyEquation(l.Angle, clone.Angle);
                    return clone;
                }).ToList();

            var replacement = new CompositeShellSection(targetName, canonicalRegion, targetRegionType, builtLayers, false)
            {
                Active = current.Active,
                Symmetric = symmetric ?? current.Symmetric
            };
            if (offsetExpr != null) ApplyNumericOrEquation(replacement.Offset, offsetExpr, "offset");
            else CopyEquation(current.Offset, replacement.Offset);

            replacement.CheckEquations();
            model.Sections.Replace(current.Name, replacement.Name, replacement);
        }

        var updatedProject = current.Name == targetName
            ? project
            : project with
            {
                SectionIdentities = project.SectionIdentities.Select(id => id.Name == current.Name ? id with { Name = targetName } : id).ToArray()
            };
        ProjectEdits.SaveNew(destination, updatedProject);
    }

    public static void RemoveSectionCopy(string source, string destination, string sectionName)
    {
        var project = StaticProjectArchive.Open(source);
        if (!project.Model.Sections.TryGetValue(sectionName, out var section))
            throw new ArgumentException($"Section '{sectionName}' does not exist.");
        project.Model.Sections.Remove(section.Name);
        ProjectEdits.SaveNew(destination, project);
    }

    public static void SetSectionActiveCopy(string source, string destination, string sectionName, bool active)
    {
        var project = StaticProjectArchive.Open(source);
        if (!project.Model.Sections.TryGetValue(sectionName, out var section))
            throw new ArgumentException($"Section '{sectionName}' does not exist.");
        section.Active = active;
        ProjectEdits.SaveNew(destination, project);
    }

    private static List<CompositeLayer> BuildCompositeLayers(FeModel model, CompositeLayerInput[]? layers)
    {
        if (layers == null || layers.Length == 0)
            throw new ArgumentException("Argument 'layers' must contain at least one layer.");
        if (layers.Length > 500)
            throw new ArgumentException("Argument 'layers' supports at most 500 layers.");

        var result = new List<CompositeLayer>(layers.Length);
        for (int i = 0; i < layers.Length; i++)
        {
            var item = layers[i] ?? throw new ArgumentException($"Argument 'layers[{i}]' cannot be null.");
            if (string.IsNullOrWhiteSpace(item.MaterialName) || !model.Materials.TryGetValue(item.MaterialName.Trim(), out var mat))
                throw new ArgumentException($"Argument 'layers[{i}]' references unknown material '{item.MaterialName}'.");
            if (string.IsNullOrWhiteSpace(item.Thickness))
                throw new ArgumentException($"Argument 'layers[{i}]' requires a layer thickness.");
            if (string.IsNullOrWhiteSpace(item.Angle))
                throw new ArgumentException($"Argument 'layers[{i}]' requires a layer angle.");

            var layer = new CompositeLayer(mat.Name, 1, 0);
            try
            {
                ApplyNumericOrEquation(layer.Thickness, item.Thickness, $"layers[{i}]");
                if (layer.Thickness.Value <= 0)
                    throw new ArgumentException($"Argument 'layers[{i}]' thickness must be larger than 0.");
                ApplyNumericOrEquation(layer.Angle, item.Angle, $"layers[{i}]");
                layer.CheckEquations();
            }
            catch (ArgumentException) { throw; }
            catch (Exception ex)
            {
                throw new ArgumentException($"Invalid argument 'layers[{i}]': {ex.Message}", ex);
            }
            result.Add(layer);
        }
        return result;
    }

    // =========================================================================
    // 5. MATERIAL ORIENTATIONS & 3D FIBER DIRECTION GLYPHS
    // =========================================================================

    public static void AddOrientationCopy(string source, string destination, string name,
        RegionTypeEnum regionType, string regionName,
        string? coordinateSystemName = null, string? referenceAxis = null,
        string? rotationAngleExpr = null, int? symbolDensity = null)
    {
        ValidateName(name, "name");
        var project = StaticProjectArchive.Open(source);
        var model = project.Model;
        if (model.MaterialOrientations.Keys.Any(k => k.Equals(name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException($"Material orientation '{name}' already exists.");

        string canonicalRegion = RequireShellRegion(model, regionType, regionName, out _);
        string csName = ValidateCoordinateSystem(model, coordinateSystemName);
        var axis = ParseReferenceAxis(referenceAxis ?? "X");
        int density = ValidateSymbolDensity(symbolDensity ?? MaterialOrientation.DefaultSymbolDensity);

        lock (StaticModelMetadata.EquationLock)
        {
            if (model.Parameters.Values.Count > 0) model.UpdateNCalcParameters();
            var orientation = new MaterialOrientation(name, canonicalRegion, regionType)
            {
                CoordinateSystemName = csName,
                ReferenceAxis = axis,
                SymbolDensity = density
            };
            if (!string.IsNullOrWhiteSpace(rotationAngleExpr))
                ApplyNumericOrEquation(orientation.RotationAngle, rotationAngleExpr, "rotation_angle_deg");
            orientation.CheckEquations();
            model.MaterialOrientations.Add(orientation.Name, orientation);
        }
        ProjectEdits.SaveNew(destination, project);
    }

    public static void ReplaceOrientationCopy(string source, string destination, string existingName,
        RegionTypeEnum? regionType = null, string? regionName = null,
        string? coordinateSystemName = null, string? referenceAxis = null,
        string? rotationAngleExpr = null, int? symbolDensity = null)
    {
        var project = StaticProjectArchive.Open(source);
        var model = project.Model;
        if (!model.MaterialOrientations.TryGetValue(existingName, out var current))
            throw new ArgumentException($"Material orientation '{existingName}' does not exist.");

        RegionTypeEnum targetRegionType = regionType ?? current.RegionType;
        string targetRegionName = string.IsNullOrWhiteSpace(regionName) ? current.RegionName : regionName;
        string canonicalRegion = RequireShellRegion(model, targetRegionType, targetRegionName, out _);
        string csName = coordinateSystemName != null
            ? ValidateCoordinateSystem(model, coordinateSystemName)
            : current.CoordinateSystemName;
        var axis = referenceAxis != null ? ParseReferenceAxis(referenceAxis) : current.ReferenceAxis;
        int density = symbolDensity.HasValue ? ValidateSymbolDensity(symbolDensity.Value) : current.SymbolDensity;

        lock (StaticModelMetadata.EquationLock)
        {
            if (model.Parameters.Values.Count > 0) model.UpdateNCalcParameters();
            var replacement = new MaterialOrientation(current.Name, canonicalRegion, targetRegionType)
            {
                Active = current.Active,
                CoordinateSystemName = csName,
                ReferenceAxis = axis,
                SymbolDensity = density
            };
            if (rotationAngleExpr != null)
                ApplyNumericOrEquation(replacement.RotationAngle, rotationAngleExpr, "rotation_angle_deg");
            else
                CopyEquation(current.RotationAngle, replacement.RotationAngle);
            replacement.CheckEquations();
            model.MaterialOrientations.Replace(current.Name, replacement.Name, replacement);
        }
        ProjectEdits.SaveNew(destination, project);
    }

    public static void RenameOrientationCopy(string source, string destination, string oldName, string newName)
    {
        ValidateName(newName, "newName");
        var project = StaticProjectArchive.Open(source);
        var model = project.Model;
        if (!model.MaterialOrientations.TryGetValue(oldName, out var current))
            throw new ArgumentException($"Material orientation '{oldName}' does not exist.");
        if (current.Name.Equals(newName, StringComparison.Ordinal))
            throw new ArgumentException("Choose a different orientation name.");
        if (model.MaterialOrientations.Keys.Any(k => !k.Equals(current.Name, StringComparison.OrdinalIgnoreCase) &&
            k.Equals(newName, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException($"Material orientation '{newName}' already exists.");
        string canonicalOld = current.Name;
        current.Name = newName;
        model.MaterialOrientations.Replace(canonicalOld, newName, current);
        ProjectEdits.SaveNew(destination, project);
    }

    public static void DuplicateOrientationCopy(string source, string destination, string sourceName, string? copyName = null)
    {
        var project = StaticProjectArchive.Open(source);
        var model = project.Model;
        if (!model.MaterialOrientations.TryGetValue(sourceName, out var current))
            throw new ArgumentException($"Material orientation '{sourceName}' does not exist.");

        string targetName = string.IsNullOrWhiteSpace(copyName)
            ? model.MaterialOrientations.GetNextNumberedKey(current.Name)
            : copyName.Trim();
        ValidateName(targetName, "copyName");
        if (model.MaterialOrientations.Keys.Any(k => k.Equals(targetName, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException($"Material orientation '{targetName}' already exists.");

        lock (StaticModelMetadata.EquationLock)
        {
            if (model.Parameters.Values.Count > 0) model.UpdateNCalcParameters();
            var clone = new MaterialOrientation(targetName, current.RegionName, current.RegionType)
            {
                Active = current.Active,
                CoordinateSystemName = current.CoordinateSystemName,
                ReferenceAxis = current.ReferenceAxis,
                SymbolDensity = current.SymbolDensity
            };
            CopyEquation(current.RotationAngle, clone.RotationAngle);
            clone.CheckEquations();
            model.MaterialOrientations.Add(clone.Name, clone);
        }
        ProjectEdits.SaveNew(destination, project);
    }

    public static void SetOrientationActiveCopy(string source, string destination, string name, bool active)
    {
        var project = StaticProjectArchive.Open(source);
        if (!project.Model.MaterialOrientations.TryGetValue(name, out var current))
            throw new ArgumentException($"Material orientation '{name}' does not exist.");
        current.Active = active;
        ProjectEdits.SaveNew(destination, project);
    }

    public static void RemoveOrientationCopy(string source, string destination, string name)
    {
        var project = StaticProjectArchive.Open(source);
        if (!project.Model.MaterialOrientations.TryGetValue(name, out var current))
            throw new ArgumentException($"Material orientation '{name}' does not exist.");
        project.Model.MaterialOrientations.Remove(current.Name);
        ProjectEdits.SaveNew(destination, project);
    }

    /// <summary>
    /// Evaluates 3D material-axis triads (Axis1 = fiber 0° direction, Axis2 = transverse 90° direction,
    /// Normal = shell normal) for oriented shell elements so the browser viewport can display live 3D fiber glyphs.
    /// </summary>
    public static OrientationGlyphTriad[] ComputeOrientationGlyphs(FeModel model, string? orientationName = null, int maxGlyphs = 1200)
    {
        ArgumentNullException.ThrowIfNull(model);
        var glyphs = new List<OrientationGlyphTriad>();

        lock (StaticModelMetadata.EquationLock)
        {
            if (model.Parameters.Values.Count > 0) model.UpdateNCalcParameters();
            var effectiveOrientations = model.GetElementMaterialOrientations();

            // If no explicit MaterialOrientation exists yet, also fall back to composite shell elements so users can see default axes
            var candidates = new List<(int ElementId, MaterialOrientation Orientation, string Label)>();
            if (!string.IsNullOrWhiteSpace(orientationName))
            {
                if (!model.MaterialOrientations.TryGetValue(orientationName, out var specific))
                    return [];
                foreach (int elemId in model.GetElementIdsOfRegion(specific))
                    if (model.Mesh.Elements.TryGetValue(elemId, out var el) && MaterialOrientationCalculator.IsShellElement(el))
                        candidates.Add((elemId, specific, specific.Name));
            }
            else if (effectiveOrientations.Count > 0)
            {
                foreach (var kv in effectiveOrientations.OrderBy(p => p.Key))
                    if (kv.Value.SymbolDensity > 0 && model.Mesh.Elements.TryGetValue(kv.Key, out var el) && MaterialOrientationCalculator.IsShellElement(el))
                        candidates.Add((kv.Key, kv.Value, kv.Value.Name));
            }
            else
            {
                var defaultOrient = new MaterialOrientation("Default", null, RegionTypeEnum.None);
                foreach (var kv in model.Mesh.Elements.OrderBy(p => p.Key))
                    if (MaterialOrientationCalculator.IsShellElement(kv.Value))
                        candidates.Add((kv.Key, defaultOrient, "Default (Global X)"));
            }

            if (candidates.Count == 0) return [];

            // Apply deterministic stride respecting SymbolDensity and maxGlyphs cap
            int effectiveMax = Math.Clamp(maxGlyphs, 1, 5000);
            int step = Math.Max(1, (int)Math.Ceiling((double)candidates.Count / effectiveMax));

            for (int i = 0; i < candidates.Count; i += step)
            {
                var (elemId, orient, label) = candidates[i];
                if (orient.SymbolDensity < 100 && orient.SymbolDensity > 0)
                {
                    int densityStride = Math.Max(1, (int)Math.Round(100.0 / orient.SymbolDensity));
                    if (i % densityStride != 0 && candidates.Count > 16) continue;
                }
                if (!model.Mesh.Elements.TryGetValue(elemId, out var elem)) continue;
                if (orient.CoordinateSystemName != CoordinateSystem.DefaultCoordinateSystemName &&
                    !model.Mesh.CoordinateSystems.ContainsKey(orient.CoordinateSystemName))
                    continue;
                if (!MaterialOrientationCalculator.TryGetShellPointAndNormal(model.Mesh, elem, out var center, out _))
                    continue;
                double[][]? axes = orient.GetElementAxes(model.Mesh, elem, 0, out _);
                if (axes == null) continue;
                _ = elem.GetCG(model.Mesh.Nodes, out double elemSize);
                glyphs.Add(new OrientationGlyphTriad(
                    elemId, label, center, axes[0], axes[1], axes[2],
                    double.IsFinite(elemSize) && elemSize > 0 ? elemSize : 1.0));
            }
        }
        return glyphs.ToArray();
    }

    // =========================================================================
    // 6. M10-T03 DISCRETE ORIENTATIONS XML MODELER / MAPPING IMPORT
    // =========================================================================

    public static DiscreteOrientationImportReport ImportDiscreteOrientationsXmlCopy(
        string source, string destination, string xmlContent,
        RegionTypeEnum regionType, string regionName, string materialName,
        string prefix = "DiscreteZone", bool symmetric = false)
    {
        if (string.IsNullOrWhiteSpace(xmlContent))
            throw new ArgumentException("Discrete orientations XML content cannot be empty.");
        if (xmlContent.Length > 16 * 1024 * 1024)
            throw new ArgumentException("Discrete orientations XML exceeds 16 MiB.");
        if (xmlContent.Contains("<!DOCTYPE", StringComparison.OrdinalIgnoreCase) ||
            xmlContent.Contains("<!ENTITY", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("XML DOCTYPE/ENTITY declarations are refused for security.");

        ValidateName(prefix, "prefix");
        var project = StaticProjectArchive.Open(source);
        var model = project.Model;
        string canonicalMaterial = RequireMaterial(model, materialName, "materialName");
        string canonicalRegion = RequireShellRegion(model, regionType, regionName, out int[] elementIds);
        if (model.GetCompositeShellElementTypeError(elementIds) is { } typeErr)
            throw new ArgumentException($"Invalid argument 'region': {typeErr}");

        string tempFile = Path.Combine(Path.GetTempPath(), "mustelem-discrete-" + Guid.NewGuid().ToString("N") + ".xml");
        DiscreteOrientationsData parsed;
        try
        {
            File.WriteAllText(tempFile, xmlContent, new UTF8Encoding(false));
            parsed = DiscreteOrientationsXmlReader.Read(tempFile);
        }
        catch (XmlException ex)
        {
            throw new InvalidDataException("Invalid discrete orientations XML syntax: " + ex.Message, ex);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }

        double lengthScale = parsed.UnitsLength.Trim().ToLowerInvariant() switch
        {
            "mm" or "millimeter" or "millimeters" => 1.0,
            "m" or "meter" or "meters" => model.UnitSystem.UnitSystemType.ToString().StartsWith("MM_", StringComparison.OrdinalIgnoreCase) ? 1000.0 : 1.0,
            _ => 1.0
        };
        double angleScale = parsed.UnitsAngle.Trim().ToLowerInvariant() switch
        {
            "rad" or "radian" or "radians" => 180.0 / Math.PI,
            _ => 1.0
        };

        var warnings = new List<string>();
        // Map every shell element in the region to its nearest StackingPoint by Euclidean distance from element CG
        var groupedBySp = new Dictionary<int, (StackingPoint Sp, List<int> ElemIds)>();
        foreach (int elemId in elementIds)
        {
            var elem = model.Mesh.Elements[elemId];
            double[] cg = elem.GetCG(model.Mesh.Nodes, out _);
            StackingPoint? nearest = null;
            double bestDist2 = double.PositiveInfinity;
            foreach (var sp in parsed.Points)
            {
                double dx = cg[0] - sp.Position[0] * lengthScale;
                double dy = cg[1] - sp.Position[1] * lengthScale;
                double dz = cg[2] - sp.Position[2] * lengthScale;
                double d2 = dx * dx + dy * dy + dz * dz;
                if (d2 < bestDist2)
                {
                    bestDist2 = d2;
                    nearest = sp;
                }
            }
            if (nearest == null) continue;
            if (!groupedBySp.TryGetValue(nearest.Id, out var bucket))
                groupedBySp[nearest.Id] = bucket = (nearest, new List<int>());
            bucket.ElemIds.Add(elemId);
        }

        var zoneSummaries = new List<DiscreteZoneSummary>();
        lock (StaticModelMetadata.EquationLock)
        {
            if (model.Parameters.Values.Count > 0) model.UpdateNCalcParameters();

            foreach (var (_, (sp, zoneElemIds)) in groupedBySp.OrderBy(kv => kv.Key))
            {
                zoneElemIds.Sort();
                double[] refDir = sp.MaterialRefDir ?? parsed.GlobalRosette;

                string baseName = $"{prefix}_SP{sp.Id}";
                string elsetName = UniqueKey(model.Mesh.ElementSets.Keys, baseName + "_ELSET");
                string csName = UniqueKey(model.Mesh.CoordinateSystems.Keys, baseName + "_CS");
                string orientName = UniqueKey(model.MaterialOrientations.Keys, baseName + "_ORI");
                string secName = UniqueKey(model.Sections.Keys, baseName + "_SEC");

                model.Mesh.ElementSets.Add(elsetName, new FeElementSet(elsetName, zoneElemIds.ToArray()));

                // Build an orthonormal rectangular CS whose X axis equals refDir
                var cs = BuildRectangularCoordinateSystemFromXAxis(csName, sp.Position.Select(v => v * lengthScale).ToArray(), refDir);
                model.Mesh.CoordinateSystems.Add(cs.Name, cs);

                var orientation = new MaterialOrientation(orientName, elsetName, RegionTypeEnum.ElementSetName)
                {
                    CoordinateSystemName = cs.Name,
                    ReferenceAxis = MaterialOrientationAxisEnum.X,
                    SymbolDensity = MaterialOrientation.DefaultSymbolDensity
                };
                orientation.CheckEquations();
                model.MaterialOrientations.Add(orientation.Name, orientation);

                var layers = sp.Layers.Select(l =>
                    new CompositeLayer(canonicalMaterial, l.Thickness * lengthScale, l.Angle * angleScale)).ToList();
                var section = new CompositeShellSection(secName, elsetName, RegionTypeEnum.ElementSetName, layers, false)
                {
                    Symmetric = symmetric
                };
                section.CheckEquations();
                model.Sections.Add(section.Name, section);

                zoneSummaries.Add(new DiscreteZoneSummary(
                    sp.Id, elsetName, secName, orientName, cs.Name,
                    zoneElemIds.Count, section.GetSolverLayers().Count, section.GetTotalThickness(),
                    refDir.ToArray()));
            }
        }

        if (parsed.Points.Count > groupedBySp.Count)
            warnings.Add($"{parsed.Points.Count - groupedBySp.Count} stacking point(s) in XML had no nearest shell element in region '{canonicalRegion}'.");

        ProjectEdits.SaveNew(destination, project);
        return new DiscreteOrientationImportReport(
            parsed.UnitsLength, parsed.UnitsAngle, parsed.GlobalRosette.ToArray(),
            elementIds.Length, zoneSummaries.ToArray(), warnings.ToArray());
    }

    private static CoordinateSystem BuildRectangularCoordinateSystemFromXAxis(string name, double[] origin, double[] xDir)
    {
        double lx = Math.Sqrt(xDir[0] * xDir[0] + xDir[1] * xDir[1] + xDir[2] * xDir[2]);
        double[] ux = [xDir[0] / lx, xDir[1] / lx, xDir[2] / lx];
        // Pick a helper vector not parallel to ux
        double[] helper = Math.Abs(ux[2]) < 0.9 ? [0, 0, 1] : [0, 1, 0];
        // uy = normalize(helper x ux)
        double[] cy = [
            helper[1] * ux[2] - helper[2] * ux[1],
            helper[2] * ux[0] - helper[0] * ux[2],
            helper[0] * ux[1] - helper[1] * ux[0]
        ];
        double ly = Math.Sqrt(cy[0] * cy[0] + cy[1] * cy[1] + cy[2] * cy[2]);
        double[] uy = [cy[0] / ly, cy[1] / ly, cy[2] / ly];

        var cs = new CoordinateSystem(name, false) { Type = CoordinateSystemTypeEnum.Rectangular };
        cs.X1.SetEquationFromValue(origin[0]);
        cs.Y1.SetEquationFromValue(origin[1]);
        cs.Z1.SetEquationFromValue(origin[2]);
        cs.X2.SetEquationFromValue(origin[0] + ux[0]);
        cs.Y2.SetEquationFromValue(origin[1] + ux[1]);
        cs.Z2.SetEquationFromValue(origin[2] + ux[2]);
        cs.X3.SetEquationFromValue(origin[0] + uy[0]);
        cs.Y3.SetEquationFromValue(origin[1] + uy[1]);
        cs.Z3.SetEquationFromValue(origin[2] + uy[2]);
        return cs;
    }

    // =========================================================================
    // HELPERS
    // =========================================================================

    private static string UniqueKey(IEnumerable<string> existing, string desired)
    {
        var set = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);
        if (!set.Contains(desired)) return desired;
        for (int i = 1; i < 10000; i++)
        {
            string candidate = $"{desired}_{i}";
            if (!set.Contains(candidate)) return candidate;
        }
        throw new InvalidOperationException("Unable to allocate unique composite zone identifier.");
    }

    private static void ValidateName(string name, string paramName)
    {
        if (string.IsNullOrWhiteSpace(name) || name != name.Trim() || name.Length > 128 ||
            !NamedClass.CheckName(name, new HashSet<char>()))
            throw new ArgumentException($"Argument '{paramName}' must be a valid name of 1–128 characters without surrounding spaces.", paramName);
    }

    private static void ValidateParameterName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name != name.Trim() || name.Length > 128 ||
            name.Contains('-') || name.Contains(' ') ||
            !(char.IsLetter(name[0]) || name[0] == '_') ||
            name.Any(ch => !(char.IsLetterOrDigit(ch) || ch == '_')))
            throw new ArgumentException($"Invalid parameter name '{name}'. Use letters, digits, and underscores starting with a letter or underscore.");
    }

    private static void EnsureUniqueSectionName(FeModel model, string name, Section? except = null)
    {
        if (model.Sections.Values.Any(s => !ReferenceEquals(s, except) && s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException($"Section '{name}' already exists.");
    }

    private static string RequireMaterial(FeModel model, string materialName, string argName)
    {
        if (string.IsNullOrWhiteSpace(materialName) || !model.Materials.TryGetValue(materialName.Trim(), out var mat))
            throw new ArgumentException($"Argument '{argName}' references unknown material '{materialName}'.");
        return mat.Name;
    }

    private static string ValidateCoordinateSystem(FeModel model, string? coordinateSystemName)
    {
        if (string.IsNullOrWhiteSpace(coordinateSystemName) ||
            coordinateSystemName.Trim().Equals(CoordinateSystem.DefaultCoordinateSystemName, StringComparison.OrdinalIgnoreCase))
            return CoordinateSystem.DefaultCoordinateSystemName;
        string trimmed = coordinateSystemName.Trim();
        var match = model.Mesh.CoordinateSystems.Keys.FirstOrDefault(k => k.Equals(trimmed, StringComparison.OrdinalIgnoreCase));
        if (match == null)
            throw new ArgumentException($"Invalid argument 'coordinate_system_name': coordinate system '{coordinateSystemName}' does not exist.");
        return match;
    }

    private static MaterialOrientationAxisEnum ParseReferenceAxis(string raw)
    {
        return raw.Trim().ToUpperInvariant() switch
        {
            "X" => MaterialOrientationAxisEnum.X,
            "Y" => MaterialOrientationAxisEnum.Y,
            "Z" => MaterialOrientationAxisEnum.Z,
            _ => throw new ArgumentException($"Invalid argument 'reference_axis' '{raw}'. Expected X, Y, or Z.")
        };
    }

    private static int ValidateSymbolDensity(int density)
    {
        if (density is < 0 or > 100)
            throw new ArgumentException($"Invalid argument 'symbol_density' ({density}). Must be an integer between 0 and 100.");
        return density;
    }

    private static string RequireShellRegion(FeModel model, RegionTypeEnum regionType, string regionName, out int[] elementIds)
    {
        elementIds = TryResolveShellElementIds(model, regionType, regionName, out string? error, out string? canonical);
        if (error != null || canonical == null)
            throw new ArgumentException($"Invalid argument 'region': {error ?? "region not found."}");
        return canonical;
    }

    private static int[] TryResolveShellElementIds(FeModel model, RegionTypeEnum regionType, string regionName, out string? error)
        => TryResolveShellElementIds(model, regionType, regionName, out error, out _);

    private static int[] TryResolveShellElementIds(FeModel model, RegionTypeEnum regionType, string regionName, out string? error, out string? canonical)
    {
        error = null;
        canonical = null;
        int[] labels;
        if (regionType == RegionTypeEnum.PartName && model.Mesh.Parts.TryGetValue(regionName, out var part))
        {
            canonical = part.Name;
            labels = part.Labels;
        }
        else if (regionType == RegionTypeEnum.ElementSetName && model.Mesh.ElementSets.TryGetValue(regionName, out var set))
        {
            canonical = set.Name;
            if (set.CreatedFromParts)
            {
                var byId = model.Mesh.Parts.Values.ToDictionary(p => p.PartId);
                if (set.Labels.Any(id => !byId.ContainsKey(id)))
                {
                    error = "The region references a missing mesh part.";
                    return [];
                }
                labels = set.Labels.SelectMany(id => byId[id].Labels).Distinct().ToArray();
            }
            else labels = set.Labels;
        }
        else
        {
            error = $"Region '{regionName}' ({regionType}) does not exist.";
            return [];
        }

        if (labels.Length == 0 || labels.Any(id => !model.Mesh.Elements.TryGetValue(id, out var e) || e is not FeElement2D))
        {
            error = "Region must be a nonempty set of 2D shell elements.";
            return [];
        }
        return labels;
    }

    private static void ApplyNumericOrEquation(EquationContainer container, string rawValue, string argName)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
            throw new ArgumentException($"Argument '{argName}' cannot be empty.");
        string trimmed = rawValue.Trim();
        if (trimmed.StartsWith('='))
        {
            try
            {
                container.SetEquation(trimmed, enableEquationChanged: false);
                double evaluated = container.Value;
                if (!double.IsFinite(evaluated))
                    throw new ArgumentException($"Argument '{argName}' equation '{trimmed}' did not evaluate to a finite value.");
            }
            catch (ArgumentException) { throw; }
            catch (Exception ex)
            {
                throw new ArgumentException($"Invalid argument '{argName}' equation '{trimmed}': {ex.Message}", ex);
            }
        }
        else
        {
            if (!double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) || !double.IsFinite(number))
                throw new ArgumentException($"Invalid argument '{argName}' value '{trimmed}': expected a finite number or '=expression'.");
            try
            {
                container.SetEquationFromValue(number, enableEquationChanged: false);
            }
            catch (Exception ex)
            {
                throw new ArgumentException($"Invalid argument '{argName}': {ex.Message}", ex);
            }
        }
    }

    private static void CopyEquation(EquationContainer source, EquationContainer destination)
    {
        if (source.IsEquation())
            destination.SetEquation(source.String, enableEquationChanged: false);
        else
            destination.SetEquationFromValue(source.Value, enableEquationChanged: false);
    }
}
