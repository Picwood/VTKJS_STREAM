using System.Globalization;
using System.Text.RegularExpressions;
using CaeMesh;

namespace Mustelem.Application;

/// <summary>Tolerant mesh extraction from supported Abaqus/CalculiX input syntax.</summary>
internal static class InpMeshImport
{
    // Node order follows the production INP reader: no reordering for these topologies.
    // Each type gets its own part ID so the solver element type survives as a part property.
    private sealed record ElementKind(int Nodes, int PartId, Func<int, int[], FeElement> Create, Action<MeshPart>? Configure = null);
    private static readonly Dictionary<string, ElementKind> ElementKinds = new()
    {
        ["C3D4"] = new(4, 1, (id, nodes) => new LinearTetraElement(id, nodes)),
        ["C3D8"] = new(8, 2, (id, nodes) => new LinearHexaElement(id, nodes)),
        ["C3D8R"] = new(8, 3, (id, nodes) => new LinearHexaElement(id, nodes), part => part.LinearHexaType = FeElementTypeLinearHexa.C3D8R),
        ["C3D10"] = new(10, 4, (id, nodes) => new ParabolicTetraElement(id, nodes), part => part.ParabolicTetraType = FeElementTypeParabolicTetra.C3D10),
        ["C3D15"] = new(15, 5, (id, nodes) => new ParabolicWedgeElement(id, nodes), part => part.ParabolicWedgeType = FeElementTypeParabolicWedge.C3D15),
        ["C3D20"] = new(20, 6, (id, nodes) => new ParabolicHexaElement(id, nodes), part => part.ParabolicHexaType = FeElementTypeParabolicHexa.C3D20),
        ["C3D20R"] = new(20, 7, (id, nodes) => new ParabolicHexaElement(id, nodes), part => part.ParabolicHexaType = FeElementTypeParabolicHexa.C3D20R),
        // M10 shell topologies (PartId = -1 so disconnected shells flood-fill into distinct parts)
        ["S3"] = new(3, -1, (id, nodes) => new LinearTriangleElement(id, nodes), part => part.LinearTriaType = FeElementTypeLinearTria.S3),
        ["S6"] = new(6, -1, (id, nodes) => new ParabolicTriangleElement(id, nodes), part => part.ParabolicTriaType = FeElementTypeParabolicTria.S6),
        ["S4"] = new(4, -1, (id, nodes) => new LinearQuadrilateralElement(id, nodes), part => part.LinearQuadType = FeElementTypeLinearQuad.S4),
        ["S4R"] = new(4, -1, (id, nodes) => new LinearQuadrilateralElement(id, nodes), part => part.LinearQuadType = FeElementTypeLinearQuad.S4R),
        ["S8"] = new(8, -1, (id, nodes) => new ParabolicQuadrilateralElement(id, nodes), part => part.ParabolicQuadType = FeElementTypeParabolicQuad.S8),
        ["S8R"] = new(8, -1, (id, nodes) => new ParabolicQuadrilateralElement(id, nodes), part => part.ParabolicQuadType = FeElementTypeParabolicQuad.S8R),
    };

    private static readonly Dictionary<string, ElementKind> ExtendedElementKinds = new(ElementKinds)
    {
        ["C3D6"] = new(6, 8, (id, nodes) => new LinearWedgeElement(id, nodes), part => part.LinearWedgeType = FeElementTypeLinearWedge.C3D6),
        ["C3D8I"] = new(8, 9, (id, nodes) => new LinearHexaElement(id, nodes)),
    };

