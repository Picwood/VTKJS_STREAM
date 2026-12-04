using System.Globalization;
using CaeGlobals;
using CaeModel;

namespace Mustelem.Application;

/// <summary>Bounded structural definitions supported by the portable model. Never executes deck content.</summary>
internal static class InpAnalysisImport
{
    internal sealed record Section(string Material, string Region, double Thickness);
    internal sealed record Definitions(Material[] Materials, Section[] Sections, bool HasSections, bool HasMaterials);
    internal sealed record Block(string Keyword, Dictionary<string, string> Options, string[] Rows);
    private static readonly HashSet<string> OtherMaterialProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        "*PLASTIC", "*EXPANSION", "*CONDUCTIVITY", "*SPECIFIC HEAT", "*CREEP", "*DAMPING",
        "*CYCLIC HARDENING", "*DEFORMATION PLASTICITY", "*ELECTRICAL CONDUCTIVITY", "*DEPVAR",
        "*HYPERELASTIC", "*HYPER ELASTIC", "*HYPERFOAM", "*MAGNETIC PERMEABILITY", "*USER MATERIAL",
        "*FLUID CONSTANTS", "*MOHR COULOMB", "*MOHR COULOMB HARDENING", "*SLIP WEAR", "*SPECIFIC GAS CONSTANT"
    };

    internal static Definitions Read(string path, Action<string>? report)
    {
        var materials = new List<Material>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sections = new List<Section>();
        Material? current = null;
        bool hasSections = false, hasMaterials = false, inStep = false;
        var scope = new Stack<string>();
        foreach (var block in Blocks(InpMeshImport.ReadLines(path)))
        {
            string keyword = block.Keyword;
            if (keyword is "*PART" or "*ASSEMBLY" or "*INSTANCE") { scope.Push(keyword[1..]); current = null; continue; }
            if (keyword.StartsWith("*END ") && scope.Count > 0 && keyword[5..] == scope.Peek()) { scope.Pop(); continue; }
            if (scope.Count > 0) continue;
            if (keyword == "*STEP") { inStep = true; current = null; continue; }
            if (keyword == "*END STEP") { inStep = false; continue; }
            if (inStep) continue;
            if (keyword == "*MATERIAL")
            {
                hasMaterials = true; current = null;
                if (!Supported(block, ["NAME"], report)) continue;
                string name = Required(block, "NAME");
                if (name.Length > 128 || name.Any(char.IsControl) || !names.Add(name))
                    throw new InvalidDataException("Invalid INP material name or duplicate name.");
                if (materials.Count >= 1000) throw new NotSupportedException("INP contains more than 1000 materials.");
                current = new Material(name); materials.Add(current);
            }
            else if (keyword is "*ELASTIC" or "*DENSITY")
            {
                if (current == null) { report?.Invoke("Skipped " + keyword + " outside a supported material definition."); continue; }
                if (!Supported(block, keyword == "*ELASTIC" ? ["TYPE"] : [], report)) continue;
                if (keyword == "*ELASTIC" && block.Options.TryGetValue("TYPE", out string? type) &&
                    !new[] { "ISO", "ISOTROPIC" }.Contains(type, StringComparer.OrdinalIgnoreCase))
                { report?.Invoke("Skipped unsupported INP *ELASTIC TYPE=" + type + " for material " + current.Name + "."); continue; }
                if (block.Rows.Length is 0 or > 1000) throw new InvalidDataException("Invalid INP material table length (require 1–1000 rows).");
                bool elastic = keyword == "*ELASTIC";
                if (current.Properties.Any(p => elastic ? p is Elastic : p is Density))
                    throw new InvalidDataException("Invalid INP duplicate material property.");
                var table = block.Rows.Select(row =>
                {
                    string[] fields = row.TrimEnd(',').Split(',').Select(item => item.Trim()).ToArray();
                    int width = elastic ? 2 : 1;
                    if (fields.Length < width || fields.Length > width + 1) throw new InvalidDataException("Invalid INP material table width.");
                    var values = fields.Select(Number).ToArray();
                    if (values[0] <= 0 || elastic && (values[1] <= -1 || values[1] >= .5))
                        throw new InvalidDataException("Invalid INP material values; require positive modulus/density and -1 < nu < 0.5.");
                    if (values.Length == width + 1) current.TemperatureDependent = true;
                    return values.Length == width + 1 ? values : values.Concat([0d]).ToArray();
                }).ToArray();
                current.AddProperty(elastic ? new Elastic(table) : new Density(table));
            }
            else if (keyword == "*SOLID SECTION")
            {
                current = null; hasSections = true;
                if (!Supported(block, ["ELSET", "MATERIAL"], report)) continue;
                if (sections.Count >= 1000) throw new NotSupportedException("INP contains more than 1000 solid sections.");
                if (block.Rows.Length > 1) throw new InvalidDataException("Invalid INP solid-section data.");
                double thickness = 1;
                if (block.Rows.Length == 1 && block.Rows[0].Trim().Trim(',').Length != 0)
                {
                    thickness = Number(block.Rows[0].Trim().TrimEnd(','));
                    if (thickness <= 0) thickness = 1; // Matches the source reader's default thickness.
                }
                sections.Add(new(Required(block, "MATERIAL"), Required(block, "ELSET"), thickness));
            }
            else if (!OtherMaterialProperties.Contains(keyword)) current = null;
        }
        var supported = materials.Where(m => m.Properties.OfType<Elastic>().Any()).ToArray();
        foreach (var material in materials.Except(supported))
            report?.Invoke("Skipped material " + material.Name + " because it has no supported isotropic elasticity.");
        return new(supported, sections.ToArray(), hasSections, hasMaterials);
    }

    internal static void Assign(FeModel model, Definitions definitions, Action<string>? report)
    {
        foreach (var section in definitions.Sections)
        {
            var material = model.Materials.Values.SingleOrDefault(item => item.Name.Equals(section.Material, StringComparison.OrdinalIgnoreCase));
            var region = model.Mesh.ElementSets.Values.SingleOrDefault(item => item.Name.Equals(section.Region, StringComparison.OrdinalIgnoreCase));
            if (material == null || region == null || region.Labels.Length == 0)
            { report?.Invoke("Skipped solid section on " + section.Region + " because its material or element set is unavailable. Region remains unassigned."); continue; }
            string name = model.Sections.GetNextNumberedKey("Section");
            model.Sections.Add(name, new SolidSection(name, material.Name, region.Name, RegionTypeEnum.ElementSetName, section.Thickness, false));
        }
    }

    private static bool Supported(Block block, string[] allowed, Action<string>? report)
    {
        if (block.Options.Keys.All(key => allowed.Contains(key, StringComparer.OrdinalIgnoreCase))) return true;
        report?.Invoke("Skipped " + block.Keyword + " block with unsupported options: " + string.Join(", ", block.Options.Keys.Where(key => !allowed.Contains(key, StringComparer.OrdinalIgnoreCase))) + ".");
        return false;
    }
    private static string Required(Block block, string key) => block.Options.TryGetValue(key, out string? value) && !string.IsNullOrWhiteSpace(value)
        ? value : throw new InvalidDataException("Invalid INP " + block.Keyword + ": missing " + key + ".");
    private static double Number(string text) => double.TryParse(text.Replace('D', 'E').Replace('d', 'e'), NumberStyles.Float,
        CultureInfo.InvariantCulture, out double value) && double.IsFinite(value) ? value : throw new InvalidDataException("Invalid INP material/section numeric value.");

    internal static IEnumerable<Block> Blocks(IEnumerable<string> lines)
    {
        string keyword = "";
        var options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var rows = new List<string>();
        bool collect = false;
        int depth = 0;
        foreach (string line in lines)
        {
            if (line.StartsWith('*'))
            {
                if (keyword.Length != 0) yield return new(keyword, options, rows.ToArray());
                var fields = line.Split(','); keyword = fields[0].Trim().ToUpperInvariant();
                options = new(StringComparer.OrdinalIgnoreCase); rows = [];
                if (keyword is "*END PART" or "*END ASSEMBLY" or "*END INSTANCE") depth = Math.Max(0, depth - 1);
                collect = depth == 0 && keyword is "*MATERIAL" or "*ELASTIC" or "*DENSITY" or "*SOLID SECTION" or "*STEP" or "*END STEP" or "*STATIC" or "*BOUNDARY" or "*CLOAD" or "*AMPLITUDE";
                if (keyword is "*PART" or "*ASSEMBLY" or "*INSTANCE") depth++;
                if (collect) foreach (string field in fields.Skip(1).Where(field => !string.IsNullOrWhiteSpace(field)))
                {
                    var pair = field.Split('=', 2);
                    if (!options.TryAdd(pair[0].Trim(), pair.Length == 2 ? pair[1].Trim().Trim('"', '\'') : ""))
                        throw new InvalidDataException("Invalid INP repeated analysis option.");
                }
            }
            else if (collect)
            {
                if (rows.Count >= 1000) throw new InvalidDataException("Invalid INP analysis block exceeds 1000 rows.");
                rows.Add(line);
            }
        }
        if (keyword.Length != 0) yield return new(keyword, options, rows.ToArray());
    }
}
