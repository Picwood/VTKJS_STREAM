using CaeGlobals;
using CaeModel;
using Mustelem.Persistence;

namespace Mustelem.Application;

public sealed record AmplitudeSettings(string Name, string TimeSpan, double ShiftX, double ShiftY, double[][] Points);
public sealed record AmplitudeSummary(string Name, string TimeSpan, double ShiftX, double ShiftY, int Points, string[] Dependents, bool Active);
public sealed record AmplitudeTarget(string Step, string Name, string Kind, string Amplitude);

/// <summary>Bounded relative tabular curves and explicit static support/nodal-force assignment.</summary>
public static class ProjectAmplitudes
{
    private sealed record Link(string Owner, Func<string> Get, Action<string> Set);
    public static AmplitudeSummary[] List(FeModel model)
    {
        var owners = Links(model).GroupBy(link => link.Get(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Select(link => link.Owner).ToArray(), StringComparer.OrdinalIgnoreCase);
        return model.Amplitudes.Values.Select(amp => new AmplitudeSummary(amp.Name, amp.TimeSpan.ToString(), amp.ShiftX, amp.ShiftY,
            amp.TimeAmplitude.Length, owners.GetValueOrDefault(amp.Name, []), amp.Active)).ToArray();
    }
    public static AmplitudeSettings Detail(FeModel model, string name)
    {
        var amp = Find(model, name);
        return new(amp.Name, amp.TimeSpan.ToString(), amp.ShiftX, amp.ShiftY, amp.TimeAmplitude.Select(row => row.ToArray()).ToArray());
    }
    public static AmplitudeTarget[] Targets(FeModel model)
    {
        var targets = new List<AmplitudeTarget>();
        foreach (var step in model.StepCollection.StepsList.OfType<StaticStep>())
        {
            foreach (var bc in step.BoundaryConditions.Values.OfType<DisplacementRotation>())
                if (CanAssign(model, bc)) targets.Add(new(step.Name, bc.Name, "Support", bc.AmplitudeName));
            foreach (var force in step.Loads.Values.OfType<CLoad>())
                if (CanAssign(model, force)) targets.Add(new(step.Name, force.Name, "NodalForce", force.AmplitudeName));
        }
        return targets.ToArray();
    }
    public static void AddCopy(string source, string destination, AmplitudeSettings settings)
    {
        var project = Editable(source); Unique(project.Model, settings.Name);
        Validate(settings);
        if (project.Model.Amplitudes.Count >= 1000) throw new NotSupportedException("At most 1000 amplitudes are supported.");
        Total(project.Model, settings.Points.Length, null);
        project.Model.Amplitudes.Add(settings.Name, Build(settings));
        ProjectEdits.SaveNew(destination, project);
    }
    public static void SaveCopy(string source, string destination, string name, AmplitudeSettings settings)
    {
        var project = Editable(source); var old = Find(project.Model, name); name = old.Name; Unique(project.Model, settings.Name, name); Validate(settings);
        Total(project.Model, settings.Points.Length, name);
        var replacement = Build(settings); replacement.Active = old.Active;
        project.Model.Amplitudes.Replace(name, settings.Name, replacement);
        Repair(project.Model, name, settings.Name);
        ProjectEdits.SaveNew(destination, project);
    }
    public static void RenameCopy(string source, string destination, string name, string newName)
    {
        var project = Editable(source); var amp = Find(project.Model, name); name = amp.Name; Unique(project.Model, newName, name);
        amp.Name = newName; project.Model.Amplitudes.Replace(name, newName, amp); Repair(project.Model, name, newName);
        ProjectEdits.SaveNew(destination, project);
    }
    public static void RemoveCopy(string source, string destination, string name)
    {
        var project = Editable(source); name = Find(project.Model, name).Name;
        if (Links(project.Model).Any(link => link.Get().Equals(name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("This amplitude is in use. Assign another curve or Default to its conditions before removing it.");
        project.Model.Amplitudes.Remove(name); ProjectEdits.SaveNew(destination, project);
    }
    public static void AssignCopy(string source, string destination, string stepName, string name, string kind, string amplitudeName)
    {
        var project = Editable(source); var model = project.Model;
        string resolved = amplitudeName.Equals(Amplitude.DefaultAmplitudeName, StringComparison.OrdinalIgnoreCase)
            ? Amplitude.DefaultAmplitudeName : Find(model, amplitudeName).Name;
        if (resolved != Amplitude.DefaultAmplitudeName && !model.Amplitudes[resolved].Active)
            throw new ArgumentException("Choose an active amplitude or Default.");
        var step = model.StepCollection.StepsList.SingleOrDefault(step => step.Name == stepName) as StaticStep
            ?? throw new ArgumentException("Choose a static step.");
        if (kind == "Support" && step.BoundaryConditions.TryGetValue(name, out var bc) && bc is DisplacementRotation && CanAssign(model, bc)) bc.AmplitudeName = resolved;
        else if (kind == "NodalForce" && step.Loads.TryGetValue(name, out var load) && load is CLoad force && CanAssign(model, force)) force.AmplitudeName = resolved;
        else throw new ArgumentException("Choose a supported displacement support or nodal force.");
        ProjectEdits.SaveNew(destination, project);
    }
    private static bool CanAssign(FeModel model, BoundaryCondition bc) => !model.Properties.ModelSpace.IsTwoD() && !bc.TwoD && !bc.Complex &&
        bc.RegionType == RegionTypeEnum.NodeSetName && bc is DisplacementRotation rotation && rotation.GetFixedDirections().Length == 0;
    private static bool CanAssign(FeModel model, CLoad load) => !model.Properties.ModelSpace.IsTwoD() && !load.TwoD && !load.Complex &&
        load.RegionType == RegionTypeEnum.NodeSetName;
    private static AmplitudeTabular Build(AmplitudeSettings value) => new(value.Name, value.Points.Select(row => row.ToArray()).ToArray())
        { TimeSpan = Enum.Parse<AmplitudeTimeSpanEnum>(value.TimeSpan), ShiftX = value.ShiftX, ShiftY = value.ShiftY };
    private static void Validate(AmplitudeSettings value)
    {
        if (value.TimeSpan is not ("StepTime" or "TotalTime") || !double.IsFinite(value.ShiftX) || !double.IsFinite(value.ShiftY) || value.Points is not { Length: > 0 and <= 4000 })
            throw new ArgumentException("Use StepTime/TotalTime, finite shifts and 1–4000 tabular points.");
        double previous = double.NegativeInfinity;
        foreach (var row in value.Points)
        {
            if (row is not { Length: 2 } || row.Any(number => !double.IsFinite(number)) || row[0] < 0 || row[0] + value.ShiftX <= previous ||
                !double.IsFinite(row[0] + value.ShiftX) || !double.IsFinite(row[1] + value.ShiftY))
                throw new ArgumentException("Use finite time/value pairs with nonnegative, strictly increasing times; shifted values must remain finite.");
            previous = row[0] + value.ShiftX;
        }
    }
    private static void Total(FeModel model, int added, string? replaced)
    {
        if (model.Amplitudes.Values.Where(amp => amp.Name != replaced).Sum(amp => amp.TimeAmplitude.Length) + added > 100000)
            throw new NotSupportedException("Amplitudes exceed 100000 total points.");
    }
    private static void Unique(FeModel model, string name, string? old = null)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 80 || name != name.Trim() || !NamedClass.CheckName(name, null) ||
            name.Equals(Amplitude.DefaultAmplitudeName, StringComparison.OrdinalIgnoreCase) || model.Amplitudes.Keys.Any(key => key != old && key.Equals(name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Use a valid unique amplitude name; Default is reserved.");
    }
    private static AmplitudeTabular Find(FeModel model, string name) => model.Amplitudes.Values.SingleOrDefault(amp => amp.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) as AmplitudeTabular
        ?? throw new ArgumentException("Choose an existing tabular amplitude.");
    private static ReopenedStaticProject Editable(string path)
    {
        var project = StaticProjectArchive.Open(path);
        if (project.Model.CalculixUserKeywords?.Count > 0) throw new NotSupportedException("Amplitude editing with positional user keywords requires remapping.");
        return project;
    }
    private static void Repair(FeModel model, string old, string name)
    {
        foreach (var link in Links(model)) if (link.Get().Equals(old, StringComparison.OrdinalIgnoreCase)) link.Set(name);
    }
    private static IEnumerable<Link> Links(FeModel model)
    {
        foreach (var step in model.StepCollection.StepsList)
        {
            foreach (var bc in step.BoundaryConditions.Values) yield return new(step.Name + "/Support/" + bc.Name, () => bc.AmplitudeName, value => bc.AmplitudeName = value);
            foreach (var load in step.Loads.Values)
            {
                yield return new(step.Name + "/Load/" + load.Name, () => load.AmplitudeName, value => load.AmplitudeName = value);
                if (load is FilmHeatTransfer film) yield return new(step.Name + "/Film coefficient/" + load.Name, () => film.CoefficientAmplitudeName, value => film.CoefficientAmplitudeName = value);
                if (load is RadiationHeatTransfer radiation) yield return new(step.Name + "/Emissivity/" + load.Name, () => radiation.EmissivityAmplitudeName, value => radiation.EmissivityAmplitudeName = value);
            }
            foreach (var field in step.DefinedFields.Values) yield return new(step.Name + "/Field/" + field.Name, () => field.AmplitudeName, value => field.AmplitudeName = value);
        }
    }
}
