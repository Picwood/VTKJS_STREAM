using CaeGlobals;
using CaeMesh;
using CaeModel;
using Mustelem.Persistence;

namespace Mustelem.Application;

public sealed record ReferencePointSummary(string Name, double X, double Y, double Z, bool Active, string[] Dependents);
public sealed record ReferencePointSettings(string Name, double X, double Y, double Z);

/// <summary>Creates, edits, renames and removes coordinate-defined 3D reference points with reference integrity.</summary>
public static class ProjectReferencePoints
{
    public static ReferencePointSummary[] List(string path) => List(StaticProjectArchive.Open(path).Model);

    public static ReferencePointSummary[] List(FeModel model)
    {
        var dependents = CollectDependents(model);
        return model.Mesh.ReferencePoints.Values.Select(point => new ReferencePointSummary(
            point.Name, point.X.Value, point.Y.Value, point.Z.Value, point.Active,
            dependents.TryGetValue(point.Name, out var list) ? list.Select(item => item.Description).Distinct().ToArray() : [])).ToArray();
    }

    public static void AddCopy(string source, string destination, ReferencePointSettings settings)
    {
        Validate(settings);
        var project = Editable(source);
        var mesh = project.Model.Mesh;
        Unique(mesh, settings.Name);
        var point = new FeReferencePoint(settings.Name, settings.X, settings.Y, settings.Z) { Active = true };
        mesh.ReferencePoints.Add(point.Name, point);
        ProjectEdits.SaveNew(destination, project);
    }

    public static void SaveCopy(string source, string destination, string oldName, ReferencePointSettings settings)
    {
        Validate(settings);
        var project = Editable(source);
        var mesh = project.Model.Mesh;
        var point = Find(mesh, oldName);
        Unique(mesh, settings.Name, point.Name);
        string previousName = point.Name;
        point.Name = settings.Name;
        point.X.SetEquationFromValue(settings.X);
        point.Y.SetEquationFromValue(settings.Y);
        point.Z.SetEquationFromValue(settings.Z);
        if (previousName != settings.Name)
        {
            mesh.ReferencePoints.Replace(previousName, settings.Name, point);
            RenameDependents(project.Model, previousName, settings.Name);
        }
        ProjectEdits.SaveNew(destination, project);
    }

    public static void RenameCopy(string source, string destination, string oldName, string newName)
    {
        ValidateName(newName);
        var project = Editable(source);
        var mesh = project.Model.Mesh;
        var point = Find(mesh, oldName);
        Unique(mesh, newName, point.Name);
        string previousName = point.Name;
        if (previousName == newName) throw new ArgumentException("Choose a different reference-point name.", nameof(newName));
        point.Name = newName;
        mesh.ReferencePoints.Replace(previousName, newName, point);
        RenameDependents(project.Model, previousName, newName);
        ProjectEdits.SaveNew(destination, project);
    }

    public static void RemoveCopy(string source, string destination, string name)
    {
        var project = Editable(source);
        var mesh = project.Model.Mesh;
        var point = Find(mesh, name);
        var dependents = CollectDependents(project.Model);
        if (dependents.TryGetValue(point.Name, out var uses) && uses.Count > 0)
            throw new NotSupportedException("Reassign these definitions before removing the reference point: " +
                string.Join("; ", uses.Select(item => item.Description).Distinct().Take(10)));
        mesh.ReferencePoints.Remove(point.Name);
        ProjectEdits.SaveNew(destination, project);
    }

    private sealed record RefUse(string Description, Action<string> Rename);

    private static Dictionary<string, List<RefUse>> CollectDependents(FeModel model)
    {
        var map = new Dictionary<string, List<RefUse>>(StringComparer.OrdinalIgnoreCase);
        void Add(string? name, string description, Action<string> rename)
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            if (!map.TryGetValue(name, out var list)) map[name] = list = [];
            list.Add(new(description, rename));
        }
        foreach (var constraint in model.Constraints.Values)
            if (constraint is RigidBody body)
                Add(body.ReferencePointName, "Rigid body: " + body.Name, next => body.ReferencePointName = next);
        foreach (var step in model.StepCollection.StepsList)
        {
            foreach (var bc in step.BoundaryConditions.Values)
                if (bc.RegionType == RegionTypeEnum.ReferencePointName)
                    Add(bc.RegionName, step.Name + " / BC: " + bc.Name, next => bc.RegionName = next);
            foreach (var load in step.Loads.Values)
                if (load.RegionType == RegionTypeEnum.ReferencePointName)
                    Add(load.RegionName, step.Name + " / Load: " + load.Name, next => load.RegionName = next);
            foreach (var output in step.HistoryOutputs.Values)
                if (output.RegionType == RegionTypeEnum.ReferencePointName)
                    Add(output.RegionName, step.Name + " / History output: " + output.Name, next => output.RegionName = next);
        }
        return map;
    }

    private static void RenameDependents(FeModel model, string oldName, string newName)
    {
        if (CollectDependents(model).TryGetValue(oldName, out var uses))
            foreach (var use in uses) use.Rename(newName);
    }

    private static ReopenedStaticProject Editable(string source)
    {
        var project = StaticProjectArchive.Open(source);
        if (project.Model.CalculixUserKeywords?.Count > 0)
            throw new NotSupportedException("Reference-point editing is unavailable while custom CalculiX keywords may contain untracked references.");
        return project;
    }

    private static FeReferencePoint Find(FeMesh mesh, string name) =>
        mesh.ReferencePoints.TryGetValue(name, out var point)
            ? point
            : throw new ArgumentException("Select an existing reference point.");

    private static void Validate(ReferencePointSettings settings)
    {
        ValidateName(settings.Name);
        if (!double.IsFinite(settings.X) || !double.IsFinite(settings.Y) || !double.IsFinite(settings.Z))
            throw new ArgumentOutOfRangeException(nameof(settings), "Reference-point coordinates must be finite numbers.");
    }

    private static void ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name != name.Trim() || name.Length > 128 || !NamedClass.CheckName(name, null))
            throw new ArgumentException("Enter a valid reference-point name without surrounding whitespace.");
    }

    private static void Unique(FeMesh mesh, string name, string? except = null)
    {
        if (mesh.ReferencePoints.Keys.Any(existing => existing != except && existing.Equals(name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Reference-point names must be unique, ignoring case.");
    }
}
