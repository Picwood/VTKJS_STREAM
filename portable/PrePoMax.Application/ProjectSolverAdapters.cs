using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CaeGlobals;
using CaeJob.Native;
using CaeMesh;
using CaeModel;
using FileInOut.Output;
using FileInOut.Output.Calculix;
using PrePoMax.Persistence;

namespace PrePoMax.Application;

public sealed record SolverCapability(
    string Id,
    string Name,
    bool Available,
    string Status,
    string? Version,
    bool CanExecuteHosted,
    bool CanExportHandoff,
    string[] SupportedSteps,
    string Notes);

public sealed record SolverCapabilitiesReport(
    SolverCapability[] Solvers,
    int MaxThreads,
    int DefaultTimeoutSeconds,
    int MaxTimeoutSeconds,
    int MaxConcurrentJobs);

/// <summary>M08-T03: Solver capability probing and bounded Code_Aster linear-static handoff export.</summary>
public static class ProjectSolverAdapters
{
    public const string CalculixId = "calculix";
    public const string CodeAsterId = "code_aster";

    public static SolverCapabilitiesReport ProbeCapabilities(string? configuredCcxPath = null,
        int maxThreads = 4, int defaultTimeoutSeconds = 120, int maxTimeoutSeconds = 300, int maxConcurrentJobs = 2)
    {
        var ccx = ProbeCalculix(configuredCcxPath);
        var aster = ProbeCodeAster();
        return new([ccx, aster], maxThreads, defaultTimeoutSeconds, maxTimeoutSeconds, maxConcurrentJobs);
    }

    public static string ResolveConfiguredCalculix(string? configuredCcxPath = null) =>
        NativeTool.Resolve("ccx", configuredCcxPath);

    /// <summary>
    /// Resolves the morph-optimization-enabled CalculiX binary (with PARDISO + PaStiX +
    /// resident geometry continuation), preferring PREPOMAX_WEB_CCX_OPTIM, then repo-local
    /// CalculiX/ccx_2.23_Optim/ccx_2.21_MT_pardiso_pastix_optim.
    /// </summary>
    public static string ResolveConfiguredOptimCalculix(string? configuredOptimCcxPath = null)
    {
        if (!string.IsNullOrWhiteSpace(configuredOptimCcxPath) && File.Exists(configuredOptimCcxPath))
            return Path.GetFullPath(configuredOptimCcxPath);

        string? envPath = Environment.GetEnvironmentVariable("PREPOMAX_WEB_CCX_OPTIM");
        if (!string.IsNullOrWhiteSpace(envPath) && File.Exists(envPath))
            return Path.GetFullPath(envPath);

        // Walk upward from current directory and AppContext.BaseDirectory looking for repo-local binary
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            var dir = new DirectoryInfo(start);
            for (int depth = 0; depth < 8 && dir != null; depth++, dir = dir.Parent)
            {
                string candidate = Path.Combine(dir.FullName, "CalculiX", "ccx_2.23_Optim", "ccx_2.21_MT_pardiso_pastix_optim");
                if (File.Exists(candidate)) return candidate;
            }
        }

