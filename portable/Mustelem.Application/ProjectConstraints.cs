using CaeGlobals;
using CaeMesh;
using CaeModel;
using Mustelem.Persistence;

namespace Mustelem.Application;

public sealed record ConstraintSummary(
    string Name,
    string Kind,
    bool Active,
    string? MasterRegion = null,
    string? SlaveRegion = null,
    double? PositionTolerance = null,
    bool Adjust = true,
    string? ReferencePoint = null,
    string? Region = null,
    string? RegionType = null,
    bool StiffnessPerArea = false,
    double? K1 = null,
    double? K2 = null,
    double? K3 = null);

public sealed record TieSettings(string Name, string MasterSurface, string SlaveSurface, double? PositionTolerance = null, bool Adjust = true);
public sealed record RigidBodySettings(string Name, string ReferencePoint, string RegionType, string Region);
public sealed record SurfaceSpringSettings(string Name, string Surface, bool StiffnessPerArea, double K1, double K2, double K3);

/// <summary>Creates, edits, renames, toggles and removes supported static constraints (Tie, RigidBody, SurfaceSpring).</summary>
public static class ProjectConstraints
{
    public static ConstraintSummary[] List(string path) => List(StaticProjectArchive.Open(path).Model);

    public static ConstraintSummary[] List(FeModel model) => model.Constraints.Values
        .Select(Describe)
        .Where(item => item != null)
        .Cast<ConstraintSummary>()
        .ToArray();

    private static ConstraintSummary? Describe(Constraint constraint) => constraint switch
    {
        Tie tie when tie.GetType() == typeof(Tie) => new ConstraintSummary(
            tie.Name, "Tie", tie.Active,
            MasterRegion: tie.MasterRegionName,
            SlaveRegion: tie.SlaveRegionName,
            PositionTolerance: double.IsFinite(tie.PositionTolerance.Value) ? tie.PositionTolerance.Value : null,
            Adjust: tie.Adjust),
        RigidBody body when body.GetType() == typeof(RigidBody) => new ConstraintSummary(
            body.Name, "RigidBody", body.Active,
            ReferencePoint: body.ReferencePointName,
            Region: body.RegionName,
            RegionType: body.RegionType.ToString()),
        SurfaceSpring spring when spring.GetType() == typeof(SurfaceSpring) => new ConstraintSummary(
            spring.Name, "SurfaceSpring", spring.Active,
            Region: spring.RegionName,
            RegionType: spring.RegionType.ToString(),
            StiffnessPerArea: spring.StiffnessPerArea,
            K1: spring.K1.Value, K2: spring.K2.Value, K3: spring.K3.Value),
        _ => null
    };

    public static void AddTieCopy(string source, string destination, TieSettings settings)
    {
        var project = Editable(source);
        var model = project.Model;
        ValidateTie(model, settings);
        Unique(model, settings.Name);
        double tolerance = settings.PositionTolerance ?? double.NaN;
        var tie = new Tie(settings.Name, tolerance, false, settings.MasterSurface, RegionTypeEnum.SurfaceName,
            settings.SlaveSurface, RegionTypeEnum.SurfaceName, false)
        {
            Adjust = settings.Adjust,
            Active = true,
        };
        model.Constraints.Add(tie.Name, tie);
        ProjectEdits.SaveNew(destination, project);
    }

    public static void SaveTieCopy(string source, string destination, string oldName, TieSettings settings)
    {
        var project = Editable(source);
        var model = project.Model;
        if (Find(model, oldName) is not Tie existing) throw new ArgumentException("Select an existing tie constraint.");
        ValidateTie(model, settings);
        Unique(model, settings.Name, existing.Name);
        double tolerance = settings.PositionTolerance ?? double.NaN;
        var replacement = new Tie(settings.Name, tolerance, false, settings.MasterSurface, RegionTypeEnum.SurfaceName,
            settings.SlaveSurface, RegionTypeEnum.SurfaceName, false)
        {
            Adjust = settings.Adjust,
            Active = existing.Active,
        };
        model.Constraints.Replace(existing.Name, replacement.Name, replacement);
        ProjectEdits.SaveNew(destination, project);
    }

    public static void AddRigidBodyCopy(string source, string destination, RigidBodySettings settings)
    {
        var project = Editable(source);
        var model = project.Model;
        var regionType = ValidateRigidBody(model, settings);
        Unique(model, settings.Name);
        var body = new RigidBody(settings.Name, settings.ReferencePoint, settings.Region, regionType, false) { Active = true };
        model.Constraints.Add(body.Name, body);
        ProjectEdits.SaveNew(destination, project);
    }

    public static void SaveRigidBodyCopy(string source, string destination, string oldName, RigidBodySettings settings)
    {
        var project = Editable(source);
        var model = project.Model;
        if (Find(model, oldName) is not RigidBody existing) throw new ArgumentException("Select an existing rigid-body constraint.");
        var regionType = ValidateRigidBody(model, settings);
        Unique(model, settings.Name, existing.Name);
        var replacement = new RigidBody(settings.Name, settings.ReferencePoint, settings.Region, regionType, false)
        {
            Active = existing.Active,
        };
        model.Constraints.Replace(existing.Name, replacement.Name, replacement);
        ProjectEdits.SaveNew(destination, project);
    }

    public static void AddSpringCopy(string source, string destination, SurfaceSpringSettings settings)
    {
        var project = Editable(source);
        var model = project.Model;
        ValidateSpring(model, settings);
        Unique(model, settings.Name);
        var spring = BuildSpring(settings, active: true);
        model.Constraints.Add(spring.Name, spring);
        ProjectEdits.SaveNew(destination, project);
    }

