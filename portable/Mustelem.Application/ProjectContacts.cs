using CaeGlobals;
using CaeMesh;
using CaeModel;
using Mustelem.Persistence;

namespace Mustelem.Application;

public sealed record SurfaceInteractionSummary(
    string Name,
    bool Active,
    string BehaviorType,
    double K,
    double C0,
    double P0,
    double Sinf,
    double[][] PressureOverclosure,
    double? FrictionCoefficient,
    double? StickSlope,
    string[] Dependents);

public sealed record SurfaceInteractionSettings(
    string Name,
    string BehaviorType = "Hard",
    double K = 1e12,
    double? C0 = null,
    double P0 = 1,
    double Sinf = 1,
    double[][]? PressureOverclosure = null,
    double? FrictionCoefficient = null,
    double? StickSlope = null);

public sealed record ContactPairSummary(
    string Name,
    bool Active,
    string SurfaceInteraction,
    string Method,
    bool SmallSliding,
    bool Adjust,
    double? AdjustmentSize,
    string MasterSurface,
    string SlaveSurface,
    string[] Dependents);

public sealed record ContactPairSettings(
    string Name,
    string SurfaceInteraction,
    string Method,
    bool SmallSliding,
    bool Adjust,
    double? AdjustmentSize,
    string MasterSurface,
    string SlaveSurface);

/// <summary>Creates, edits, renames, toggles and removes surface interactions and contact pairs with reference integrity.</summary>
public static class ProjectContacts
{
    public static SurfaceInteractionSummary[] ListInteractions(string path) => ListInteractions(StaticProjectArchive.Open(path).Model);

    public static SurfaceInteractionSummary[] ListInteractions(FeModel model)
    {
        var dependents = model.ContactPairs.Values
            .GroupBy(pair => pair.SurfaceInteractionName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Select(pair => "Contact pair: " + pair.Name).ToArray(), StringComparer.OrdinalIgnoreCase);

        return model.SurfaceInteractions.Values.Select(interaction =>
        {
            var behavior = interaction.Properties.OfType<SurfaceBehavior>().SingleOrDefault();
            var friction = interaction.Properties.OfType<Friction>().SingleOrDefault();
            return new SurfaceInteractionSummary(
                interaction.Name,
                interaction.Active,
                behavior?.PressureOverclosureType.ToString() ?? PressureOverclosureEnum.Hard.ToString(),
                behavior?.K ?? 1e12,
                behavior != null && double.IsFinite(behavior.C0) ? behavior.C0 : 0.01,
                behavior?.P0 ?? 1,
                behavior?.Sinf ?? 1,
                behavior?.PressureOverclosure ?? [[0, 0], [100, 0.1]],
                friction?.Coefficient,
                friction != null && double.IsFinite(friction.StickSlope) ? friction.StickSlope : null,
                dependents.TryGetValue(interaction.Name, out var deps) ? deps : []);
        }).ToArray();
    }

    public static ContactPairSummary[] ListPairs(string path) => ListPairs(StaticProjectArchive.Open(path).Model);

    public static ContactPairSummary[] ListPairs(FeModel model)
    {
        var dependents = model.StepCollection.StepsList
            .SelectMany(step => step.HistoryOutputs.Values
                .Where(output => output.RegionType == RegionTypeEnum.ContactPair)
                .Select(output => (output.RegionName, Description: step.Name + " / History output: " + output.Name)))
            .GroupBy(item => item.RegionName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Select(item => item.Description).Distinct().ToArray(), StringComparer.OrdinalIgnoreCase);

        return model.ContactPairs.Values.Select(pair => new ContactPairSummary(
            pair.Name,
            pair.Active,
            pair.SurfaceInteractionName,
            pair.Method.ToString(),
            pair.SmallSliding,
            pair.Adjust,
            double.IsFinite(pair.AdjustmentSize) ? pair.AdjustmentSize : null,
            pair.MasterRegionName,
            pair.SlaveRegionName,
            dependents.TryGetValue(pair.Name, out var deps) ? deps : [])).ToArray();
    }

    public static void AddInteractionCopy(string source, string destination, SurfaceInteractionSettings settings)
    {
        var project = Editable(source);
        var model = project.Model;
        UniqueInteraction(model, settings.Name);
        var interaction = BuildInteraction(settings, existing: null);
        model.SurfaceInteractions.Add(interaction.Name, interaction);
        ProjectEdits.SaveNew(destination, project);
    }

    public static void SaveInteractionCopy(string source, string destination, string oldName, SurfaceInteractionSettings settings)
    {
        var project = Editable(source);
        var model = project.Model;
        var existing = FindInteraction(model, oldName);
        UniqueInteraction(model, settings.Name, existing.Name);
        var replacement = BuildInteraction(settings, existing);
        replacement.Active = existing.Active;
        string previous = existing.Name;
        model.SurfaceInteractions.Replace(previous, replacement.Name, replacement);
        if (previous != replacement.Name)
            foreach (var pair in model.ContactPairs.Values)
                if (pair.SurfaceInteractionName.Equals(previous, StringComparison.OrdinalIgnoreCase))
                    pair.SurfaceInteractionName = replacement.Name;
        ProjectEdits.SaveNew(destination, project);
    }

