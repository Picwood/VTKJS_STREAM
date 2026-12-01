using CaeGlobals;
using CaeMesh;
using CaeModel;
using PrePoMax.Persistence;

namespace PrePoMax.Application;

public sealed record SupportDof(string Mode, double? Value = null);
public sealed record SupportSettings(string Name, string Region, string Kind, SupportDof[]? Dofs = null, string? CoordinateSystem = null);
public sealed record SupportSummary(string Step, string Name, string Kind, string Region, string Amplitude,
    string CoordinateSystem, bool Active, SupportDof[] Dofs, string? EditingError);

/// <summary>Numeric 3D static node-set support editing. Free, fixed and prescribed DOFs remain distinct.</summary>
public static class ProjectSupportEditing
{
    public static SupportSummary[] List(string path) => List(StaticProjectArchive.Open(path).Model);
    public static SupportSummary[] List(FeModel model) => model.StepCollection.StepsList.SelectMany(step =>
        step.BoundaryConditions.Values.Where(bc => bc is FixedBC or DisplacementRotation).Select(bc => new SupportSummary(
            step.Name, bc.Name, bc is FixedBC ? "Fixed" : "DisplacementRotation", bc.RegionName, bc.AmplitudeName,
            bc.CoordinateSystemName, bc.Active, bc is DisplacementRotation rotation ? Components(rotation).Select(value =>
                double.IsNaN(value.Value) ? new SupportDof("Free") : double.IsPositiveInfinity(value.Value) ? new SupportDof("Fixed") :
                new SupportDof("Prescribed", double.IsFinite(value.Value) ? value.Value : null)).ToArray() : [],
            Error(model, step, bc)))).ToArray();

    public static void AddCopy(string source, string destination, string stepName, SupportSettings settings)
    {
        var project = Editable(source);
        var step = Step(project.Model, stepName);
        Unique(step, settings.Name);
        BoundaryCondition bc = settings.Kind switch
        {
            "Fixed" => new FixedBC(settings.Name, settings.Region, RegionTypeEnum.NodeSetName, false),
            "DisplacementRotation" => new DisplacementRotation(settings.Name, settings.Region, RegionTypeEnum.NodeSetName, false, false, 0),
            _ => throw new ArgumentException("Choose a fixed or displacement/rotation support.")
        };
        Apply(project.Model, step, bc, settings);
        if (!step.AddBoundaryCondition(bc)) throw new NotSupportedException("This step does not support the boundary condition.");
        ProjectEdits.SaveNew(destination, project);
    }

    public static void SaveCopy(string source, string destination, string stepName, string oldName, SupportSettings settings)
    {
        var project = Editable(source);
        var step = Step(project.Model, stepName);
        var old = Find(step, oldName);
        if (Error(project.Model, step, old) is { } error) throw new NotSupportedException(error);
        Unique(step, settings.Name, oldName);
        if (settings.Kind != (old is FixedBC ? "Fixed" : "DisplacementRotation"))
            throw new NotSupportedException("Keep the existing support type; create a new support to change its type.");
        var replacement = StaticModelMetadata.CopyStep(step).BoundaryConditions[oldName];
        Apply(project.Model, step, replacement, settings);
        step.BoundaryConditions.Replace(oldName, settings.Name, replacement);
        ProjectEdits.SaveNew(destination, project);
    }

    public static void RenameCopy(string source, string destination, string stepName, string oldName, string newName)
    {
        var project = Editable(source); var step = Step(project.Model, stepName); var bc = Find(step, oldName);
        Unique(step, newName, oldName); bc.Name = newName;
        step.BoundaryConditions.Replace(oldName, newName, bc);
        ProjectEdits.SaveNew(destination, project);
    }

    public static void SetActiveCopy(string source, string destination, string stepName, string name, bool active)
    {
        var project = Editable(source); var step = Step(project.Model, stepName); var bc = Find(step, name);
        bc.Active = active;
        ProjectEdits.SaveNew(destination, project);
    }

    public static void RemoveCopy(string source, string destination, string stepName, string name)
    {
        var project = Editable(source); var step = Step(project.Model, stepName); Find(step, name);
        step.BoundaryConditions.Remove(name);
        ProjectEdits.SaveNew(destination, project);
    }

