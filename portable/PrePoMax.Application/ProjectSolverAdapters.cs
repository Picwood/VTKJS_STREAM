using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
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
            Notes: "Code_Aster (run_aster / as_run) is not installed on this host (blocked_unavailable). Bounded linear-static solid .comm handoff export is available for external execution.");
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

    /// <summary>Builds a bounded Code_Aster linear-elastic static solid handoff bundle (.zip).</summary>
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
            throw new NotSupportedException("Code_Aster handoff currently supports single-body/solid linear-static models without contacts, constraints, or thermal fields.");
        if (!ProjectSections.Coverage(model).CanSolve)
            throw new NotSupportedException("Assign active solid sections and active materials to every active element before exporting a Code_Aster handoff.");

        foreach (var material in model.Materials.Values)
        {
            if (material.TemperatureDependent || material.Properties.OfType<Plastic>().Any())
                throw new NotSupportedException($"Material '{material.Name}' uses plasticity or temperature tables outside the bounded Code_Aster linear-elastic handoff subset.");
        }

        string commText = GenerateCodeAsterComm(model, step);
        string inpText = model.Mesh.GetInactivePartNames().Length == 0
            ? CalculixFileWriter.GetInputText(model, ConvertPyramidsToEnum.Wedges)
            : CalculixFileWriter.GetActiveInputText(model, ConvertPyramidsToEnum.Wedges);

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