    public static void RenameInteractionCopy(string source, string destination, string oldName, string newName)
    {
        ValidateName(newName, "surface interaction");
        var project = Editable(source);
        var model = project.Model;
        var existing = FindInteraction(model, oldName);
        UniqueInteraction(model, newName, existing.Name);
        if (existing.Name == newName) throw new ArgumentException("Choose a different interaction name.", nameof(newName));
        string previous = existing.Name;
        existing.Name = newName;
        model.SurfaceInteractions.Replace(previous, newName, existing);
        foreach (var pair in model.ContactPairs.Values)
            if (pair.SurfaceInteractionName.Equals(previous, StringComparison.OrdinalIgnoreCase))
                pair.SurfaceInteractionName = newName;
        ProjectEdits.SaveNew(destination, project);
    }

    public static void RemoveInteractionCopy(string source, string destination, string name)
    {
        var project = Editable(source);
        var model = project.Model;
        var existing = FindInteraction(model, name);
        var uses = model.ContactPairs.Values
            .Where(pair => pair.SurfaceInteractionName.Equals(existing.Name, StringComparison.OrdinalIgnoreCase))
            .Select(pair => "Contact pair: " + pair.Name)
            .ToArray();
        if (uses.Length > 0)
            throw new NotSupportedException("Reassign these contact pairs before removing the surface interaction: " + string.Join("; ", uses));
        model.SurfaceInteractions.Remove(existing.Name);
        ProjectEdits.SaveNew(destination, project);
    }

    public static void AddPairCopy(string source, string destination, ContactPairSettings settings)
    {
        var project = Editable(source);
        var model = project.Model;
        var method = ValidatePair(model, settings);
        UniquePair(model, settings.Name);
        var pair = new ContactPair(
            settings.Name, settings.SurfaceInteraction, method,
            settings.SmallSliding, settings.Adjust, settings.AdjustmentSize ?? double.NaN,
            settings.MasterSurface, RegionTypeEnum.SurfaceName,
            settings.SlaveSurface, RegionTypeEnum.SurfaceName)
        { Active = true };
        model.ContactPairs.Add(pair.Name, pair);
        ProjectEdits.SaveNew(destination, project);
    }

    public static void SavePairCopy(string source, string destination, string oldName, ContactPairSettings settings)
    {
        var project = Editable(source);
        var model = project.Model;
        var existing = FindPair(model, oldName);
        var method = ValidatePair(model, settings);
        UniquePair(model, settings.Name, existing.Name);
        var replacement = new ContactPair(
            settings.Name, settings.SurfaceInteraction, method,
            settings.SmallSliding, settings.Adjust, settings.AdjustmentSize ?? double.NaN,
            settings.MasterSurface, RegionTypeEnum.SurfaceName,
            settings.SlaveSurface, RegionTypeEnum.SurfaceName)
        { Active = existing.Active };
        string previous = existing.Name;
        model.ContactPairs.Replace(previous, replacement.Name, replacement);
        if (previous != replacement.Name) RenamePairDependents(model, previous, replacement.Name);
        ProjectEdits.SaveNew(destination, project);
    }

    public static void RenamePairCopy(string source, string destination, string oldName, string newName)
    {
        ValidateName(newName, "contact pair");
        var project = Editable(source);
        var model = project.Model;
        var existing = FindPair(model, oldName);
        UniquePair(model, newName, existing.Name);
        if (existing.Name == newName) throw new ArgumentException("Choose a different contact-pair name.", nameof(newName));
        string previous = existing.Name;
        existing.Name = newName;
        model.ContactPairs.Replace(previous, newName, existing);
        RenamePairDependents(model, previous, newName);
        ProjectEdits.SaveNew(destination, project);
    }

    public static void SetPairActiveCopy(string source, string destination, string name, bool active)
    {
        var project = Editable(source);
        FindPair(project.Model, name).Active = active;
        ProjectEdits.SaveNew(destination, project);
    }

    public static void RemovePairCopy(string source, string destination, string name)
    {
        var project = Editable(source);
        var model = project.Model;
        var existing = FindPair(model, name);
        var uses = model.StepCollection.StepsList
            .SelectMany(step => step.HistoryOutputs.Values
                .Where(output => output.RegionType == RegionTypeEnum.ContactPair &&
                    output.RegionName.Equals(existing.Name, StringComparison.OrdinalIgnoreCase))
                .Select(output => step.Name + " / History output: " + output.Name))
            .ToArray();
        if (uses.Length > 0)
            throw new NotSupportedException("Reassign these history outputs before removing the contact pair: " + string.Join("; ", uses));
        model.ContactPairs.Remove(existing.Name);
        ProjectEdits.SaveNew(destination, project);
    }

