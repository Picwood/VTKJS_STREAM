using CaeGlobals;
using CaeMesh;
using CaeModel;
using Mustelem.Persistence;
using System.Text.Json.Serialization;

namespace Mustelem.Application;

public sealed record SolidSectionSettings(string Name, string Material,
    [property: JsonConverter(typeof(JsonStringEnumConverter<RegionTypeEnum>))] RegionTypeEnum RegionType, string Region);
public sealed record SectionRegion(string Name, string RegionType, int Elements);
public sealed record SectionMaterial(string Name, bool Active);
public sealed record SolidSectionSummary(string Name, bool Active, string Material, string RegionType,
    string Region, int Elements, int EffectiveElements, string? Error);
public sealed record SectionCoverage(int ActiveElements, int UnassignedElements, int OverlappingElements,
    int InvalidRegions, int InvalidMaterials)
{
    public bool CanSolve => ActiveElements > 0 && UnassignedElements == 0 && InvalidRegions == 0 && InvalidMaterials == 0;
}
public sealed record SectionEditorData(SolidSectionSummary[] Sections, SectionRegion[] Regions,
    SectionMaterial[] Materials, SectionCoverage Coverage, string? EditingError);

/// <summary>Named-region solid section operations using production sections and export order.</summary>
public static class ProjectSections
{
    public static SectionEditorData Read(string path)
        => Read(StaticProjectArchive.Open(path).Model);

    public static SectionEditorData Read(FeModel model)
    {
        var analysis = Analyze(model);
        var regions = model.Mesh.Parts.Keys.Select(name => (name, kind: RegionTypeEnum.PartName))
            .Concat(model.Mesh.ElementSets.Values
                .Select(set => (name: set.Name, kind: RegionTypeEnum.ElementSetName)))
            .Select(item =>
            {
                int count = 0;
                try { count = Resolve(model, item.kind, item.name, allowShell: false).Length; }
                catch
                {
                    try { count = Resolve(model, item.kind, item.name, allowShell: true).Length; }
                    catch { count = 0; }
                }
                return new SectionRegion(item.name, item.kind.ToString(), count);
            })
            .ToArray();
        return new(analysis.Sections, regions, model.Materials.Values.Select(material => new SectionMaterial(material.Name, material.Active)).ToArray(),
            analysis.Coverage, EditingError(model));
    }

    public static SectionCoverage Coverage(FeModel model) => Analyze(model).Coverage;

    public static void AddCopy(string source, string destination, SolidSectionSettings settings)
    {
        var project = Editable(source);
        Validate(project.Model, settings);
        settings = Canonical(project.Model, settings);
        Unique(project.Model, settings.Name);
        project.Model.Sections.Add(settings.Name,
            new SolidSection(settings.Name, settings.Material, settings.Region, settings.RegionType, 1, false));
        ProjectEdits.SaveNew(destination, project);
    }

    public static void SaveCopy(string source, string destination, string sectionName, SolidSectionSettings settings)
    {
        var project = Editable(source);
        var section = Find(project.Model, sectionName);
        Validate(project.Model, settings);
        settings = Canonical(project.Model, settings);
        Unique(project.Model, settings.Name, section);
        var replacement = new SolidSection(settings.Name, settings.Material, settings.Region, settings.RegionType, section.Thickness.Value, false)
            { Active = section.Active };
        string oldName = section.Name;
        project.Model.Sections.Replace(sectionName, settings.Name, replacement);
        ProjectEdits.SaveNew(destination, Renamed(project, oldName, settings.Name));
    }

    /// <summary>Rename only. Nothing else references a section by name.</summary>
    public static void RenameCopy(string source, string destination, string sectionName, string newName)
    {
        var project = Editable(source);
        var section = Find(project.Model, sectionName);
        ValidateName(newName);
        string oldName = section.Name;
        if (newName == oldName) throw new ArgumentException("Choose a different section name.");
        Unique(project.Model, newName, section);
        section.Name = newName;
        project.Model.Sections.Replace(oldName, newName, section);
        ProjectEdits.SaveNew(destination, Renamed(project, oldName, newName));
    }

    // Identities reconcile by name, so a rename must carry the ID explicitly.
    private static ReopenedStaticProject Renamed(ReopenedStaticProject project, string oldName, string newName) => project with
    {
        SectionIdentities = project.SectionIdentities.Select(item => item.Name == oldName ? item with { Name = newName } : item).ToArray()
    };

    public static void DuplicateCopy(string source, string destination, string sectionName, string newName)
    {
        var project = Editable(source);
        var section = Find(project.Model, sectionName);
        var settings = new SolidSectionSettings(newName, section.MaterialName, section.RegionType, section.RegionName);
        Validate(project.Model, settings);
        Unique(project.Model, newName);
        project.Model.Sections.Add(newName, new SolidSection(newName, section.MaterialName, section.RegionName,
            section.RegionType, section.Thickness.Value, false) { Active = section.Active });
        ProjectEdits.SaveNew(destination, project);
    }

    public static void SetActiveCopy(string source, string destination, string sectionName, bool active)
    {
        var project = Editable(source);
        Find(project.Model, sectionName).Active = active;
        ProjectEdits.SaveNew(destination, project);
    }

    public static void RemoveCopy(string source, string destination, string sectionName)
    {
        var project = Editable(source);
        var section = Find(project.Model, sectionName);
        project.Model.Sections.Remove(section.Name);
        // Named regions and materials can be shared by other definitions.
        ProjectEdits.SaveNew(destination, project);
    }

