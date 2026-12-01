using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CaeMesh;

namespace PrePoMax.Application;

public sealed record InpStepSummary(
    int Index,
    string Kind,
    bool Nlgeom,
    string? Solver);

public sealed record InpOptimizationSummary(
    string SourceFileName,
    long ByteLength,
    string Sha256,
    int StepCount,
    InpStepSummary[] Steps,
    bool IsSupportedSingleStep,
    string? UnsupportedReason,
    bool HasNlgeom,
    bool HasContact,
    bool HasFriction,
    bool HasPlasticity,
    bool HasBeams,
    bool HasTies,
    int NodeCount,
    int SolidElementCount,
    int BeamElementCount,
    int OtherElementCount,
    string[] NodeSetNames,
    string[] ElementSetNames,
    string[] SurfaceNames,
    int[] ProtectedBeamNodeIds,
    int[] ProtectedContactNodeIds,
    int[] ProtectedTieNodeIds,
    int[] ProtectedBoundaryNodeIds,
    int[] AllProtectedNodeIds);

public sealed class InpScannedDeck
{
    public required InpOptimizationSummary Summary { get; init; }
    public required Dictionary<string, int[]> NodeSets { get; init; }
    public required Dictionary<string, int[]> ElementSets { get; init; }
    public required Dictionary<string, ProjectElementFace[]> ElementSurfaces { get; init; }
    public required Dictionary<string, int[]> NodeSurfaces { get; init; }
    public required Dictionary<int, int[]> SolidElementNodes { get; init; }
    public required Dictionary<int, string> SolidElementTypes { get; init; }
}