    public static void SaveSpringCopy(string source, string destination, string oldName, SurfaceSpringSettings settings)
    {
        var project = Editable(source);
        var model = project.Model;
        if (Find(model, oldName) is not SurfaceSpring existing) throw new ArgumentException("Select an existing surface-spring constraint.");
        ValidateSpring(model, settings);
        Unique(model, settings.Name, existing.Name);
        var replacement = BuildSpring(settings, active: existing.Active);
        model.Constraints.Replace(existing.Name, replacement.Name, replacement);
        ProjectEdits.SaveNew(destination, project);
    }

    public static void RenameCopy(string source, string destination, string oldName, string newName)
    {
        ValidateName(newName);
        var project = Editable(source);
        var model = project.Model;
        var existing = Find(model, oldName);
        Unique(model, newName, existing.Name);
        if (existing.Name == newName) throw new ArgumentException("Choose a different constraint name.", nameof(newName));
        string previous = existing.Name;
        existing.Name = newName;
        model.Constraints.Replace(previous, newName, existing);
        ProjectEdits.SaveNew(destination, project);
    }

    public static void SetActiveCopy(string source, string destination, string name, bool active)
    {
        var project = Editable(source);
        Find(project.Model, name).Active = active;
        ProjectEdits.SaveNew(destination, project);
    }

    public static void RemoveCopy(string source, string destination, string name)
    {
        var project = Editable(source);
        var existing = Find(project.Model, name);
        project.Model.Constraints.Remove(existing.Name);
        ProjectEdits.SaveNew(destination, project);
    }

    private static SurfaceSpring BuildSpring(SurfaceSpringSettings settings, bool active)
    {
        var spring = new SurfaceSpring(settings.Name, settings.Surface, RegionTypeEnum.SurfaceName, false, false)
        {
            StiffnessPerArea = settings.StiffnessPerArea,
            Active = active,
        };
        spring.K1.SetEquationFromValue(settings.K1);
        spring.K2.SetEquationFromValue(settings.K2);
        spring.K3.SetEquationFromValue(settings.K3);
        return spring;
    }

    private static void ValidateTie(FeModel model, TieSettings settings)
    {
        ValidateName(settings.Name);
        if (!ValidSurface(model.Mesh, settings.MasterSurface) || !ValidSurface(model.Mesh, settings.SlaveSurface))
            throw new ArgumentException("Select existing master and slave surfaces.");
        if (settings.MasterSurface.Equals(settings.SlaveSurface, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Master and slave surfaces of a tie constraint must be different.");
        if (settings.PositionTolerance is double tol && (!double.IsFinite(tol) || tol < 0))
            throw new ArgumentOutOfRangeException(nameof(settings), "Position tolerance must be finite and nonnegative.");
    }

    private static RegionTypeEnum ValidateRigidBody(FeModel model, RigidBodySettings settings)
    {
        ValidateName(settings.Name);
        if (!model.Mesh.ReferencePoints.ContainsKey(settings.ReferencePoint))
            throw new ArgumentException("Select an existing reference point.");
        if (!Enum.TryParse<RegionTypeEnum>(settings.RegionType, true, out var regionType))
            throw new ArgumentException("Choose NodeSetName or SurfaceName for a rigid body.");
        bool valid = regionType switch
        {
            RegionTypeEnum.NodeSetName => model.Mesh.NodeSets.TryGetValue(settings.Region, out var set) && set.Labels.Length > 0,
            RegionTypeEnum.SurfaceName => ValidSurface(model.Mesh, settings.Region),
            _ => false
        };
        if (!valid) throw new ArgumentException("Select a nonempty node set or surface for the rigid body.");
        return regionType;
    }

    private static void ValidateSpring(FeModel model, SurfaceSpringSettings settings)
    {
        ValidateName(settings.Name);
        if (!ValidSurface(model.Mesh, settings.Surface))
            throw new ArgumentException("Select an existing surface for the surface spring.");
        if (!double.IsFinite(settings.K1) || !double.IsFinite(settings.K2) || !double.IsFinite(settings.K3))
            throw new ArgumentOutOfRangeException(nameof(settings), "Spring stiffness components must be finite.");
    }

    private static bool ValidSurface(FeMesh mesh, string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || !mesh.Surfaces.TryGetValue(name, out var surface)) return false;
        if (surface.Type == FeSurfaceType.Node)
            return surface.NodeSetName != null && mesh.NodeSets.TryGetValue(surface.NodeSetName, out var set) && set.Labels.Length > 0;
        return surface.ElementFaces is { Count: > 0 } && surface.ElementFaces.Values.All(setName =>
            mesh.ElementSets.TryGetValue(setName, out var elemSet) && elemSet.Labels.Length > 0);
    }

    private static ReopenedStaticProject Editable(string source)
    {
        var project = StaticProjectArchive.Open(source);
        if (project.Model.CalculixUserKeywords?.Count > 0)
            throw new NotSupportedException("Constraint editing is unavailable while custom CalculiX keywords may contain untracked references.");
        return project;
    }

    private static Constraint Find(FeModel model, string name) =>
        model.Constraints.TryGetValue(name, out var item) && item is Tie or RigidBody or SurfaceSpring
            ? item
            : throw new ArgumentException("Select an existing supported constraint.");

    private static void ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name != name.Trim() || name.Length > 128 || !NamedClass.CheckName(name, null))
            throw new ArgumentException("Enter a valid constraint name without surrounding whitespace.");
    }

    private static void Unique(FeModel model, string name, string? except = null)
    {
        if (model.Constraints.Keys.Any(existing => existing != except && existing.Equals(name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Constraint names must be unique, ignoring case.");
    }
}