    private static void Apply(FeModel model, CaeModel.Step step, BoundaryCondition bc, SupportSettings settings)
    {
        if (!model.Mesh.NodeSets.TryGetValue(settings.Region, out var set) || set.Labels.Length == 0)
            throw new ArgumentException("Choose a nonempty node set.");
        bc.Name = settings.Name; bc.RegionName = settings.Region;
        if (!string.IsNullOrWhiteSpace(settings.CoordinateSystem))
        {
            if (settings.CoordinateSystem.Equals(CoordinateSystem.DefaultCoordinateSystemName, StringComparison.OrdinalIgnoreCase))
                bc.CoordinateSystemName = CoordinateSystem.DefaultCoordinateSystemName;
            else
            {
                var foundCs = model.Mesh.CoordinateSystems.Values.SingleOrDefault(cs =>
                    cs.Name.Equals(settings.CoordinateSystem, StringComparison.OrdinalIgnoreCase))
                    ?? throw new ArgumentException("Choose Global or an existing coordinate system.");
                bc.CoordinateSystemName = foundCs.Name;
            }
        }
        if (bc is DisplacementRotation rotation)
        {
            if (settings.Dofs is not { Length: 6 }) throw new ArgumentException("Provide all six displacement/rotation modes.");
            var values = Components(rotation);
            for (int index = 0; index < 6; index++)
            {
                var dof = settings.Dofs[index] ?? throw new ArgumentException("Provide a mode for every degree of freedom.");
                double value = dof.Mode switch
                {
                    "Free" when dof.Value == null => double.NaN,
                    "Fixed" when index < 3 && dof.Value == null => double.PositiveInfinity,
                    "Prescribed" when dof.Value is double number && double.IsFinite(number) => number,
                    _ => throw new ArgumentException("Choose Free, Fixed (translations only), or a finite prescribed value.")
                };
                values[index].SetEquationFromValue(value);
            }
            if (!rotation.IsProperlyDefined(out string error)) throw new ArgumentException(error);
        }
        else if (settings.Dofs is { Length: > 0 }) throw new ArgumentException("A fixed support has no editable component values.");
        if (Error(model, step, bc) is { } reason) throw new NotSupportedException(reason);
    }
    private static string? Error(FeModel model, CaeModel.Step step, BoundaryCondition bc)
    {
        if (model.CalculixUserKeywords?.Count > 0) return "Support edits with positional user keywords require remapping and are not supported yet.";
        if (bc.TwoD || model.Properties.ModelSpace.IsTwoD() || bc.Complex) return "This editor supports real 3D mechanical supports.";
        if (!step.IsBoundaryConditionSupported(bc)) return $"Step '{step.Name}' ({step.GetType().Name}) does not support mechanical boundary conditions.";
        if (bc.RegionType != RegionTypeEnum.NodeSetName) return "This editor supports named node-set regions; other region types remain preserved.";
        if (bc.CoordinateSystemName != CoordinateSystem.DefaultCoordinateSystemName &&
            !model.Mesh.CoordinateSystems.ContainsKey(bc.CoordinateSystemName))
            return "The support references a missing coordinate system.";
        if (bc is DisplacementRotation rotation && Components(rotation).Any(value => value.IsEquation()))
            return "Equation supports are preserved; their full editor is not available yet.";
        return null;
    }
    private static ReopenedStaticProject Editable(string path)
    {
        var project = StaticProjectArchive.Open(path);
        if (project.Model.CalculixUserKeywords?.Count > 0) throw new NotSupportedException("Support edits with positional user keywords require remapping.");
        return project;
    }
    private static CaeModel.Step Step(FeModel model, string name) => model.StepCollection.StepsList.SingleOrDefault(step => step.Name == name)
        ?? throw new ArgumentException("Choose an existing analysis step.");
    private static BoundaryCondition Find(CaeModel.Step step, string name) => step.BoundaryConditions.TryGetValue(name, out var bc) && bc is FixedBC or DisplacementRotation
        ? bc : throw new ArgumentException("Choose an existing fixed or displacement/rotation support.");
    private static void Unique(CaeModel.Step step, string name, string? oldName = null)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 128 || name != name.Trim() || !NamedClass.CheckName(name, null) ||
            step.BoundaryConditions.Keys.Any(key => key != oldName && key.Equals(name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Enter a valid support name unique within this step.");
    }
    private static EquationContainer[] Components(DisplacementRotation bc) => [bc.U1, bc.U2, bc.U3, bc.UR1, bc.UR2, bc.UR3];
}