/// <summary>
/// Lossless verbatim INP scanner and coordinate-only patcher for the vertex-morphing
/// optimization workflow. Preserves contacts, beams, amplitudes, ties, and nonlinear step
/// cards byte-for-byte without FeModel round-tripping.
/// </summary>
public static class InpOptimizationScanner
{
    private static readonly Dictionary<string, int> SolidElementNodeCounts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["C3D4"] = 4,
        ["C3D6"] = 6,
        ["C3D8"] = 8,
        ["C3D8R"] = 8,
        ["C3D8I"] = 8,
        ["C3D10"] = 10,
        ["C3D15"] = 15,
        ["C3D20"] = 20,
        ["C3D20R"] = 20,
    };

    private static readonly Dictionary<string, int> BeamElementNodeCounts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["B31"] = 2,
        ["B31R"] = 2,
        ["B32"] = 3,
        ["B32R"] = 3,
        ["T3D2"] = 2,
        ["T3D3"] = 3,
    };

    public static FeMesh LoadBaselineSolidMesh(string inpPath) => InpMeshImport.Read(inpPath, allowExtendedSolids: true);

    public static InpScannedDeck Scan(string inpPath, string? displayFileName = null)
    {
        if (string.IsNullOrWhiteSpace(inpPath) || !File.Exists(inpPath))
            throw new FileNotFoundException("INP file not found.", inpPath);

        var fileInfo = new FileInfo(inpPath);
        string sha256;
        using (var fs = File.OpenRead(inpPath))
        {
            sha256 = Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
        }

        var nodeIds = new HashSet<int>();
        var solidElemNodes = new Dictionary<int, int[]>();
        var solidElemTypes = new Dictionary<int, string>();
        var beamElemNodes = new Dictionary<int, int[]>();
        var otherElemNodes = new Dictionary<int, int[]>();

        var rawNodeSets = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);
        var rawElemSets = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);
        var nodeSetRefs = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var elemSetRefs = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var rawElemSurfaces = new Dictionary<string, List<(string Target, string Face)>>(StringComparer.OrdinalIgnoreCase);
        var rawNodeSurfaces = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        var contactSurfaceNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var tieSurfaceNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var boundaryTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rigidTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var steps = new List<InpStepSummary>();
        bool hasContact = false;
        bool hasFriction = false;
        bool hasPlasticity = false;
        bool hasTies = false;

        string keyword = "";
        string? currentSetName = null;
        string currentElemType = "";
        string currentSurfType = "ELEMENT";
        bool currentGenerate = false;
        bool inStep = false;
        bool curStepNlgeom = false;
        string? curStepKind = null;
        string? curStepSolver = null;
        var pendingElemInts = new List<int>();
        bool pendingOtherContinuation = false;
        int pendingOtherElemId = 0;
        var pendingOtherNodes = new List<int>();

        void AddIntSet(Dictionary<string, HashSet<int>> dict, string? name, IEnumerable<int> values)
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            if (!dict.TryGetValue(name, out var set)) dict[name] = set = [];
            set.UnionWith(values);
        }

        void FlushOtherElement()
        {
            if (pendingOtherElemId > 0 && pendingOtherNodes.Count > 0)
            {
                otherElemNodes[pendingOtherElemId] = pendingOtherNodes.ToArray();
            }
            pendingOtherElemId = 0;
            pendingOtherNodes.Clear();
            pendingOtherContinuation = false;
        }

        foreach (string rawLine in File.ReadLines(inpPath))
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith("**", StringComparison.Ordinal))
                continue;

            if (line.StartsWith('*'))
            {
                FlushOtherElement();
                pendingElemInts.Clear();

                string[] parts = line.Split(',');
                keyword = parts[0].Trim().ToUpperInvariant();
                var opts = ParseOptions(parts);

                currentSetName = null;
                currentGenerate = opts.ContainsKey("GENERATE");

                if (keyword == "*STEP")
                {
                    inStep = true;
                    curStepNlgeom = opts.ContainsKey("NLGEOM") &&
                        !opts["NLGEOM"].Equals("NO", StringComparison.OrdinalIgnoreCase);
                    curStepKind = null;
                    curStepSolver = null;
                }
                else if (keyword == "*END STEP")
                {
                    if (inStep)
                    {
                        steps.Add(new InpStepSummary(
                            steps.Count + 1,
                            curStepKind ?? "Unknown",
                            curStepNlgeom,
                            curStepSolver));
                    }
                    inStep = false;
                }
                else if (inStep && keyword is "*STATIC" or "*FREQUENCY" or "*BUCKLE" or "*DYNAMIC" or "*HEAT TRANSFER" or "*COUPLED TEMPERATURE-DISPLACEMENT" or "*UNCOUPLED TEMPERATURE-DISPLACEMENT")
                {
                    curStepKind = keyword[1..];
                    if (opts.TryGetValue("SOLVER", out string? solverVal) && !string.IsNullOrWhiteSpace(solverVal))
                        curStepSolver = solverVal.Trim();
                }
                else if (keyword == "*NODE")
                {
                    opts.TryGetValue("NSET", out currentSetName);
                }
                else if (keyword == "*ELEMENT")
                {
                    currentElemType = opts.GetValueOrDefault("TYPE", "").Trim().ToUpperInvariant();
                    opts.TryGetValue("ELSET", out currentSetName);
                }
                else if (keyword == "*NSET")
                {
                    opts.TryGetValue("NSET", out currentSetName);
                }
                else if (keyword == "*ELSET")
                {
                    opts.TryGetValue("ELSET", out currentSetName);
                }
                else if (keyword == "*SURFACE")
                {
                    opts.TryGetValue("NAME", out currentSetName);
                    currentSurfType = opts.GetValueOrDefault("TYPE", "ELEMENT").Trim().ToUpperInvariant();
                }
                else if (keyword == "*CONTACT PAIR")
                {
                    hasContact = true;
                }
                else if (keyword == "*FRICTION")
                {
                    hasFriction = true;
                }
                else if (keyword == "*PLASTIC")
                {
                    hasPlasticity = true;
                }
                else if (keyword == "*TIE")
                {
                    hasTies = true;
                }
                else if (keyword == "*RIGID BODY")
                {
                    if (opts.TryGetValue("NSET", out string? rn) && !string.IsNullOrWhiteSpace(rn)) rigidTargets.Add(rn);
                    if (opts.TryGetValue("REF NODE", out string? rref) && !string.IsNullOrWhiteSpace(rref)) rigidTargets.Add(rref);
                    if (opts.TryGetValue("ROT NODE", out string? rrot) && !string.IsNullOrWhiteSpace(rrot)) rigidTargets.Add(rrot);
                }
                continue;
            }

            bool trailingComma = line.EndsWith(',');
            string[] fields = line.TrimEnd(',').Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToArray();
            if (fields.Length == 0) continue;

            if (keyword == "*NODE")
            {
                if (int.TryParse(fields[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int nid) && nid > 0)
                {
                    nodeIds.Add(nid);
                    AddIntSet(rawNodeSets, currentSetName, [nid]);
                }
            }
            else if (keyword == "*ELEMENT")
            {
                if (SolidElementNodeCounts.TryGetValue(currentElemType, out int solidWidth))
                {
                    foreach (string f in fields)
                        if (int.TryParse(f, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
                            pendingElemInts.Add(v);
                    if (pendingElemInts.Count >= solidWidth + 1)
                    {
                        int eid = pendingElemInts[0];
                        int[] conn = pendingElemInts.Skip(1).Take(solidWidth).ToArray();
                        solidElemNodes[eid] = conn;
                        solidElemTypes[eid] = currentElemType;
                        AddIntSet(rawElemSets, currentSetName, [eid]);
                        pendingElemInts.Clear();
                    }
                }
                else if (BeamElementNodeCounts.TryGetValue(currentElemType, out int beamWidth))
                {
                    foreach (string f in fields)
                        if (int.TryParse(f, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
                            pendingElemInts.Add(v);
                    if (pendingElemInts.Count >= beamWidth + 1)
                    {
                        int eid = pendingElemInts[0];
                        int[] conn = pendingElemInts.Skip(1).Take(beamWidth).ToArray();
                        beamElemNodes[eid] = conn;
                        AddIntSet(rawElemSets, currentSetName, [eid]);
                        pendingElemInts.Clear();
                    }
                }
                else
                {
                    if (!pendingOtherContinuation)
                    {
                        FlushOtherElement();
                        if (int.TryParse(fields[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int eid) && eid > 0)
                        {
                            pendingOtherElemId = eid;
                            AddIntSet(rawElemSets, currentSetName, [eid]);
                            for (int i = 1; i < fields.Length; i++)
                                if (int.TryParse(fields[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out int nid) && nid > 0)
                                    pendingOtherNodes.Add(nid);
                        }
                    }
                    else
                    {
                        foreach (string f in fields)
                            if (int.TryParse(f, NumberStyles.Integer, CultureInfo.InvariantCulture, out int nid) && nid > 0)
                                pendingOtherNodes.Add(nid);
                    }
                    pendingOtherContinuation = trailingComma;
                    if (!trailingComma) FlushOtherElement();
                }
            }
            else if (keyword == "*NSET" && !string.IsNullOrWhiteSpace(currentSetName))
            {
                ParseSetLine(fields, currentGenerate, currentSetName, rawNodeSets, nodeSetRefs);
            }
            else if (keyword == "*ELSET" && !string.IsNullOrWhiteSpace(currentSetName))
            {
                ParseSetLine(fields, currentGenerate, currentSetName, rawElemSets, elemSetRefs);
            }
            else if (keyword == "*SURFACE" && !string.IsNullOrWhiteSpace(currentSetName))
            {
                if (currentSurfType == "NODE")
                {
                    if (!rawNodeSurfaces.TryGetValue(currentSetName, out var list))
                        rawNodeSurfaces[currentSetName] = list = [];
                    list.Add(fields[0]);
                }
                else if (fields.Length >= 2)
                {
                    if (!rawElemSurfaces.TryGetValue(currentSetName, out var list))
                        rawElemSurfaces[currentSetName] = list = [];
                    list.Add((fields[0], fields[1].ToUpperInvariant()));
                }
            }
            else if (keyword == "*CONTACT PAIR")
            {
                if (fields.Length >= 2)
                {
                    contactSurfaceNames.Add(fields[0]);
                    contactSurfaceNames.Add(fields[1]);
                }
            }
            else if (keyword == "*TIE")
            {
                if (fields.Length >= 2)
                {
                    tieSurfaceNames.Add(fields[0]);
                    tieSurfaceNames.Add(fields[1]);
                }
            }
            else if (keyword == "*BOUNDARY")
            {
                boundaryTargets.Add(fields[0]);
            }
        }
        FlushOtherElement();

        var resolvedNodeSets = ResolveAllSets(rawNodeSets, nodeSetRefs);
        var resolvedElemSets = ResolveAllSets(rawElemSets, elemSetRefs);

        // Resolve surfaces (element faces & node surfaces)
        var resolvedElemSurfaces = new Dictionary<string, ProjectElementFace[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, entries) in rawElemSurfaces)
        {
            var faces = new List<ProjectElementFace>();
            var dedup = new HashSet<(int, string)>();
            foreach (var (target, faceName) in entries)
            {
                if (!Enum.TryParse<FeFaceName>(faceName, true, out var feFace) || feFace == FeFaceName.Empty)
                    continue;
                string canonical = feFace.ToString();
                if (int.TryParse(target, NumberStyles.Integer, CultureInfo.InvariantCulture, out int singleElem))
                {
                    if (dedup.Add((singleElem, canonical)))
                        faces.Add(new ProjectElementFace(singleElem, canonical));
                }
                else if (resolvedElemSets.TryGetValue(target, out int[]? eids))
                {
                    foreach (int eid in eids)
                        if (dedup.Add((eid, canonical)))
                            faces.Add(new ProjectElementFace(eid, canonical));
                }
            }
            resolvedElemSurfaces[name] = faces.ToArray();
        }

        var resolvedNodeSurfaces = new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, entries) in rawNodeSurfaces)
        {
            var nodes = new HashSet<int>();
            foreach (string target in entries)
            {
                if (int.TryParse(target, NumberStyles.Integer, CultureInfo.InvariantCulture, out int nid))
                    nodes.Add(nid);
                else if (resolvedNodeSets.TryGetValue(target, out int[]? nids))
                    nodes.UnionWith(nids);
            }
            resolvedNodeSurfaces[name] = nodes.Order().ToArray();
        }

        // Collect protected nodes
        var protectedBeam = new HashSet<int>();
        foreach (int[] conn in beamElemNodes.Values) protectedBeam.UnionWith(conn);
        foreach (int[] conn in otherElemNodes.Values) protectedBeam.UnionWith(conn);

        HashSet<int> CollectSurfaceNodes(IEnumerable<string> surfNames)
        {
            var nodes = new HashSet<int>();
            foreach (string sname in surfNames)
            {
                if (resolvedNodeSurfaces.TryGetValue(sname, out int[]? nsNodes))
                    nodes.UnionWith(nsNodes);
                if (resolvedElemSurfaces.TryGetValue(sname, out var faces))
                {
                    foreach (var f in faces)
                    {
                        if (solidElemNodes.TryGetValue(f.ElementId, out int[]? conn) &&
                            solidElemTypes.TryGetValue(f.ElementId, out string? etype))
                        {
                            foreach (int nid in GetFaceNodes(etype, conn, f.Face))
                                nodes.Add(nid);
                        }
                        else if (beamElemNodes.TryGetValue(f.ElementId, out int[]? bconn))
                            nodes.UnionWith(bconn);
                        else if (otherElemNodes.TryGetValue(f.ElementId, out int[]? oconn))
                            nodes.UnionWith(oconn);
                    }
                }
            }
            return nodes;
        }

        var protectedContact = CollectSurfaceNodes(contactSurfaceNames);
        var protectedTie = CollectSurfaceNodes(tieSurfaceNames);

        var protectedBoundary = new HashSet<int>();
        foreach (string target in boundaryTargets.Concat(rigidTargets))
        {
            if (int.TryParse(target, NumberStyles.Integer, CultureInfo.InvariantCulture, out int nid))
                protectedBoundary.Add(nid);
            else if (resolvedNodeSets.TryGetValue(target, out int[]? nids))
                protectedBoundary.UnionWith(nids);
        }

        var allProtected = new HashSet<int>(protectedBeam);
        allProtected.UnionWith(protectedContact);
        allProtected.UnionWith(protectedTie);

        // Single-step v1 validation
        string? unsupportedReason = null;
        if (solidElemNodes.Count == 0)
            unsupportedReason = "No supported 3D solid elements (C3D4/C3D6/C3D8/C3D10/C3D15/C3D20) were found in the INP file.";
        else if (steps.Count == 0)
            unsupportedReason = "No *STEP definition was found in the INP file.";
        else if (steps.Count > 1)
            unsupportedReason = $"Multi-step INP detected ({steps.Count} steps). Single-step optimization is supported in v1; multi-step support is planned for v2.";
        else if (!steps[0].Kind.Equals("STATIC", StringComparison.OrdinalIgnoreCase))
            unsupportedReason = $"Step 1 is *{steps[0].Kind}; only *STATIC steps are supported in v1.";
        else if (hasPlasticity)
            unsupportedReason = "*PLASTIC material behavior detected. Only elastic / non-plastic models are supported in v1.";

        var summary = new InpOptimizationSummary(
            SourceFileName: displayFileName ?? fileInfo.Name,
            ByteLength: fileInfo.Length,
            Sha256: sha256,
            StepCount: steps.Count,
            Steps: steps.ToArray(),
            IsSupportedSingleStep: unsupportedReason == null,
            UnsupportedReason: unsupportedReason,
            HasNlgeom: steps.Any(s => s.Nlgeom),
            HasContact: hasContact,
            HasFriction: hasFriction,
            HasPlasticity: hasPlasticity,
            HasBeams: beamElemNodes.Count > 0,
            HasTies: hasTies,
            NodeCount: nodeIds.Count,
            SolidElementCount: solidElemNodes.Count,
            BeamElementCount: beamElemNodes.Count,
            OtherElementCount: otherElemNodes.Count,
            NodeSetNames: resolvedNodeSets.Keys.Order(StringComparer.OrdinalIgnoreCase).ToArray(),
            ElementSetNames: resolvedElemSets.Keys.Order(StringComparer.OrdinalIgnoreCase).ToArray(),
            SurfaceNames: resolvedElemSurfaces.Keys.Order(StringComparer.OrdinalIgnoreCase).ToArray(),
            ProtectedBeamNodeIds: protectedBeam.Order().ToArray(),
            ProtectedContactNodeIds: protectedContact.Order().ToArray(),
            ProtectedTieNodeIds: protectedTie.Order().ToArray(),
            ProtectedBoundaryNodeIds: protectedBoundary.Order().ToArray(),
            AllProtectedNodeIds: allProtected.Order().ToArray());

        return new InpScannedDeck
        {
            Summary = summary,
            NodeSets = resolvedNodeSets,
            ElementSets = resolvedElemSets,
            ElementSurfaces = resolvedElemSurfaces,
            NodeSurfaces = resolvedNodeSurfaces,
            SolidElementNodes = solidElemNodes,
            SolidElementTypes = solidElemTypes,
        };
    }

    /// <summary>
    /// Writes a copy of the verbatim INP file with ONLY the coordinates of updatedNodes patched in *NODE blocks.
    /// Every comment, keyword, contact card, beam card, and step card is preserved byte-for-byte.
    /// </summary>
    public static int PatchNodeCoordinates(
        string sourceInpPath,
        string destinationInpPath,
        IReadOnlyDictionary<int, (double X, double Y, double Z)> updatedNodes)
    {
        int patchedCount = 0;
        bool inNodeBlock = false;
        var culture = CultureInfo.InvariantCulture;

        using var reader = new StreamReader(sourceInpPath, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        using var writer = new StreamWriter(destinationInpPath, append: false, new UTF8Encoding(false));

        string? rawLine;
        while ((rawLine = reader.ReadLine()) != null)
        {
            string trimmed = rawLine.Trim();
            if (trimmed.StartsWith("**", StringComparison.Ordinal) || trimmed.Length == 0)
            {
                writer.WriteLine(rawLine);
                continue;
            }
            if (trimmed.StartsWith('*'))
            {
                string kw = trimmed.Split(',')[0].Trim().ToUpperInvariant();
                inNodeBlock = kw == "*NODE";
                writer.WriteLine(rawLine);
                continue;
            }
            if (inNodeBlock)
            {
                int comma = trimmed.IndexOf(',');
                if (comma > 0 &&
                    int.TryParse(trimmed[..comma].Trim(), NumberStyles.Integer, culture, out int nid) &&
                    updatedNodes.TryGetValue(nid, out var xyz))
                {
                    writer.WriteLine(string.Create(culture, $"{nid}, {xyz.X:G17}, {xyz.Y:G17}, {xyz.Z:G17}"));
                    patchedCount++;
                    continue;
                }
            }
            writer.WriteLine(rawLine);
        }

        return patchedCount;
    }

    private static Dictionary<string, string> ParseOptions(string[] headerParts)
    {
        var opts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 1; i < headerParts.Length; i++)
        {
            string token = headerParts[i].Trim();
            if (token.Length == 0) continue;
            int eq = token.IndexOf('=');
            if (eq < 0) opts[token] = "";
            else opts[token[..eq].Trim()] = token[(eq + 1)..].Trim().Trim('"', '\'');
        }
        return opts;
    }

    private static void ParseSetLine(
        string[] fields,
        bool generate,
        string setName,
        Dictionary<string, HashSet<int>> sets,
        Dictionary<string, HashSet<string>> refs)
    {
        if (!sets.TryGetValue(setName, out var target)) sets[setName] = target = [];
        if (generate && fields.Length is 2 or 3 &&
            int.TryParse(fields[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int start) &&
            int.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int end))
        {
            int step = fields.Length == 3 && int.TryParse(fields[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int inc) && inc > 0 ? inc : 1;
            for (int v = start; v <= end; v += step) target.Add(v);
            return;
        }
        foreach (string f in fields)
        {
            if (int.TryParse(f, NumberStyles.Integer, CultureInfo.InvariantCulture, out int id))
                target.Add(id);
            else
            {
                if (!refs.TryGetValue(setName, out var r)) refs[setName] = r = new(StringComparer.OrdinalIgnoreCase);
                r.Add(f);
            }
        }
    }

    private static Dictionary<string, int[]> ResolveAllSets(
        Dictionary<string, HashSet<int>> raw,
        Dictionary<string, HashSet<string>> refs)
    {
        var resolved = new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase);
        var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        int[] Resolve(string name)
        {
            if (resolved.TryGetValue(name, out int[]? cached)) return cached;
            if (!visiting.Add(name)) return [];
            var acc = new HashSet<int>();
            if (raw.TryGetValue(name, out var direct)) acc.UnionWith(direct);
            if (refs.TryGetValue(name, out var children))
            {
                foreach (string child in children)
                    if (raw.ContainsKey(child) || refs.ContainsKey(child))
                        acc.UnionWith(Resolve(child));
            }
            visiting.Remove(name);
            int[] arr = acc.Order().ToArray();
            resolved[name] = arr;
            return arr;
        }

        foreach (string name in raw.Keys.Concat(refs.Keys).Distinct(StringComparer.OrdinalIgnoreCase))
            Resolve(name);
        return resolved;
    }

    /// <summary>CalculiX/Abaqus face-to-local-node mapping for standard 3D solid elements.</summary>
    internal static int[] GetFaceNodes(string elementType, int[] conn, string faceName)
    {
        int[]? local = (elementType.ToUpperInvariant(), faceName.ToUpperInvariant()) switch
        {
            ("C3D4", "S1") => [0, 1, 2],
            ("C3D4", "S2") => [0, 1, 3],
            ("C3D4", "S3") => [1, 2, 3],
            ("C3D4", "S4") => [2, 0, 3],
            ("C3D10", "S1") => [0, 1, 2, 4, 5, 6],
            ("C3D10", "S2") => [0, 1, 3, 4, 8, 7],
            ("C3D10", "S3") => [1, 2, 3, 5, 9, 8],
            ("C3D10", "S4") => [2, 0, 3, 6, 7, 9],
            ("C3D6", "S1") => [0, 1, 2],
            ("C3D6", "S2") => [3, 4, 5],
            ("C3D6", "S3") => [0, 1, 4, 3],
            ("C3D6", "S4") => [1, 2, 5, 4],
            ("C3D6", "S5") => [2, 0, 3, 5],
            ("C3D15", "S1") => [0, 1, 2, 6, 7, 8],
            ("C3D15", "S2") => [3, 4, 5, 9, 10, 11],
            ("C3D15", "S3") => [0, 1, 4, 3, 6, 13, 9, 12],
            ("C3D15", "S4") => [1, 2, 5, 4, 7, 14, 10, 13],
            ("C3D15", "S5") => [2, 0, 3, 5, 8, 12, 11, 14],
            ("C3D8" or "C3D8R" or "C3D8I", "S1") => [0, 1, 2, 3],
            ("C3D8" or "C3D8R" or "C3D8I", "S2") => [4, 5, 6, 7],
            ("C3D8" or "C3D8R" or "C3D8I", "S3") => [0, 1, 5, 4],
            ("C3D8" or "C3D8R" or "C3D8I", "S4") => [1, 2, 6, 5],
            ("C3D8" or "C3D8R" or "C3D8I", "S5") => [2, 3, 7, 6],
            ("C3D8" or "C3D8R" or "C3D8I", "S6") => [3, 0, 4, 7],
            ("C3D20" or "C3D20R", "S1") => [0, 1, 2, 3, 8, 9, 10, 11],
            ("C3D20" or "C3D20R", "S2") => [4, 5, 6, 7, 12, 13, 14, 15],
            ("C3D20" or "C3D20R", "S3") => [0, 1, 5, 4, 8, 17, 12, 16],
            ("C3D20" or "C3D20R", "S4") => [1, 2, 6, 5, 9, 18, 13, 17],
            ("C3D20" or "C3D20R", "S5") => [2, 3, 7, 6, 10, 19, 14, 18],
            ("C3D20" or "C3D20R", "S6") => [3, 0, 4, 7, 11, 16, 15, 19],
            _ => null,
        };
        if (local == null) return conn;
        int[] result = new int[local.Length];
        for (int i = 0; i < local.Length; i++) result[i] = conn[local[i]];
        return result;
    }
}
