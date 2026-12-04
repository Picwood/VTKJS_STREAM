using CaeGlobals;
using CaeMesh;
using CaeModel;
using Mustelem.Persistence;

namespace Mustelem.Application;

public sealed record CoordinateSystemSettings(string Name, string Type,
    double X1, double Y1, double Z1,
    double X2, double Y2, double Z2,
    double X3, double Y3, double Z3);

public sealed record CoordinateSystemSummary(string Name, string Type, bool Active,
    double X1, double Y1, double Z1,
    double X2, double Y2, double Z2,
    double X3, double Y3, double Z3,
    string[] Dependents);

/// <summary>Cartesian and Cylindrical 3D local coordinate systems persisted in PMA and exported via *Transform.</summary>
public static class ProjectCoordinateSystems
{
    public static CoordinateSystemSummary[] List(string path) => List(StaticProjectArchive.Open(path).Model);

    public static CoordinateSystemSummary[] List(FeModel model)
    {
        var references = CollectReferences(model);
        return model.Mesh.CoordinateSystems.Values.Select(cs => new CoordinateSystemSummary(
            cs.Name,
            cs.Type.ToString(),
            cs.Active,
            cs.X1.Value, cs.Y1.Value, cs.Z1.Value,
            cs.X2.Value, cs.Y2.Value, cs.Z2.Value,
            cs.X3.Value, cs.Y3.Value, cs.Z3.Value,
            (references.GetValueOrDefault(cs.Name) ?? []).Select(item => item.Description).Distinct().ToArray()
        )).ToArray();
    }

    public static void AddCopy(string source, string destination, CoordinateSystemSettings settings)
    {
        var project = Editable(source);
        var model = project.Model;
        if (model.Mesh.CoordinateSystems.Count >= 1000)
            throw new NotSupportedException("At most 1000 coordinate systems are supported.");
        var cs = Build(settings, active: true);
        EnsureUnique(model.Mesh, cs.Name);
        model.Mesh.CoordinateSystems.Add(cs.Name, cs);
        ProjectEdits.SaveNew(destination, project);
    }

    public static void SaveCopy(string source, string destination, string oldName, CoordinateSystemSettings settings)
    {
        var project = Editable(source);
        var model = project.Model;
        var previous = Find(model.Mesh, oldName);
        var replacement = Build(settings, active: previous.Active);
        EnsureUnique(model.Mesh, replacement.Name, previous.Name);
        var uses = CollectReferences(model).GetValueOrDefault(previous.Name) ?? [];
        model.Mesh.CoordinateSystems.Replace(previous.Name, replacement.Name, replacement);
        foreach (var use in uses) use.Rename(replacement.Name);
        ProjectEdits.SaveNew(destination, project);
    }

    public static void RenameCopy(string source, string destination, string oldName, string newName)
    {
        var project = Editable(source);
        var model = project.Model;
        var previous = Find(model.Mesh, oldName);
        ValidateName(newName);
        EnsureUnique(model.Mesh, newName, previous.Name);
        var uses = CollectReferences(model).GetValueOrDefault(previous.Name) ?? [];
        previous.Name = newName;
        model.Mesh.CoordinateSystems.Replace(oldName, newName, previous);
        foreach (var use in uses) use.Rename(newName);
        ProjectEdits.SaveNew(destination, project);
    }

    public static void SetActiveCopy(string source, string destination, string name, bool active)
    {
        var project = Editable(source);
        var cs = Find(project.Model.Mesh, name);
        cs.Active = active;
        ProjectEdits.SaveNew(destination, project);
    }

    public static void RemoveCopy(string source, string destination, string name)
    {
        var project = Editable(source);
        var model = project.Model;
        var cs = Find(model.Mesh, name);
        var uses = CollectReferences(model).GetValueOrDefault(cs.Name) ?? [];
        if (uses.Count != 0)
            throw new NotSupportedException("Reassign these definitions before removing the coordinate system: " +
                string.Join("; ", uses.Select(item => item.Description).Distinct().Take(10)));
        model.Mesh.CoordinateSystems.Remove(cs.Name);
        ProjectEdits.SaveNew(destination, project);
    }