    internal static FeMesh Read(string path, Action<string>? report = null, bool allowExtendedSolids = false)
    {
        var activeKinds = allowExtendedSolids ? ExtendedElementKinds : ElementKinds;
        var nodes = new Dictionary<int, FeNode>();
        var elements = new Dictionary<int, FeElement>();
        var nodeSets = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);
        var elementSets = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);
        var nodeReferences = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var elementReferences = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var surfaceDefinitions = new Dictionary<string, Dictionary<FeFaceName, List<string>>>(StringComparer.OrdinalIgnoreCase);
        var shellTypeByElementId = new Dictionary<int, string>();
        var shellElementIdsByType = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);
        var pending = new List<int>();
        var skippedElements = new HashSet<int>();
        var scope = new Stack<string>();
        bool skippingElement = false, skippedContinuation = false, unsupportedSystem = false, withinStep = false;
        var notices = new HashSet<string>(StringComparer.Ordinal);
        void Notice(string message) { if (notices.Add(message)) report?.Invoke(message); }
        string keyword = "", elementType = "";
        string? setName = null;
        bool generate = false;
        int surfaceRecords = 0;
        int Id(string value) => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) && id > 0
            ? id : throw new InvalidDataException("INP IDs must be positive integers.");
        void AddSet(Dictionary<string, HashSet<int>> sets, string? name, IEnumerable<int> ids)
        {
            if (name == null) return;
            if (!sets.TryGetValue(name, out var values)) sets.Add(name, values = new HashSet<int>());
            values.UnionWith(ids);
            if (values.Count > 5_000_000) throw new NotSupportedException("INP set exceeds 5000000 entries.");
        }
        foreach (string raw in ReadLines(path))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("**")) continue;
            if (line.StartsWith('*'))
            {
                if (pending.Count != 0) throw new InvalidDataException("Incomplete INP element connectivity.");
                var header = line.Split(',').Select(s => s.Trim()).ToArray();
                keyword = header[0].ToUpperInvariant();
                skippingElement = false; skippedContinuation = false;
                // Scoped IDs and instance transformations require assembly-aware remapping.
                // Never flatten those coordinates into a plausible but incorrect global mesh.
                if (keyword is "*PART" or "*ASSEMBLY" or "*INSTANCE")
                {
                    scope.Push(keyword[1..]); Notice("Skipped scoped " + keyword + " definition (assembly remapping is not supported).");
                    keyword = "*SKIP"; continue;
                }
                if (keyword.StartsWith("*END ") && scope.Count > 0 && keyword[5..] == scope.Peek())
                { scope.Pop(); keyword = "*SKIP"; continue; }
                if (scope.Count > 0) { keyword = "*SKIP"; continue; }
                if (keyword == "*STEP") withinStep = true;
                if (keyword == "*END STEP") withinStep = false;
                if (withinStep && keyword is "*NODE" or "*ELEMENT" or "*NSET" or "*ELSET" or "*SURFACE")
                { Notice("Skipped model-level mesh keyword " + keyword + " inside STEP."); keyword = "*SKIP"; continue; }
                if (keyword == "*SYSTEM") unsupportedSystem = true;
                if (keyword == "*NODE" && unsupportedSystem)
                { Notice("Skipped *NODE after unsupported *SYSTEM coordinates."); keyword = "*SKIP"; continue; }
                var options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (string option in header.Skip(1).Where(s => s.Length != 0))
                {
                    var pair = option.Split('=', 2);
                    if (!options.TryAdd(pair[0].Trim(), pair.Length == 2 ? pair[1].Trim().Trim('"', '\'') : ""))
                        throw new InvalidDataException("Repeated INP option.");
                }
                string[] allowed = keyword switch
                {
                    "*HEADING" => Array.Empty<string>(), "*NODE" => new[] { "NSET" },
                    "*ELEMENT" => new[] { "TYPE", "ELSET" }, "*NSET" => new[] { "NSET", "GENERATE", "UNSORTED" },
                    "*ELSET" => new[] { "ELSET", "GENERATE", "UNSORTED" },
                    "*SURFACE" => new[] { "NAME", "TYPE" },
                    _ => Array.Empty<string>()
                };
                if (keyword is "*MATERIAL" or "*ELASTIC" or "*DENSITY" or "*SOLID SECTION" or "*STEP" or "*END STEP" or "*STATIC" or "*BOUNDARY" or "*CLOAD" or "*AMPLITUDE")
                { keyword = "*SKIP"; continue; }
                if (keyword is not ("*HEADING" or "*NODE" or "*ELEMENT" or "*NSET" or "*ELSET" or "*SURFACE"))
                { Notice("Skipped unsupported INP keyword " + keyword + "."); keyword = "*SKIP"; continue; }
                if (options.Keys.Any(k => !allowed.Contains(k, StringComparer.OrdinalIgnoreCase)))
                { Notice("Skipped " + keyword + " block with unsupported options: " + string.Join(", ", options.Keys.Where(k => !allowed.Contains(k, StringComparer.OrdinalIgnoreCase))) + "."); keyword = "*SKIP"; continue; }
                setName = options.GetValueOrDefault(keyword switch { "*NODE" or "*NSET" => "NSET", "*SURFACE" => "NAME", _ => "ELSET" });
                if ((setName != null && string.IsNullOrWhiteSpace(setName)) || (keyword is "*NSET" or "*ELSET" && setName == null))
                    throw new InvalidDataException("Missing INP set name.");
                generate = options.ContainsKey("GENERATE");
                if (generate && options["GENERATE"].Length != 0) throw new InvalidDataException("GENERATE takes no value.");
                if (keyword == "*ELEMENT")
                {
                    elementType = options.GetValueOrDefault("TYPE", "").ToUpperInvariant();
                    if (!activeKinds.ContainsKey(elementType))
                    {
                        if (elementType.Length == 0) throw new InvalidDataException("Missing INP element TYPE.");
                        Notice("Skipped unsupported INP element type " + elementType + ".");
                        if (setName != null) { AddSet(elementSets, setName, []); }
                        skippingElement = true; keyword = "*SKIP";
                    }
                }
                else if (keyword == "*SURFACE")
                {
                    if (setName == null) throw new InvalidDataException("Missing INP surface name.");
                    if (!options.GetValueOrDefault("TYPE", "ELEMENT").Equals("ELEMENT", StringComparison.OrdinalIgnoreCase))
                    { Notice("Skipped unsupported INP surface type for " + setName + "."); keyword = "*SKIP"; continue; }
                    if (!surfaceDefinitions.ContainsKey(setName))
                    {
                        if (surfaceDefinitions.Count >= 1000) throw new NotSupportedException("INP contains more than 1000 surfaces.");
                        surfaceDefinitions.Add(setName, new Dictionary<FeFaceName, List<string>>());
                    }
                }
                continue;
            }
            if (keyword == "*SKIP")
            {
                if (skippingElement && !skippedContinuation)
                {
                    // Only the ID at the start of a new connectivity record is meaningful.
                    // Continuation records follow a trailing comma.
                    string first = line.Split(',')[0].Trim();
                    if (int.TryParse(first, out int skippedId) && skippedId > 0) skippedElements.Add(skippedId);
                }
                if (skippingElement) skippedContinuation = line.EndsWith(',');
                continue;
            }
            if (keyword == "*HEADING") continue;
            var fields = line.TrimEnd(',').Split(',').Select(s => s.Trim()).ToArray();
            if (fields.Any(string.IsNullOrEmpty)) throw new InvalidDataException("Empty INP data field.");
            if (keyword == "*NODE")
            {
                if (fields.Length is < 2 or > 4) throw new InvalidDataException("Invalid INP node record.");
                int id = Id(fields[0]);
                var xyz = new double[3];
                for (int i = 1; i < fields.Length; i++)
                    if (!double.TryParse(fields[i].Replace('D', 'E').Replace('d', 'e'), NumberStyles.Float, CultureInfo.InvariantCulture, out xyz[i - 1]) || !double.IsFinite(xyz[i - 1]))
                        throw new InvalidDataException("Invalid INP coordinate.");
                if (!nodes.TryAdd(id, new FeNode(id, xyz))) throw new InvalidDataException("Duplicate INP node ID.");
                AddSet(nodeSets, setName, new[] { id });
            }
            else if (keyword == "*ELEMENT")
            {
                pending.AddRange(fields.Select(Id));
                var kind = activeKinds[elementType];
                int width = kind.Nodes + 1;
                if (pending.Count > width) throw new InvalidDataException("Invalid INP connectivity width.");
                if (pending.Count == width)
                {
                    int id = pending[0];
                    var connectivity = pending.Skip(1).ToArray();
                    if (connectivity.Distinct().Count() != connectivity.Length) throw new InvalidDataException("Repeated INP element node.");
                    FeElement element = kind.Create(id, connectivity);
                    element.PartId = kind.PartId;
                    if (!elements.TryAdd(id, element)) throw new InvalidDataException("Duplicate INP element ID.");
                    if (kind.PartId == -1)
                    {
                        shellTypeByElementId[id] = elementType;
                        if (!shellElementIdsByType.TryGetValue(elementType, out var typedIds))
                            shellElementIdsByType[elementType] = typedIds = new HashSet<int>();
                        typedIds.Add(id);
                    }
                    AddSet(elementSets, setName, new[] { id });
                    pending.Clear();
                }
            }
            else if (keyword is "*NSET" or "*ELSET")
            {
                var sets = keyword == "*NSET" ? nodeSets : elementSets;
                var references = keyword == "*NSET" ? nodeReferences : elementReferences;
                if (generate)
                {
                    var ids = fields.Select(Id).ToArray();
                    if (ids.Length is not (2 or 3)) throw new InvalidDataException("Invalid generated INP set.");
                    int increment = ids.Length == 3 ? ids[2] : 1;
                    long distance = (long)ids[1] - ids[0];
                    if (distance < 0 || distance % increment != 0 || distance / increment >= 5_000_000)
                        throw new InvalidDataException("Invalid generated INP range.");
                    AddSet(sets, setName, Enumerable.Range(0, (int)(distance / increment) + 1).Select(i => (int)(ids[0] + (long)i * increment)));
                }
                else
                {
                    AddSet(sets, setName, Array.Empty<int>());
                    foreach (string value in fields)
                    {
                        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                            AddSet(sets, setName, new[] { Id(value) });
                        else
                        {
                            if (!references.TryGetValue(setName!, out var names))
                                references.Add(setName!, names = new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                            names.Add(value);
                        }
                    }
                }
            }
            else if (keyword == "*SURFACE")
            {
                if (fields.Length != 2 || !Enum.TryParse(fields[1], true, out FeFaceName face) ||
                    face == FeFaceName.Empty || !Enum.IsDefined(face))
                    throw new InvalidDataException("Element surface rows require an element set or ID and S1 through S6.");
                string source = fields[0];
                if (string.IsNullOrWhiteSpace(source) || ++surfaceRecords > 5_000_000)
                    throw new NotSupportedException("INP surface definition exceeds supported bounds.");
                var faces = surfaceDefinitions[setName!];
                if (!faces.TryGetValue(face, out var sources)) faces.Add(face, sources = new List<string>());
                sources.Add(source);
            }
            else throw new NotSupportedException("INP data requires a supported keyword.");
            if (nodes.Count > 5_000_000 || elements.Count > 5_000_000) throw new NotSupportedException("INP mesh exceeds 5000000 nodes/elements.");
        }
        if (elements.Count == 0) throw new NotSupportedException("INP contains no supported global solid elements. Unsupported definitions were skipped; scoped parts/assemblies require remapping.");
        if (scope.Count != 0) throw new InvalidDataException("Unclosed INP part/assembly scope.");
        if (pending.Count != 0 || nodes.Count == 0 || elements.Values.Any(e => e.NodeIds.Any(id => !nodes.ContainsKey(id))))
            throw new InvalidDataException("Incomplete INP mesh or unknown node reference.");
        ResolveReferences(nodeSets, nodeReferences);
        ResolveReferences(elementSets, elementReferences);
        foreach (var set in elementSets)
        {
            int removed = set.Value.RemoveWhere(id => skippedElements.Contains(id) && !elements.ContainsKey(id));
            if (removed > 0) Notice("Removed skipped elements from INP element set " + set.Key + ".");
        }
        if (nodeSets.Values.Any(set => set.Any(id => !nodes.ContainsKey(id))) || elementSets.Values.Any(set => set.Any(id => !elements.ContainsKey(id))))
            throw new InvalidDataException("Unknown INP set member.");
        int inverted = 0;
        var invertedIds = new List<int>();
        foreach (var element in elements.Values.OfType<FeElement3D>())
        {
            double volume = element.GetVolume(nodes);
            if (!double.IsFinite(volume) || volume == 0) throw new InvalidDataException("Degenerate INP volume element.");
            if (volume < 0) { inverted++; if (invertedIds.Count < 10) invertedIds.Add(element.Id); }
        }
        foreach (var element in elements.Values.OfType<FeElement2D>())
        {
            double area = element.GetArea(FeFaceName.S2, nodes);
            if (!double.IsFinite(area) || area <= 0) throw new InvalidDataException("Degenerate INP shell element.");
        }
        if (inverted > 0) Notice($"Retained {inverted} inverted volume elements (first IDs: {string.Join(", ", invertedIds)}). Review mesh quality before solving.");
        List<InpElementSet>? inpTypeSets = shellElementIdsByType.Count == 0
            ? null
            : shellElementIdsByType.Select(kv => new InpElementSet(kv.Key, new HashSet<string> { kv.Key }, kv.Value)).ToList();
        var mesh = inpTypeSets == null
            ? new FeMesh(nodes, elements, MeshRepresentation.Mesh)
            : new FeMesh(nodes, elements, MeshRepresentation.Mesh, inpTypeSets);
        foreach (MeshPart part in mesh.Parts.Values)
        {
            if (part.PartType == PartType.Shell && part.Labels.Length > 0 &&
                shellTypeByElementId.TryGetValue(part.Labels[0], out var shellType) &&
                activeKinds.TryGetValue(shellType, out var shellKind))
            {
                shellKind.Configure?.Invoke(part);
            }
            else
            {
                activeKinds.Values.SingleOrDefault(kind => kind.PartId > 0 && kind.PartId == part.PartId)?.Configure?.Invoke(part);
            }
        }
        foreach (var set in nodeSets) mesh.NodeSets.Add(set.Key, new FeNodeSet(set.Key, set.Value.Order().ToArray()));
        foreach (var set in elementSets.Where(set => set.Value.Count > 0)) mesh.ElementSets.Add(set.Key, new FeElementSet(set.Key, set.Value.Order().ToArray()));
        int generatedSet = 0;
        foreach (var definition in surfaceDefinitions)
        {
            if (definition.Value.Values.SelectMany(items => items).Any(source =>
                int.TryParse(source, out int id) ? skippedElements.Contains(id) && !elements.ContainsKey(id) :
                elementSets.TryGetValue(source, out var ids) && ids.Count == 0))
            { Notice("Skipped INP surface " + definition.Key + " because its elements were skipped."); continue; }
            if (definition.Value.Count == 0) throw new InvalidDataException("INP surface has no element faces.");
            var surface = new FeSurface(definition.Key);
            foreach (var face in definition.Value)
            {
                var labels = new HashSet<int>();
                string? reusableName = null;
                foreach (string source in face.Value)
                {
                    if (int.TryParse(source, NumberStyles.Integer, CultureInfo.InvariantCulture, out int elementId))
                    {
                        if (elementId <= 0 || !elements.ContainsKey(elementId))
                            throw new InvalidDataException("Unknown element ID in INP surface.");
                        labels.Add(elementId);
                    }
                    else
                    {
                        if (!elementSets.TryGetValue(source, out var sourceSet) || sourceSet.Count == 0)
                            throw new InvalidDataException("Unknown or empty element set in INP surface.");
                        labels.UnionWith(sourceSet);
                        if (face.Value.Count == 1)
                            reusableName = elementSets.Keys.First(name => name.Equals(source, StringComparison.OrdinalIgnoreCase));
                    }
                }
                foreach (int elementId in labels)
                    try { elements[elementId].GetNodeIdsFromFaceName(face.Key); }
                    catch (NotSupportedException ex) { throw new InvalidDataException("INP surface face is invalid for its element type.", ex); }
                string elementSetName = reusableName ?? "__surface_" + ++generatedSet + "_" + face.Key;
                if (reusableName == null)
                {
                    while (mesh.ElementSets.Keys.Any(name => name.Equals(elementSetName, StringComparison.OrdinalIgnoreCase)))
                        elementSetName = "__surface_" + ++generatedSet + "_" + face.Key;
                    mesh.ElementSets.Add(elementSetName, new FeElementSet(elementSetName, labels.Order().ToArray()));
                }
                surface.AddElementFace(face.Key, elementSetName);
            }
            mesh.Surfaces.Add(surface.Name, surface);
        }
        return mesh;
    }
    private static void ResolveReferences(Dictionary<string, HashSet<int>> sets, Dictionary<string, HashSet<string>> references)
    {
        var resolved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        HashSet<int> Resolve(string name, int depth)
        {
            if (!sets.TryGetValue(name, out var values)) throw new InvalidDataException("Unknown named INP set reference.");
            if (resolved.Contains(name)) return values;
            if (depth > 64 || !active.Add(name)) throw new InvalidDataException("Cyclic or excessively nested INP set reference.");
            if (references.TryGetValue(name, out var dependencies))
                foreach (string dependency in dependencies)
                {
                    values.UnionWith(Resolve(dependency, depth + 1));
                    if (values.Count > 5_000_000) throw new NotSupportedException("INP set exceeds 5000000 entries.");
                }
            active.Remove(name);
            resolved.Add(name);
            return values;
        }
        foreach (string name in sets.Keys) Resolve(name, 0);
    }

    internal static IEnumerable<string> ReadLines(string path) => SingleUntransformedInstance(LogicalLines(ReadIncludedLines(path)));

    // A single untransformed instance has the same global coordinates and IDs as its part.
    // Validate the complete wrapper before yielding any mesh. Other assemblies retain the
    // scoped-skip behavior; multiple instances must never share an unremapped ID space.
    private static IEnumerable<string> SingleUntransformedInstance(IEnumerable<string> lines)
    {
        int parts = 0, instances = 0;
        string? partName = null, instancePart = null;
        bool inPart = false, inInstance = false, transformed = false, globalMesh = false;
        string Keyword(string line) => line.Split(',')[0].Trim().ToUpperInvariant();
        string? Option(string line, string key) => line.Split(',').Skip(1).Select(item => item.Split('=', 2))
            .Where(pair => pair.Length == 2 && pair[0].Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
            .Select(pair => pair[1].Trim().Trim('"', '\'')).SingleOrDefault();
        foreach (string line in lines)
        {
            if (!line.StartsWith('*'))
            {
                if (inInstance) transformed = true;
                continue;
            }
            string keyword = Keyword(line);
            if (keyword == "*PART") { parts++; partName = Option(line, "NAME"); inPart = true; }
            else if (keyword == "*END PART") inPart = false;
            else if (keyword == "*INSTANCE") { instances++; instancePart = Option(line, "PART"); inInstance = true; }
            else if (keyword == "*END INSTANCE") inInstance = false;
            else if (keyword is "*NODE" or "*ELEMENT" && !inPart) globalMesh = true;
        }
        bool flatten = parts == 1 && instances == 1 && !inPart && !inInstance && !transformed && !globalMesh &&
            !string.IsNullOrWhiteSpace(partName) && partName.Equals(instancePart, StringComparison.OrdinalIgnoreCase);
        foreach (string line in lines)
        {
            if (flatten && line.StartsWith('*') && Keyword(line) is "*PART" or "*END PART" or "*ASSEMBLY" or "*END ASSEMBLY" or "*INSTANCE" or "*END INSTANCE") continue;
            yield return line;
        }
    }

    private static IEnumerable<string> LogicalLines(IEnumerable<string> source)
    {
        string? header = null;
        foreach (string raw in source)
        {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("**")) continue;
            if (header != null)
            {
                if (line.StartsWith('*')) throw new InvalidDataException("Incomplete INP keyword continuation.");
                header += line;
                if (!line.EndsWith(',')) { yield return header; header = null; }
            }
            else if (line.StartsWith('*') && line.EndsWith(',')) header = line;
            else yield return line;
        }
        if (header != null) throw new InvalidDataException("Incomplete INP keyword continuation.");
    }

    private static IEnumerable<string> ReadIncludedLines(string path)
    {
        var active = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        long bytes = 0;
        int files = 0;
        IEnumerable<string> Read(string source, int depth)
        {
            source = Path.GetFullPath(source);
            if (depth > 16 || ++files > 64 || !active.Add(source))
                throw new InvalidDataException("Cyclic or excessively nested INP includes.");
            if (!File.Exists(source)) throw new InvalidDataException("An INP include file is missing.");
            bytes += new FileInfo(source).Length;
            if (bytes > 512L * 1024 * 1024) throw new NotSupportedException("Combined INP input exceeds 512 MiB.");
            foreach (string line in File.ReadLines(source))
            {
                string keyword = line.TrimStart().Split(',')[0].Trim();
                if (!keyword.Equals("*INCLUDE", StringComparison.OrdinalIgnoreCase))
                {
                    yield return line;
                    continue;
                }
                var match = Regex.Match(line, "^\\s*\\*INCLUDE\\s*,\\s*INPUT\\s*=\\s*(?:\"([^\"]+)\"|'([^']+)'|([^,\"']+))\\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                if (!match.Success) throw new InvalidDataException("INP INCLUDE requires exactly INPUT=filename.");
                string filename = Enumerable.Range(1, 3).Select(i => match.Groups[i].Value).First(v => v.Length != 0).Trim();
                if (filename.Length == 0) throw new InvalidDataException("Missing INP include filename.");
                filename = filename.Replace('\\', Path.DirectorySeparatorChar);
                foreach (string included in Read(Path.Combine(Path.GetDirectoryName(source)!, filename), depth + 1)) yield return included;
            }
            active.Remove(source);
        }
        foreach (string line in Read(path, 0)) yield return line;
    }

}