    private static SurfaceInteraction BuildInteraction(SurfaceInteractionSettings settings, SurfaceInteraction? existing)
    {
        ValidateName(settings.Name, "surface interaction");
        if (!Enum.TryParse<PressureOverclosureEnum>(settings.BehaviorType, true, out var behaviorType) || !Enum.IsDefined(behaviorType))
            throw new ArgumentException("Choose a supported pressure-overclosure behavior (Hard, Linear, Exponential, Tabular, Tied).");
        if (!double.IsFinite(settings.K) || settings.K <= 0 ||
            !double.IsFinite(settings.P0) || settings.P0 <= 0 ||
            !double.IsFinite(settings.Sinf) || settings.Sinf <= 0)
            throw new ArgumentOutOfRangeException(nameof(settings), "Surface-behavior parameters K, P0 and Sinf must be finite and positive.");
        double c0 = settings.C0 is double c ? c : double.NaN;
        if (!double.IsNaN(c0) && (!double.IsFinite(c0) || c0 <= 0))
            throw new ArgumentOutOfRangeException(nameof(settings), "C0 must be positive or left empty.");
        double[][] table = settings.PressureOverclosure is { Length: > 0 } rows
            ? rows
            : [[0d, 0d], [100d, 0.1d]];
        if (table.Any(row => row == null || row.Length != 2 || row.Any(v => !double.IsFinite(v))))
            throw new ArgumentException("Pressure-overclosure table rows must contain two finite numbers.");

        var interaction = new SurfaceInteraction(settings.Name);
        interaction.AddProperty(new SurfaceBehavior
        {
            PressureOverclosureType = behaviorType,
            K = settings.K,
            C0 = c0,
            P0 = settings.P0,
            Sinf = settings.Sinf,
            PressureOverclosure = table,
        });
        if (settings.FrictionCoefficient is double coeff)
        {
            if (!double.IsFinite(coeff) || coeff <= 0)
                throw new ArgumentOutOfRangeException(nameof(settings), "Friction coefficient must be finite and positive.");
            double stick = settings.StickSlope is double slope ? slope : double.NaN;
            if (!double.IsNaN(stick) && (!double.IsFinite(stick) || stick <= 0))
                throw new ArgumentOutOfRangeException(nameof(settings), "Stick slope must be finite and positive or left empty.");
            interaction.AddProperty(new Friction(coeff, stick));
        }
        // Preserve any existing thermal gap conductance when editing mechanical interaction properties.
        if (existing?.Properties.OfType<GapConductance>().SingleOrDefault() is { } conductance)
            interaction.AddProperty(conductance);
        return interaction;
    }

    private static ContactPairMethod ValidatePair(FeModel model, ContactPairSettings settings)
    {
        ValidateName(settings.Name, "contact pair");
        if (!model.SurfaceInteractions.ContainsKey(settings.SurfaceInteraction))
            throw new ArgumentException("Select an existing surface interaction.");
        if (!Enum.TryParse<ContactPairMethod>(settings.Method, true, out var method) || !Enum.IsDefined(method))
            throw new ArgumentException("Choose SurfaceToSurface or NodeToSurface.");
        if (!ValidSurface(model.Mesh, settings.MasterSurface) || !ValidSurface(model.Mesh, settings.SlaveSurface))
            throw new ArgumentException("Select existing master and slave surfaces.");
        if (settings.AdjustmentSize is double size && (!double.IsFinite(size) || size < 0))
            throw new ArgumentOutOfRangeException(nameof(settings), "Adjustment size must be finite and nonnegative.");
        return method;
    }

    private static void RenamePairDependents(FeModel model, string oldName, string newName)
    {
        foreach (var step in model.StepCollection.StepsList)
            foreach (var output in step.HistoryOutputs.Values)
                if (output.RegionType == RegionTypeEnum.ContactPair &&
                    output.RegionName.Equals(oldName, StringComparison.OrdinalIgnoreCase))
                    output.RegionName = newName;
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
            throw new NotSupportedException("Contact editing is unavailable while custom CalculiX keywords may contain untracked references.");
        return project;
    }

    private static SurfaceInteraction FindInteraction(FeModel model, string name) =>
        model.SurfaceInteractions.TryGetValue(name, out var item)
            ? item
            : throw new ArgumentException("Select an existing surface interaction.");

    private static ContactPair FindPair(FeModel model, string name) =>
        model.ContactPairs.TryGetValue(name, out var item)
            ? item
            : throw new ArgumentException("Select an existing contact pair.");

    private static void ValidateName(string name, string kind)
    {
        if (string.IsNullOrWhiteSpace(name) || name != name.Trim() || name.Length > 128 || !NamedClass.CheckName(name, null))
            throw new ArgumentException($"Enter a valid {kind} name without surrounding whitespace.");
    }

    private static void UniqueInteraction(FeModel model, string name, string? except = null)
    {
        if (model.SurfaceInteractions.Keys.Any(existing => existing != except && existing.Equals(name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Surface-interaction names must be unique, ignoring case.");
    }

    private static void UniquePair(FeModel model, string name, string? except = null)
    {
        if (model.ContactPairs.Keys.Any(existing => existing != except && existing.Equals(name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Contact-pair names must be unique, ignoring case.");
    }
}