    private static string? EditingError(FeModel model) => model.CalculixUserKeywords?.Count > 0
        ? "Section editing is unavailable for projects with custom CalculiX keywords until their placement can be preserved."
        : null;

    private static ReopenedStaticProject Editable(string source)
    {
        var project = StaticProjectArchive.Open(source);
        if (EditingError(project.Model) is { } error) throw new NotSupportedException(error);
        return project;
    }

    private static SolidSection Find(FeModel model, string name) =>
        model.Sections.TryGetValue(name, out var section) && section is SolidSection solid && !solid.TwoD
            ? solid : throw new ArgumentException("Select an existing 3D solid section.");

    private static void Unique(FeModel model, string name, Section? except = null)
    {
        if (model.Sections.Values.Any(section => !ReferenceEquals(section, except) && section.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Section names must be unique, ignoring case.");
    }

    private static void Validate(FeModel model, SolidSectionSettings settings)
    {
        ValidateName(settings.Name);
        if (!model.Materials.ContainsKey(settings.Material)) throw new ArgumentException("Select an existing material.");
        Resolve(model, settings.RegionType, settings.Region);
    }

    private static void ValidateName(string name)
    {
        // Prepomac's own name rule, so a name the desktop refuses is refused here too.
        if (string.IsNullOrWhiteSpace(name) || name != name.Trim() || name.Length > 128 ||
            !NamedClass.CheckName(name, new HashSet<char>()))
            throw new ArgumentException("Enter a valid section name of 1–128 characters without surrounding spaces.");
    }

    private static SolidSectionSettings Canonical(FeModel model, SolidSectionSettings settings) => settings with
    {
        Material = model.Materials[settings.Material].Name,
        Region = settings.RegionType == RegionTypeEnum.PartName
            ? model.Mesh.Parts[settings.Region].Name : model.Mesh.ElementSets[settings.Region].Name
    };

    private static int[] Resolve(FeModel model, RegionTypeEnum kind, string name, bool allowShell = false)
    {
        int[] labels;
        if (kind == RegionTypeEnum.PartName && model.Mesh.Parts.TryGetValue(name, out var part)) labels = part.Labels;
        else if (kind == RegionTypeEnum.ElementSetName && model.Mesh.ElementSets.TryGetValue(name, out var set))
        {
            if (set.CreatedFromParts)
            {
                var parts = model.Mesh.Parts.Values.ToDictionary(part => part.PartId);
                if (set.Labels.Any(id => !parts.ContainsKey(id))) throw new ArgumentException("The region references a missing mesh part.");
                labels = set.Labels.SelectMany(id => parts[id].Labels).Distinct().ToArray();
            }
            else labels = set.Labels;
        }
        else throw new ArgumentException("Select an existing part or element set.");
        if (labels.Length == 0 || labels.Any(id => !model.Mesh.Elements.TryGetValue(id, out var element) ||
            (allowShell ? element is not FeElement2D : element is not FeElement3D)))
            throw new ArgumentException(allowShell
                ? "A shell section requires a nonempty region of 2D shell elements."
                : "A solid section requires a nonempty region of 3D solid elements.");
        return labels;
    }

    private static (SolidSectionSummary[] Sections, SectionCoverage Coverage) Analyze(FeModel model)
    {
        var active = model.Mesh.Parts.Values.Where(part => part.Active).SelectMany(part => part.Labels).ToHashSet();
        var assignments = new Dictionary<int, string>();
        var overlaps = new HashSet<int>();
        var sections = new List<SolidSectionSummary>();
        int invalidRegions = 0, invalidMaterials = 0;
        foreach (var section in model.Sections.Values)
        {
            bool isShell = section is ShellSection;
            int[] labels = [];
            string? error = null;
            try { labels = Resolve(model, section.RegionType, section.RegionName, allowShell: isShell); }
            catch (ArgumentException ex) { error = ex.Message; if (section.Active) invalidRegions++; }
            if (section is CompositeShellSection composite)
            {
                var matNames = composite.GetMaterialNames();
                if (matNames.Count == 0 || matNames.Any(m => !model.Materials.TryGetValue(m, out var mat) || !mat.Active))
                {
                    error = "One or more composite layer materials are missing or inactive.";
                    if (section.Active) invalidMaterials++;
                }
                else if (error == null && model.GetCompositeShellElementTypeError(labels) is { } typeErr)
                {
                    error = typeErr;
                    if (section.Active) invalidRegions++;
                }
            }
            else if (string.IsNullOrEmpty(section.MaterialName) ||
                !model.Materials.TryGetValue(section.MaterialName, out var material) || !material.Active)
            {
                error = "The assigned material is missing or inactive.";
                if (section.Active) invalidMaterials++;
            }
            if (section.Active)
                foreach (int id in labels)
                    if (active.Contains(id))
                    {
                        if (!assignments.TryAdd(id, section.Name)) { overlaps.Add(id); assignments[id] = section.Name; }
                    }
            sections.Add(new(section.Name, section.Active, section.MaterialName ?? "", section.RegionType.ToString(),
                section.RegionName, labels.Length, 0, error));
        }
        var effective = assignments.Values.GroupBy(name => name).ToDictionary(group => group.Key, group => group.Count());
        return (sections.Select(section => section with { EffectiveElements = effective.GetValueOrDefault(section.Name) }).ToArray(),
            new(active.Count, active.Count - assignments.Count, overlaps.Count, invalidRegions, invalidMaterials));
    }
}