        throw new FileNotFoundException(
            "Optimization-enabled CalculiX binary (ccx_2.21_MT_pardiso_pastix_optim) was not found. " +
            "Build it with CalculiX/ccx_2.23_Optim/CalculiX-Builder/build-pastix-optim.sh or set PREPOMAX_WEB_CCX_OPTIM.");
    }

    public static bool TryResolveOptimCalculix(string? configuredOptimCcxPath, out string? resolvedPath, out string? error)
    {
        try
        {
            resolvedPath = ResolveConfiguredOptimCalculix(configuredOptimCcxPath);
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            resolvedPath = null;
            error = ex.Message;
            return false;
        }
    }

    private static SolverCapability ProbeCalculix(string? configuredCcxPath)
    {
        try
        {
            string exe = NativeTool.Resolve("ccx", configuredCcxPath);
            string? version = ProbeVersionOutput(exe, "-v");
            return new SolverCapability(
                CalculixId,
                "CalculiX (ccx)",
                true,
                "available",
                version ?? "installed",
                CanExecuteHosted: true,
                CanExportHandoff: true,
                SupportedSteps: ["Static", "Frequency", "Buckle", "HeatTransfer", "UncoupledTempDisp", "CoupledTempDisp"],
                Notes: "Server-controlled CalculiX execution inside isolated project scratch directories, plus external .inp/.zip handoff.");
        }
        catch (Exception ex)
        {
            return new SolverCapability(
                CalculixId,
                "CalculiX (ccx)",
                false,
                "blocked_unavailable",
                null,
                CanExecuteHosted: false,
                CanExportHandoff: true,
                SupportedSteps: ["Static", "Frequency", "Buckle", "HeatTransfer", "UncoupledTempDisp", "CoupledTempDisp"],
                Notes: $"CalculiX binary unavailable on this host ({ex.Message}); external .inp/.zip handoff remains available.");
        }
    }

    private static SolverCapability ProbeCodeAster()
    {
        foreach (string binary in new[] { "run_aster", "as_run" })
        {
            try
            {
                string exe = NativeTool.Resolve(binary, null);
                string? version = ProbeVersionOutput(exe, "--version");
                return new SolverCapability(
                    CodeAsterId,
                    "Code_Aster",
                    true,
                    "available_unqualified",
                    version ?? "installed",
                    CanExecuteHosted: false,
                    CanExportHandoff: true,
                    SupportedSteps: ["Static"],
                    Notes: "Code_Aster binary detected, but hosted execution remains gated until differential qualification against CalculiX passes. Bounded linear-static .comm handoff export is available.");
            }
            catch { }
        }
        return new SolverCapability(
            CodeAsterId,
            "Code_Aster",
            false,
            "blocked_unavailable",
            null,
            CanExecuteHosted: false,
            CanExportHandoff: true,
            SupportedSteps: ["Static"],
            Notes: "Code_Aster (run_aster / as_run) is not installed on this host (blocked_unavailable). Bounded linear-static solid and layered composite shell (DKT / DEFI_COMPOSITE / ELAS_ORTH) .comm + .msh handoff export is available for external execution.");
    }

    private static string? ProbeVersionOutput(string executable, string argument)
    {
        try
        {
            using var proc = new Process
            {
                StartInfo = new ProcessStartInfo(executable, argument)
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };
            proc.Start();
            string stdout = proc.StandardOutput.ReadToEnd();
            string stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit(3000);
            string combined = (stdout + "\n" + stderr).Trim();
            var match = Regex.Match(combined, @"Version\s+([0-9]+(?:\.[0-9]+)*)", RegexOptions.IgnoreCase);
            if (match.Success) return match.Groups[1].Value;
            string firstLine = combined.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? "";
            return firstLine.Length > 0 ? firstLine[..Math.Min(64, firstLine.Length)] : null;
        }
        catch { return null; }
    }

    /// <summary>Builds a bounded Code_Aster linear-elastic static solid or layered composite shell handoff bundle (.zip).</summary>
    public static byte[] BuildCodeAsterHandoffZip(ReopenedStaticProject project, string projectName, int revision)
    {
        var model = project.Model;
        var activeSteps = model.StepCollection.StepsList.Where(s => s.Active && s.RunAnalysis).ToArray();
        if (activeSteps.Length != 1 || activeSteps[0].GetType() != typeof(StaticStep))
            throw new NotSupportedException("Code_Aster handoff currently supports exactly one active linear Static step.");
        var step = (StaticStep)activeSteps[0];
        if (step.Nlgeom)
            throw new NotSupportedException("Code_Aster handoff currently supports linear-static (NLGEOM=false) models only.");
        if (model.ContactPairs.Count > 0 || model.Constraints.Count > 0 || model.InitialConditions.Count > 0 || step.DefinedFields.Count > 0)
            throw new NotSupportedException("Code_Aster handoff currently supports linear-static solid/shell models without contacts, constraints, or thermal fields.");
        if (!ProjectSections.Coverage(model).CanSolve)
            throw new NotSupportedException("Assign active sections and active materials to every active element before exporting a Code_Aster handoff.");

        foreach (var material in model.Materials.Values)
        {
            if (material.TemperatureDependent || material.Properties.OfType<Plastic>().Any())
                throw new NotSupportedException($"Material '{material.Name}' uses plasticity or temperature tables outside the bounded Code_Aster linear-elastic handoff subset.");
        }

        bool hasShells = model.Mesh.Elements.Values.Any(e => e is FeElement2D) ||
                         model.Sections.Values.Any(s => s is ShellSection) ||
                         model.Materials.Values.Any(m => m.Properties.Any(p => p is ElasticLamina));
        if (hasShells)
            return BuildCompositeShellCodeAsterHandoffZip(model, step, projectName, revision);

        string commText = GenerateCodeAsterComm(model, step);
        string inpText = StaticModelMetadata.ExportInput(model);

        byte[] commBytes = new UTF8Encoding(false).GetBytes(commText);
        byte[] inpBytes = new UTF8Encoding(false).GetBytes(inpText);
        var manifest = new
        {
            adapter = CodeAsterId,
            adapterVersion = "m08-linear-static-preview",
            executionStatus = "blocked_unavailable",
            qualificationStatus = "unqualified_handoff_only",
            projectName,
            revision,
            unitSystem = model.UnitSystem.UnitSystemType.ToString(),
            stepName = step.Name,
            stepKind = "Static",
            files = new
            {
                commandFile = new { name = "analysis.comm", bytes = commBytes.Length, sha256 = Sha256Hex(commBytes) },
                meshDeck = new { name = "model.inp", bytes = inpBytes.Length, sha256 = Sha256Hex(inpBytes) }
            },
            notes = "Code_Aster is not executed on this host. Convert model.inp mesh groups to MED (.rmed) and run analysis.comm on a qualified Code_Aster installation."
        };
        byte[] manifestBytes = JsonSerializer.SerializeToUtf8Bytes(manifest, new JsonSerializerOptions { WriteIndented = true });
        string readme = $"""
            PrePoMax Web — Code_Aster Linear-Static Handoff Bundle (Preview)
            ================================================================
            Project : {projectName} (revision {revision})
            Units   : {model.UnitSystem.UnitSystemType}
            Step    : {step.Name} (Linear Static 3D)

            Status:
              - Code_Aster execution is NOT available on the server host (blocked_unavailable).
              - This handoff is an unqualified linear-elastic solid preview (.comm + .inp mesh reference).
              - Differential qualification against CalculiX 2.21 requires a host with Code_Aster installed.

            Contents:
              1. analysis.comm  — Code_Aster command file (3D linear elasticity, BCs, loads)
              2. model.inp      — Source mesh and named sets in Abaqus/CalculiX syntax
              3. manifest.json  — Machine-readable handoff manifest with SHA-256 digests
            """;

        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteZipEntry(zip, "analysis.comm", commBytes);
            WriteZipEntry(zip, "model.inp", inpBytes);
            WriteZipEntry(zip, "manifest.json", manifestBytes);
            WriteZipEntry(zip, "README.txt", new UTF8Encoding(false).GetBytes(readme));
        }
        return ms.ToArray();
    }

    private sealed class AsterElementGroup
    {
        public string Name = "";
        public Section Section = null!;
        public List<int> ElementIds = new();
        public double[]? Vector;
        public double RotationDeg;
        public bool IsShell;
    }

    private static byte[] BuildCompositeShellCodeAsterHandoffZip(FeModel model, StaticStep step, string projectName, int revision)
    {
        var inv = CultureInfo.InvariantCulture;
        static string R(double value) => value.ToString("G15", CultureInfo.InvariantCulture);

        string commText;
        string mshText;
        var warnings = new List<string>();
        int shellGroupCount;
        int compositeGroupCount;

        lock (StaticModelMetadata.EquationLock)
        {
            if (model.Parameters.Values.Count > 0) model.UpdateNCalcParameters();
            model.GetSectionAssignments(out var elementIdSectionId, out var sections);
            var orientations = model.GetElementMaterialOrientations();

            var groupsByKey = new Dictionary<string, AsterElementGroup>(StringComparer.Ordinal);
            foreach (var entry in model.Mesh.Elements.OrderBy(kv => kv.Key))
            {
                var elem = entry.Value;
                if (!elementIdSectionId.TryGetValue(entry.Key, out int secIdx) || secIdx < 0) continue;
                var section = sections[secIdx];
                bool isShell = elem is FeElement2D;
                double[]? vector = null;
                double rotation = 0;
                string key = section.Name;
                if (isShell)
                {
                    if (section is not ShellSection)
                        throw new NotSupportedException($"Shell element {entry.Key} has non-shell section '{section.Name}'.");
                    vector = ResolveCodeAsterReferenceVector(model, elem, orientations, out rotation, out string orientKey);
                    key += "|" + orientKey;
                }
                if (!groupsByKey.TryGetValue(key, out var grp))
                {
                    grp = new AsterElementGroup
                    {
                        Name = "G" + (groupsByKey.Count + 1),
                        Section = section,
                        Vector = vector,
                        RotationDeg = rotation,
                        IsShell = isShell
                    };
                    groupsByKey.Add(key, grp);
                }
                grp.ElementIds.Add(entry.Key);
            }

            var groups = groupsByKey.Values.ToList();
            var shellGroups = groups.Where(g => g.IsShell).ToList();
            var solidGroups = groups.Where(g => !g.IsShell).ToList();
            shellGroupCount = shellGroups.Count;
            compositeGroupCount = shellGroups.Count(g => g.Section is CompositeShellSection);

            // Collect corner/mesh nodes used by Gmsh MSH 2.2 representation (DKT uses 3-node trias & 4-node quads)
            var usedNodes = new SortedSet<int>();
            var shellNodes = new HashSet<int>();
            foreach (var grp in groups)
            {
                foreach (int elemId in grp.ElementIds)
                {
                    var elem = model.Mesh.Elements[elemId];
                    GetCodeAsterMshElement(elem, out _, out int[] mshNodes);
                    usedNodes.UnionWith(mshNodes);
                    if (grp.IsShell) shellNodes.UnionWith(mshNodes);
                }
            }
            var nodeIds = usedNodes.ToList();
            var nodeIndex = new Dictionary<int, int>(nodeIds.Count);
            for (int i = 0; i < nodeIds.Count; i++) nodeIndex[nodeIds[i]] = i + 1;

            var nodeGroups = new List<(string Name, int[] NodeIds)>();
            string AddNodeGroup(int[] ids)
            {
                string gName = "N" + (nodeGroups.Count + 1);
                nodeGroups.Add((gName, ids));
                return gName;
            }

            var body = new StringBuilder();
            body.AppendLine("model = AFFE_MODELE(MAILLAGE=mesh, AFFE=(");
            if (shellGroups.Count > 0)
                body.AppendLine($"    _F(GROUP_MA=({string.Join(", ", shellGroups.Select(g => $"'{g.Name}'"))},), PHENOMENE='MECANIQUE', MODELISATION='DKT'),");
            if (solidGroups.Count > 0)
                body.AppendLine($"    _F(GROUP_MA=({string.Join(", ", solidGroups.Select(g => $"'{g.Name}'"))},), PHENOMENE='MECANIQUE', MODELISATION='3D'),");
            body.AppendLine("))");
            body.AppendLine();

            var materialVars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string EmitMaterial(string matName)
            {
                if (materialVars.TryGetValue(matName, out var existingVar)) return existingVar;
                string varName = "mat" + (materialVars.Count + 1);
                materialVars[matName] = varName;
                var mat = model.Materials[matName];
                var densityProp = mat.Properties.OfType<Density>().SingleOrDefault();
                string rho = densityProp != null && densityProp.DensityTemp.Length > 0
                    ? ", RHO=" + R(densityProp.DensityTemp[0][0].Value)
                    : "";
                if (mat.Properties.OfType<ElasticLamina>().SingleOrDefault() is { } lamina)
                {
                    var r = lamina.LaminaConstantsTemp[0];
                    double e1 = r[ElasticLamina.YoungsModulus1Id].Value;
                    double e2 = r[ElasticLamina.YoungsModulus2Id].Value;
                    double v12 = r[ElasticLamina.PoissonsRatio12Id].Value;
                    double v23 = lamina.GetPoissonsRatio23(0);
                    double g12 = r[ElasticLamina.ShearModulus12Id].Value;
                    double g13 = r[ElasticLamina.ShearModulus13Id].Value;
                    double g23 = r[ElasticLamina.ShearModulus23Id].Value;
                    body.AppendLine($"{varName} = DEFI_MATERIAU(ELAS_ORTH=_F(E_L={R(e1)}, E_T={R(e2)}, E_N={R(e2)}, NU_LT={R(v12)}, NU_LN={R(v12)}, NU_TN={R(v23)}, G_LT={R(g12)}, G_LN={R(g13)}, G_TN={R(g23)}{rho}))   # {mat.Name}");
                }
                else if (mat.Properties.OfType<Elastic>().SingleOrDefault() is { } elastic)
                {
                    var r = elastic.YoungsPoissonsTemp[0];
                    body.AppendLine($"{varName} = DEFI_MATERIAU(ELAS=_F(E={R(r[0].Value)}, NU={R(r[1].Value)}{rho}))   # {mat.Name}");
                }
                else
                {
                    throw new NotSupportedException($"Material '{mat.Name}' has no Code_Aster-supported Elastic or ElasticLamina property.");
                }
                return varName;
            }

            var groupMaterial = new Dictionary<AsterElementGroup, string>();
            foreach (var grp in groups)
            {
                if (grp.Section is CompositeShellSection css)
                {
                    var layerItems = new List<string>();
                    foreach (var layer in css.GetSolverLayers())
                    {
                        string mv = EmitMaterial(layer.MaterialName);
                        layerItems.Add($"_F(EPAIS={R(layer.Thickness.Value)}, MATER={mv}, ORIENTATION={R(layer.Angle.Value + grp.RotationDeg)})");
                    }
                    string cmpName = "cmp_" + grp.Name;
                    body.AppendLine($"{cmpName} = DEFI_COMPOSITE(COUCHE=({string.Join(", ", layerItems)},))");
                    groupMaterial[grp] = cmpName;
                }
                else if (grp.Section is ShellSection sh)
                {
                    string mv = EmitMaterial(sh.MaterialName);
                    bool isOrtho = model.Materials[sh.MaterialName].Properties.OfType<ElasticLamina>().Any();
                    if (isOrtho)
                    {
                        string cmpName = "cmp_" + grp.Name;
                        body.AppendLine($"{cmpName} = DEFI_COMPOSITE(COUCHE=_F(EPAIS={R(sh.Thickness.Value)}, MATER={mv}, ORIENTATION={R(grp.RotationDeg)}))");
                        groupMaterial[grp] = cmpName;
                    }
                    else groupMaterial[grp] = mv;
                }
                else
                {
                    groupMaterial[grp] = EmitMaterial(grp.Section.MaterialName);
                }
            }

            body.AppendLine();
            body.AppendLine("materials = AFFE_MATERIAU(MAILLAGE=mesh, AFFE=(");
            foreach (var grp in groups)
                body.AppendLine($"    _F(GROUP_MA='{grp.Name}', MATER={groupMaterial[grp]}),");
            body.AppendLine("))");
            body.AppendLine();

            if (shellGroups.Count > 0)
            {
                body.AppendLine("elements = AFFE_CARA_ELEM(MODELE=model, COQUE=(");
                foreach (var grp in shellGroups)
                {
                    var sh = (ShellSection)grp.Section;
                    int ncou = sh is CompositeShellSection css ? css.GetSolverLayers().Count : 1;
                    double epais = sh is CompositeShellSection css2 ? css2.GetTotalThickness() : sh.Thickness.Value;
                    if (double.IsFinite(sh.Offset.Value) && Math.Abs(sh.Offset.Value) > 1e-12)
                        warnings.Add($"Shell offset ({R(sh.Offset.Value)}) on section '{sh.Name}' is not used by Code_Aster DKT handoff.");
                    double[] vec = grp.Vector ?? [1.0, 0.0, 0.0];
                    body.AppendLine($"    _F(GROUP_MA='{grp.Name}', EPAIS={R(epais)}, VECTEUR=({R(vec[0])}, {R(vec[1])}, {R(vec[2])}), COQUE_NCOU={ncou}),");
                }
                body.AppendLine("))");
                body.AppendLine();
            }

            var charges = new List<string>();
            int loadIdx = 0;
            foreach (var bc in step.BoundaryConditions.Values.Where(b => b.Active))
            {
                int[]? regNodes = ResolveRegionNodeIds(model, bc.RegionName, bc.RegionType);
                if (regNodes == null) continue;
                int[] meshShellNodes = regNodes.Where(n => nodeIndex.ContainsKey(n) && shellNodes.Contains(n)).Distinct().Order().ToArray();
                int[] meshSolidNodes = regNodes.Where(n => nodeIndex.ContainsKey(n) && !shellNodes.Contains(n)).Distinct().Order().ToArray();
                if (meshShellNodes.Length == 0 && meshSolidNodes.Length == 0) continue;

                var ddlItems = new List<string>();
                if (bc is FixedBC)
                {
                    if (meshShellNodes.Length > 0)
                        ddlItems.Add($"_F(GROUP_NO='{AddNodeGroup(meshShellNodes)}', DX=0.0, DY=0.0, DZ=0.0, DRX=0.0, DRY=0.0, DRZ=0.0)");
                    if (meshSolidNodes.Length > 0)
                        ddlItems.Add($"_F(GROUP_NO='{AddNodeGroup(meshSolidNodes)}', DX=0.0, DY=0.0, DZ=0.0)");
                }
                else if (bc is DisplacementRotation dr)
                {
                    var trans = new List<string>();
                    if (!double.IsNaN(dr.U1.Value)) trans.Add($"DX={(double.IsPositiveInfinity(dr.U1.Value) ? "0.0" : R(dr.U1.Value))}");
                    if (!double.IsNaN(dr.U2.Value)) trans.Add($"DY={(double.IsPositiveInfinity(dr.U2.Value) ? "0.0" : R(dr.U2.Value))}");
                    if (!double.IsNaN(dr.U3.Value)) trans.Add($"DZ={(double.IsPositiveInfinity(dr.U3.Value) ? "0.0" : R(dr.U3.Value))}");
                    var rots = new List<string>();
                    if (!double.IsNaN(dr.UR1.Value)) rots.Add($"DRX={(double.IsPositiveInfinity(dr.UR1.Value) ? "0.0" : R(dr.UR1.Value))}");
                    if (!double.IsNaN(dr.UR2.Value)) rots.Add($"DRY={(double.IsPositiveInfinity(dr.UR2.Value) ? "0.0" : R(dr.UR2.Value))}");
                    if (!double.IsNaN(dr.UR3.Value)) rots.Add($"DRZ={(double.IsPositiveInfinity(dr.UR3.Value) ? "0.0" : R(dr.UR3.Value))}");
                    if (meshShellNodes.Length > 0 && (trans.Count + rots.Count > 0))
                        ddlItems.Add($"_F(GROUP_NO='{AddNodeGroup(meshShellNodes)}', {string.Join(", ", trans.Concat(rots))})");
                    if (meshSolidNodes.Length > 0 && trans.Count > 0)
                        ddlItems.Add($"_F(GROUP_NO='{AddNodeGroup(meshSolidNodes)}', {string.Join(", ", trans)})");
                }
                if (ddlItems.Count > 0)
                {
                    string cName = "bc1_" + (++loadIdx);
                    body.AppendLine($"{cName} = AFFE_CHAR_MECA(MODELE=model, DDL_IMPO=({string.Join(", ", ddlItems)},))");
                    charges.Add(cName);
                }
            }

            foreach (var load in step.Loads.Values.Where(l => l.Active))
            {
                if (load is CLoad cf)
                {
                    int[]? regNodes = ResolveRegionNodeIds(model, cf.RegionName, cf.RegionType);
                    if (regNodes == null) continue;
                    int[] target = regNodes.Where(n => nodeIndex.ContainsKey(n)).Distinct().Order().ToArray();
                    if (target.Length == 0) continue;
                    string cName = "ld1_" + (++loadIdx);
                    body.AppendLine($"{cName} = AFFE_CHAR_MECA(MODELE=model, FORCE_NODALE=_F(GROUP_NO='{AddNodeGroup(target)}', FX={R(cf.F1.Value)}, FY={R(cf.F2.Value)}, FZ={R(cf.F3.Value)}))");
                    charges.Add(cName);
                }
                else if (load is DLoad dl && shellGroups.Count > 0)
                {
                    string cName = "ld1_" + (++loadIdx);
                    body.AppendLine($"{cName} = AFFE_CHAR_MECA(MODELE=model, FORCE_COQUE=_F(GROUP_MA=({string.Join(", ", shellGroups.Select(g => $"'{g.Name}'"))},), PRES={R(dl.Magnitude.Value)}))");
                    charges.Add(cName);
                }
            }

            body.AppendLine();
            string excit = charges.Count > 0
                ? $", EXCIT=({string.Join(", ", charges.Select(c => $"_F(CHARGE={c})"))},)"
                : "";
            string cara = shellGroups.Count > 0 ? ", CARA_ELEM=elements" : "";
            body.AppendLine($"res1 = MECA_STATIQUE(MODELE=model, CHAM_MATER=materials{cara}{excit})");
            body.AppendLine("res1 = CALC_CHAMP(reuse=res1, RESULTAT=res1, CONTRAINTE=('EFGE_ELNO', 'SIEF_ELGA', 'SIGM_ELNO'))");
            body.AppendLine("IMPR_RESU(FORMAT='MED', UNITE=80, RESU=_F(RESULTAT=res1, NOM_CHAM=('DEPL', 'EFGE_ELNO', 'SIGM_ELNO')))");
            body.AppendLine("FIN()");

            // Assemble full .comm header + body
            var comm = new StringBuilder();
            comm.AppendLine("# PrePoMax Web — Code_Aster layered composite shell (DKT) command deck");
            comm.AppendLine("# NOTE: Unqualified handoff preview (run_aster is unavailable on this host).");
            comm.AppendLine("DEBUT(LANG='EN')");
            comm.AppendLine();
            comm.AppendLine("mesh = LIRE_MAILLAGE(FORMAT='GMSH', UNITE=19)");
            if (nodeGroups.Count > 0)
            {
                comm.AppendLine("mesh = DEFI_GROUP(reuse=mesh, MAILLAGE=mesh, CREA_GROUP_NO=(");
                foreach (var ng in nodeGroups)
                    comm.AppendLine($"    _F(GROUP_MA='{ng.Name}'),");
                comm.AppendLine("))");
            }
            comm.AppendLine();
            comm.Append(body);
            commText = comm.ToString();

            // Write Gmsh MSH 2.2 mesh with exact physical groups for elements & node sets
            var msh = new StringBuilder();
            msh.AppendLine("$MeshFormat");
            msh.AppendLine("2.2 0 8");
            msh.AppendLine("$EndMeshFormat");
            msh.AppendLine("$PhysicalNames");
            msh.AppendLine((groups.Count + nodeGroups.Count).ToString(inv));
            int tag = 1;
            var groupTags = new Dictionary<AsterElementGroup, int>();
            foreach (var grp in groups)
            {
                groupTags[grp] = tag;
                msh.AppendLine($"{(grp.IsShell ? 2 : 3)} {tag++} \"{grp.Name}\"");
            }
            var nodeGroupTags = new List<int>(nodeGroups.Count);
            foreach (var ng in nodeGroups)
            {
                nodeGroupTags.Add(tag);
                msh.AppendLine($"0 {tag++} \"{ng.Name}\"");
            }
            msh.AppendLine("$EndPhysicalNames");
            msh.AppendLine("$Nodes");
            msh.AppendLine(nodeIds.Count.ToString(inv));
            foreach (int nid in nodeIds)
            {
                var n = model.Mesh.Nodes[nid];
                msh.AppendLine($"{nodeIndex[nid]} {R(n.X)} {R(n.Y)} {R(n.Z)}");
            }
            msh.AppendLine("$EndNodes");
            var elemLines = new StringBuilder();
            int elemCounter = 0;
            foreach (var grp in groups)
            {
                foreach (int eid in grp.ElementIds)
                {
                    GetCodeAsterMshElement(model.Mesh.Elements[eid], out int mshType, out int[] mshNodes);
                    elemLines.AppendLine($"{++elemCounter} {mshType} 2 {groupTags[grp]} {groupTags[grp]} {string.Join(" ", mshNodes.Select(n => nodeIndex[n]))}");
                }
            }
            for (int i = 0; i < nodeGroups.Count; i++)
            {
                foreach (int nid in nodeGroups[i].NodeIds)
                    elemLines.AppendLine($"{++elemCounter} 15 2 {nodeGroupTags[i]} {nodeGroupTags[i]} {nodeIndex[nid]}");
            }
            msh.AppendLine("$Elements");
            msh.AppendLine(elemCounter.ToString(inv));
            msh.Append(elemLines);
            msh.AppendLine("$EndElements");
            mshText = msh.ToString();
        }

        string inpText = StaticModelMetadata.ExportInput(model);
        byte[] commBytes = new UTF8Encoding(false).GetBytes(commText);
        byte[] mshBytes = new UTF8Encoding(false).GetBytes(mshText);
        byte[] inpBytes = new UTF8Encoding(false).GetBytes(inpText);

        var manifest = new
        {
            adapter = CodeAsterId,
            adapterVersion = "m10-composite-shell-handoff",
            executionStatus = "blocked_unavailable",
            qualificationStatus = "unqualified_handoff_only",
            projectName,
            revision,
            unitSystem = model.UnitSystem.UnitSystemType.ToString(),
            stepName = step.Name,
            stepKind = "Static",
            hasCompositeShells = compositeGroupCount > 0,
            shellGroupCount,
            compositeGroupCount,
            warnings = warnings.ToArray(),
            files = new
            {
                commandFile = new { name = "analysis.comm", bytes = commBytes.Length, sha256 = Sha256Hex(commBytes) },
                gmshMesh = new { name = "mesh.msh", bytes = mshBytes.Length, sha256 = Sha256Hex(mshBytes) },
                calculixReferenceDeck = new { name = "model.inp", bytes = inpBytes.Length, sha256 = Sha256Hex(inpBytes) }
            },
            notes = "Code_Aster (run_aster / as_run) is not installed on this host. Run analysis.comm with UNITE=19 pointing to mesh.msh on a qualified Code_Aster installation for numerical verification."
        };
        byte[] manifestBytes = JsonSerializer.SerializeToUtf8Bytes(manifest, new JsonSerializerOptions { WriteIndented = true });
        string readme = $"""
            PrePoMax Web — Code_Aster Layered Composite Shell (DKT) Handoff Bundle
            ======================================================================
            Project : {projectName} (revision {revision})
            Units   : {model.UnitSystem.UnitSystemType}
            Step    : {step.Name} (Linear Static DKT / DEFI_COMPOSITE)
            Groups  : {shellGroupCount} shell groups ({compositeGroupCount} composite)

            Status:
              - Code_Aster execution is NOT available on the server host (blocked_unavailable).
              - Qualification status: unqualified_handoff_only (awaiting live run_aster differential check against CalculiX).

            Contents:
              1. analysis.comm  — Code_Aster DKT / ELAS_ORTH / DEFI_COMPOSITE / AFFE_CARA_ELEM command deck
              2. mesh.msh       — Gmsh MSH 2.2 mesh with shell orientation groups (G1..) & BC node groups (N1..)
              3. model.inp      — Reference CalculiX composite deck for cross-solver comparison
              4. manifest.json  — Machine-readable handoff manifest with SHA-256 digests
            """;

        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteZipEntry(zip, "analysis.comm", commBytes);
            WriteZipEntry(zip, "mesh.msh", mshBytes);
            WriteZipEntry(zip, "model.inp", inpBytes);
            WriteZipEntry(zip, "manifest.json", manifestBytes);
            WriteZipEntry(zip, "README.txt", new UTF8Encoding(false).GetBytes(readme));
        }
        return ms.ToArray();
    }

    private static double[] ResolveCodeAsterReferenceVector(FeModel model, FeElement element,
        Dictionary<int, MaterialOrientation> orientations, out double rotation, out string key)
    {
        rotation = 0;
        if (!orientations.TryGetValue(element.Id, out var orientation))
        {
            key = "global";
            return [1.0, 0.0, 0.0];
        }
        rotation = orientation.RotationAngle.Value;
        CoordinateSystem? cs = null;
        if (orientation.CoordinateSystemName != CoordinateSystem.DefaultCoordinateSystemName)
            model.Mesh.CoordinateSystems.TryGetValue(orientation.CoordinateSystemName, out cs);

        if (cs == null || cs.Type == CoordinateSystemTypeEnum.Rectangular)
        {
            double[] axis = cs == null
                ? orientation.ReferenceAxis switch
                {
                    MaterialOrientationAxisEnum.X => [1.0, 0.0, 0.0],
                    MaterialOrientationAxisEnum.Y => [0.0, 1.0, 0.0],
                    _ => [0.0, 0.0, 1.0]
                }
                : (orientation.ReferenceAxis switch
                {
                    MaterialOrientationAxisEnum.X => cs.DirectionX(),
                    MaterialOrientationAxisEnum.Y => cs.DirectionY(),
                    _ => cs.DirectionZ()
                }).Coor;
            key = orientation.Name;
            return axis;
        }

        double[][]? axes = orientation.GetElementAxes(model.Mesh, element, 0, out _);
        rotation = 0;
        double[] a = axes != null ? axes[0] : [1.0, 0.0, 0.0];
        key = orientation.Name + ":" + string.Join(",", a.Select(c => Math.Round(c, 3).ToString(CultureInfo.InvariantCulture)));
        return a;
    }

    private static void GetCodeAsterMshElement(FeElement element, out int mshType, out int[] nodes)
    {
        int[] n = element.NodeIds;
        switch (element)
        {
            case LinearTriangleElement:
                mshType = 2; nodes = n[..3]; break;
            case ParabolicTriangleElement:
                // Code_Aster DKT uses 3-node triangles (corner nodes)
                mshType = 2; nodes = n[..3]; break;
            case LinearQuadrilateralElement:
                mshType = 3; nodes = n[..4]; break;
            case ParabolicQuadrilateralElement:
                // Code_Aster DKT uses 4-node quads (corner nodes)
                mshType = 3; nodes = n[..4]; break;
            case LinearTetraElement:
                mshType = 4; nodes = n[..4]; break;
            case ParabolicTetraElement:
                mshType = 11; nodes = n; break;
            case LinearHexaElement:
                mshType = 5; nodes = n[..8]; break;
            case ParabolicHexaElement:
                mshType = 5; nodes = n[..8]; break;
            case LinearWedgeElement:
                mshType = 6; nodes = n[..6]; break;
            case ParabolicWedgeElement:
                mshType = 6; nodes = n[..6]; break;
            default:
                throw new NotSupportedException($"Unsupported Code_Aster MSH element topology '{element.GetType().Name}'.");
        }
    }

    private static int[]? ResolveRegionNodeIds(FeModel model, string? regionName, RegionTypeEnum regionType)
    {
        if (string.IsNullOrWhiteSpace(regionName)) return null;
        if (regionType == RegionTypeEnum.NodeSetName && model.Mesh.NodeSets.TryGetValue(regionName, out var set))
            return set.Labels;
        if (regionType == RegionTypeEnum.SurfaceName && model.Mesh.Surfaces.TryGetValue(regionName, out var surface) &&
            surface.NodeSetName != null && model.Mesh.NodeSets.TryGetValue(surface.NodeSetName, out var surfSet))
            return surfSet.Labels;
        if (regionType == RegionTypeEnum.PartName && model.Mesh.Parts.TryGetValue(regionName, out var part))
            return part.NodeLabels;
        return null;
    }

    private static string GenerateCodeAsterComm(FeModel model, StaticStep step)
    {
        var sb = new StringBuilder();
        var inv = CultureInfo.InvariantCulture;
        sb.AppendLine("# PrePoMax Web — Code_Aster bounded linear-static 3D command deck");
        sb.AppendLine("# NOTE: Unqualified handoff preview; convert model.inp to MED before running.");
        sb.AppendLine("DEBUT(LANG='EN')");
        sb.AppendLine();
        sb.AppendLine("MAIL = LIRE_MAILLAGE(FORMAT='MED', UNITE=20)");
        sb.AppendLine("MODELE = AFFE_MODELE(MAILLAGE=MAIL, AFFE=_F(TOUT='OUI', PHENOMENE='MECANIQUE', MODELISATION='3D'))");
        sb.AppendLine();

        var matVars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int matIdx = 0;
        foreach (var mat in model.Materials.Values)
        {
            var elastic = mat.Properties.OfType<Elastic>().Single();
            var density = mat.Properties.OfType<Density>().SingleOrDefault();
            double e = elastic.YoungsPoissonsTemp[0][0].Value;
            double nu = elastic.YoungsPoissonsTemp[0][1].Value;
            string varName = $"MAT_{++matIdx}";
            matVars[mat.Name] = varName;
            string rhoPart = density != null ? $", RHO={density.DensityTemp[0][0].Value.ToString("G15", inv)}" : "";
            sb.AppendLine($"# Material: {mat.Name}");
            sb.AppendLine($"{varName} = DEFI_MATERIAU(ELAS=_F(E={e.ToString("G15", inv)}, NU={nu.ToString("G15", inv)}{rhoPart}))");
        }
        sb.AppendLine();

        var sectionAssignments = new List<string>();
        foreach (var sec in model.Sections.Values.OfType<SolidSection>().Where(s => s.Active))
        {
            if (matVars.TryGetValue(sec.MaterialName, out var mv))
                sectionAssignments.Add($"_F(GROUP_MA='{PyEscape(sec.RegionName)}', MATER={mv})");
        }
        sb.AppendLine($"CHAMMAT = AFFE_MATERIAU(MAILLAGE=MAIL, AFFE=({string.Join(", ", sectionAssignments)},))");
        sb.AppendLine();

        var ddlImpo = new List<string>();
        foreach (var bc in step.BoundaryConditions.Values.Where(b => b.Active))
        {
            if (bc is FixedBC)
            {
                ddlImpo.Add($"_F(GROUP_NO='{PyEscape(bc.RegionName)}', DX=0.0, DY=0.0, DZ=0.0)");
            }
            else if (bc is DisplacementRotation dr)
            {
                var comps = new List<string>();
                if (!double.IsNaN(dr.U1.Value)) comps.Add($"DX={(double.IsPositiveInfinity(dr.U1.Value) ? "0.0" : dr.U1.Value.ToString("G15", inv))}");
                if (!double.IsNaN(dr.U2.Value)) comps.Add($"DY={(double.IsPositiveInfinity(dr.U2.Value) ? "0.0" : dr.U2.Value.ToString("G15", inv))}");
                if (!double.IsNaN(dr.U3.Value)) comps.Add($"DZ={(double.IsPositiveInfinity(dr.U3.Value) ? "0.0" : dr.U3.Value.ToString("G15", inv))}");
                if (comps.Count > 0) ddlImpo.Add($"_F(GROUP_NO='{PyEscape(dr.RegionName)}', {string.Join(", ", comps)})");
            }
        }

        var forceNodale = new List<string>();
        var presRep = new List<string>();
        var forceFace = new List<string>();
        foreach (var load in step.Loads.Values.Where(l => l.Active))
        {
            switch (load)
            {
                case CLoad cf:
                    forceNodale.Add($"_F(GROUP_NO='{PyEscape(cf.RegionName)}', FX={cf.F1.Value.ToString("G15", inv)}, FY={cf.F2.Value.ToString("G15", inv)}, FZ={cf.F3.Value.ToString("G15", inv)})");
                    break;
                case DLoad dl:
                    presRep.Add($"_F(GROUP_MA='{PyEscape(dl.SurfaceName)}', PRES={dl.Magnitude.Value.ToString("G15", inv)})");
                    break;
                case STLoad st:
                    forceFace.Add($"_F(GROUP_MA='{PyEscape(st.SurfaceName)}', FX={st.F1.Value.ToString("G15", inv)}, FY={st.F2.Value.ToString("G15", inv)}, FZ={st.F3.Value.ToString("G15", inv)})");
                    break;
            }
        }

        var chargeArgs = new List<string> { "MODELE=MODELE" };
        if (ddlImpo.Count > 0) chargeArgs.Add($"DDL_IMPO=({string.Join(", ", ddlImpo)},)");
        if (forceNodale.Count > 0) chargeArgs.Add($"FORCE_NODALE=({string.Join(", ", forceNodale)},)");
        if (presRep.Count > 0) chargeArgs.Add($"PRES_REP=({string.Join(", ", presRep)},)");
        if (forceFace.Count > 0) chargeArgs.Add($"FORCE_FACE=({string.Join(", ", forceFace)},)");

        sb.AppendLine($"CHAR = AFFE_CHAR_MECA({string.Join(", ", chargeArgs)})");
        sb.AppendLine();
        sb.AppendLine("RESU = MECA_STATIQUE(MODELE=MODELE, CHAM_MATER=CHAMMAT, EXCIT=_F(CHARGE=CHAR))");
        sb.AppendLine("RESU = CALC_CHAMP(reuse=RESU, RESULTAT=RESU, CONTRAINTE=('SIGM_ELNO', 'SIGM_NOEU'), CRITERES=('SIEQ_NOEU',))");
        sb.AppendLine("IMPR_RESU(FORMAT='MED', UNITE=80, RESU=_F(RESULTAT=RESU, NOM_CHAM=('DEPL', 'SIGM_NOEU', 'SIEQ_NOEU')))");
        sb.AppendLine("FIN()");
        return sb.ToString();
    }

    private static string PyEscape(string s) => s.Replace("\\", "\\\\").Replace("'", "\\'");

    private static string Sha256Hex(byte[] bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static void WriteZipEntry(ZipArchive zip, string name, byte[] content)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var stream = entry.Open();
        stream.Write(content, 0, content.Length);
    }
}