    private static CoordinateSystem Build(CoordinateSystemSettings settings, bool active)
    {
        ValidateName(settings.Name);
        string typeText = (settings.Type ?? "").Trim();
        CoordinateSystemTypeEnum type = typeText.ToUpperInvariant() switch
        {
            "RECTANGULAR" or "CARTESIAN" => CoordinateSystemTypeEnum.Rectangular,
            "CYLINDRICAL" => CoordinateSystemTypeEnum.Cylindrical,
            _ => throw new ArgumentException("Choose Rectangular (Cartesian) or Cylindrical coordinate system.")
        };
        double[] values = [settings.X1, settings.Y1, settings.Z1, settings.X2, settings.Y2, settings.Z2, settings.X3, settings.Y3, settings.Z3];
        if (values.Any(v => !double.IsFinite(v)))
            throw new ArgumentException("Coordinate system points must be finite numbers.");
        var cs = new CoordinateSystem(settings.Name, twoD: false)
        {
            Active = active,
            Type = type,
            X1 = new EquationContainer(typeof(StringLengthConverter), settings.X1),
            Y1 = new EquationContainer(typeof(StringLengthConverter), settings.Y1),
            Z1 = new EquationContainer(typeof(StringLengthConverter), settings.Z1),
            X2 = new EquationContainer(typeof(StringLengthConverter), settings.X2),
            Y2 = new EquationContainer(typeof(StringLengthConverter), settings.Y2),
            Z2 = new EquationContainer(typeof(StringLengthConverter), settings.Z2),
            X3 = new EquationContainer(typeof(StringLengthConverter), settings.X3),
            Y3 = new EquationContainer(typeof(StringLengthConverter), settings.Y3),
            Z3 = new EquationContainer(typeof(StringLengthConverter), settings.Z3),
        };
        if (!cs.IsProperlyDefined(out string error))
            throw new ArgumentException(string.IsNullOrWhiteSpace(error)
                ? "Origin, X-axis point and XY-plane point must define a valid non-collinear basis."
                : error);
        return cs;
    }

    private static void ValidateName(string name)
    {
        ProjectRegionReferences.ValidateName(name);
        if (!NamedClass.CheckName(name, null))
            throw new ArgumentException("Enter a valid coordinate-system name.");
        if (name.Equals(CoordinateSystem.DefaultCoordinateSystemName, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"The name '{CoordinateSystem.DefaultCoordinateSystemName}' is reserved.");
    }

    private static void EnsureUnique(FeMesh mesh, string name, string? except = null)
    {
        if (except != null && except.Equals(name, StringComparison.OrdinalIgnoreCase)) return;
        if (mesh.CoordinateSystems.Keys.Any(existing => existing.Equals(name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Coordinate-system names must be unique, ignoring case.");
    }

    private static CoordinateSystem Find(FeMesh mesh, string name) =>
        mesh.CoordinateSystems.Values.SingleOrDefault(cs => cs.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException("Select an existing coordinate system.");

    private static ReopenedStaticProject Editable(string source)
    {
        var project = StaticProjectArchive.Open(source);
        if (project.Model.CalculixUserKeywords?.Count > 0)
            throw new NotSupportedException("Coordinate-system editing is unavailable while positional CalculiX user keywords are present.");
        return project;
    }

    private sealed record CsReference(string Description, Action<string> Rename);

    private static Dictionary<string, List<CsReference>> CollectReferences(FeModel model)
    {
        var refs = new Dictionary<string, List<CsReference>>(StringComparer.OrdinalIgnoreCase);
        void Add(string? name, string description, Action<string> rename)
        {
            if (string.IsNullOrWhiteSpace(name) || name == CoordinateSystem.DefaultCoordinateSystemName) return;
            if (!refs.TryGetValue(name, out var list)) refs[name] = list = [];
            list.Add(new(description, rename));
        }
        foreach (var step in model.StepCollection.StepsList)
        {
            foreach (var bc in step.BoundaryConditions.Values)
                Add(bc.CoordinateSystemName, $"{step.Name} / BC: {bc.Name}", next => bc.CoordinateSystemName = next);
            foreach (var load in step.Loads.Values)
                Add(load.CoordinateSystemName, $"{step.Name} / Load: {load.Name}", next => load.CoordinateSystemName = next);
        }
        return refs;
    }
}
