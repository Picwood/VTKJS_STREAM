using System.Globalization;
using System.Text.RegularExpressions;

namespace Mustelem.Application;

public sealed record CalculixLintDiagnostic(
    string Severity,     // error | warning | info
    string Code,
    int? Line,
    string Message,
    string? Recommendation = null);

public sealed record CalculixLintReport(
    bool Valid,
    int NodeCount,
    int ElementCount,
    int EstimatedDofs,
    string[] ElementTypes,
    string[] StepTypes,
    Dictionary<string, int> CardCounts,
    CalculixLintDiagnostic[] Errors,
    CalculixLintDiagnostic[] Warnings,
    CalculixLintDiagnostic[] Notes);

public sealed record CalculixCardReference(
    string Keyword,
    string Category,
    string Summary,
    string Syntax,
    string[] CommonPitfalls,
    string? MustelemToolMapping = null);

public sealed record CalculixLogDiagnosis(
    string Status,       // converged | diverged | error | warning | unknown
    int IncrementsCompleted,
    int Cutbacks,
    string[] ErrorLines,
    string[] Findings,
    string[] RecommendedFixes);

/// <summary>
/// Specialized CalculiX and Online Mustelem engineering harness:
/// static .inp deck linting, curated CalculiX card knowledge base, and solver log/STA/CVG diagnostics.
/// </summary>
public static class CalculixDomainHarness
{
    private static readonly HashSet<string> CompositeSupportedShellTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "S8R", "S6"
    };

    private static readonly HashSet<string> ShellElementTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "S3", "S4", "S4R", "S6", "S8", "S8R", "STRI3", "STRI65"
    };

    private static readonly HashSet<string> UnsupportedAbaqusKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "*PART", "*END PART", "*INSTANCE", "*END INSTANCE", "*ASSEMBLY", "*END ASSEMBLY",
        "*PREPRINT", "*RESTART, WRITE", "*HOURGLASS STIFFNESS", "*CONNECTOR SECTION"
    };

    public static CalculixLintReport LintDeck(string inpText)
    {
        if (string.IsNullOrWhiteSpace(inpText))
            throw new ArgumentException("CalculiX .inp text is empty.");

        var errors = new List<CalculixLintDiagnostic>();
        var warnings = new List<CalculixLintDiagnostic>();
        var notes = new List<CalculixLintDiagnostic>();
        var cardCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        var definedMaterials = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var materialsWithDensity = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var materialsWithElastic = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var definedElsets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var definedNsets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var elsetElementTypes = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var elementTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var stepTypes = new List<string>();
        var referencedMaterials = new List<(string Name, int Line, string Card)>();
        var referencedElsets = new List<(string Name, int Line, string Card)>();
        var compositeElsets = new List<(string Elset, int Line)>();

        int nodeCount = 0;
        int elementCount = 0;
        int openSteps = 0;
        int totalSteps = 0;
        bool hasBoundary = false;
        bool hasLoadOrTemp = false;
        bool hasNodeFileOrElFile = false;
        bool hasGravityOrCentrif = false;
        bool hasFrequencyOrBuckle = false;

        string? currentCard = null;
        string? currentMaterial = null;
        string? currentElementType = null;
        string? currentElset = null;
        bool currentCardIsComposite = false;
        string? currentElasticType = null;
        int dataLineInCard = 0;

        string[] lines = inpText.Replace("\r\n", "\n").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            int lineNo = i + 1;
            string raw = lines[i].Trim();
            if (raw.Length == 0 || raw.StartsWith("**", StringComparison.Ordinal))
                continue;

            if (raw.StartsWith('*'))
            {
                dataLineInCard = 0;
                currentCardIsComposite = false;
                currentElasticType = null;

                var parts = raw.Split(',').Select(p => p.Trim()).Where(p => p.Length > 0).ToArray();
                string kw = parts[0].ToUpperInvariant();
                currentCard = kw;
                cardCounts[kw] = cardCounts.GetValueOrDefault(kw) + 1;

                var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var flags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int p = 1; p < parts.Length; p++)
                {
                    int eq = parts[p].IndexOf('=');
                    if (eq > 0)
                        parameters[parts[p][..eq].Trim()] = parts[p][(eq + 1)..].Trim();
                    else
                        flags.Add(parts[p]);
                }

                if (UnsupportedAbaqusKeywords.Contains(kw))
                {
                    warnings.Add(new("warning", "CCX_ABAQUS_KW", lineNo,
                        $"Keyword '{kw}' is Abaqus-specific and typically rejected or ignored by CalculiX.",
                        "Flatten assemblies/parts into a single CalculiX mesh (Mustelem does this automatically on export)."));
                }

                switch (kw)
                {
                    case "*NODE":
                        if (parameters.TryGetValue("NSET", out string? inlineNset))
                            definedNsets.Add(inlineNset);
                        break;

                    case "*ELEMENT":
                        currentElementType = parameters.GetValueOrDefault("TYPE");
                        currentElset = parameters.GetValueOrDefault("ELSET");
                        if (string.IsNullOrWhiteSpace(currentElementType))
                        {
                            errors.Add(new("error", "CCX_MISSING_ELTYPE", lineNo,
                                "*ELEMENT card is missing required TYPE=<elementType> parameter."));
                        }
                        else
                        {
                            elementTypes.Add(currentElementType);
                        }
                        if (!string.IsNullOrWhiteSpace(currentElset))
                        {
                            definedElsets.Add(currentElset);
                            if (!string.IsNullOrWhiteSpace(currentElementType))
                            {
                                if (!elsetElementTypes.TryGetValue(currentElset, out var set))
                                    elsetElementTypes[currentElset] = set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                                set.Add(currentElementType);
                            }
                        }
                        break;

                    case "*ELSET":
                        if (parameters.TryGetValue("ELSET", out string? elsetName))
                            definedElsets.Add(elsetName);
                        break;

                    case "*NSET":
                        if (parameters.TryGetValue("NSET", out string? nsetName))
                            definedNsets.Add(nsetName);
                        break;

                    case "*MATERIAL":
                        currentMaterial = parameters.GetValueOrDefault("NAME");
                        if (string.IsNullOrWhiteSpace(currentMaterial))
                            errors.Add(new("error", "CCX_MAT_NO_NAME", lineNo, "*MATERIAL is missing NAME=... parameter."));
                        else
                            definedMaterials.Add(currentMaterial);
                        break;

                    case "*ELASTIC":
                        currentElasticType = parameters.GetValueOrDefault("TYPE", "ISOTROPIC");
                        if (currentMaterial != null) materialsWithElastic.Add(currentMaterial);
                        else errors.Add(new("error", "CCX_ELASTIC_ORPHAN", lineNo, "*ELASTIC appears before any *MATERIAL card."));
                        break;

                    case "*DENSITY":
                        if (currentMaterial != null) materialsWithDensity.Add(currentMaterial);
                        else errors.Add(new("error", "CCX_DENSITY_ORPHAN", lineNo, "*DENSITY appears before any *MATERIAL card."));
                        break;

                    case "*SOLID SECTION":
                    case "*SHELL SECTION":
                        currentCardIsComposite = kw == "*SHELL SECTION" && flags.Contains("COMPOSITE");
                        if (parameters.TryGetValue("ELSET", out string? secElset))
                        {
                            referencedElsets.Add((secElset, lineNo, kw));
                            if (currentCardIsComposite) compositeElsets.Add((secElset, lineNo));
                        }
                        else
                        {
                            errors.Add(new("error", "CCX_SECTION_NO_ELSET", lineNo, $"{kw} is missing ELSET=... parameter."));
                        }
                        if (!currentCardIsComposite)
                        {
                            if (parameters.TryGetValue("MATERIAL", out string? secMat))
                                referencedMaterials.Add((secMat, lineNo, kw));
                            else
                                errors.Add(new("error", "CCX_SECTION_NO_MAT", lineNo, $"{kw} is missing MATERIAL=... parameter."));
                        }
                        break;

                    case "*STEP":
                        openSteps++;
                        totalSteps++;
                        if (openSteps > 1)
                            errors.Add(new("error", "CCX_NESTED_STEP", lineNo, "Nested *STEP detected without closing *END STEP."));
                        break;

                    case "*END STEP":
                        if (openSteps == 0)
                            errors.Add(new("error", "CCX_UNMATCHED_END_STEP", lineNo, "*END STEP has no matching *STEP."));
                        else
                            openSteps--;
                        break;

                    case "*STATIC":
                    case "*FREQUENCY":
                    case "*BUCKLE":
                    case "*HEAT TRANSFER":
                    case "*COUPLED TEMPERATURE-DISPLACEMENT":
                    case "*UNCOUPLED TEMPERATURE-DISPLACEMENT":
                    case "*DYNAMIC":
                    case "*STEADY STATE DYNAMICS":
                        stepTypes.Add(kw);
                        if (kw is "*FREQUENCY" or "*BUCKLE") hasFrequencyOrBuckle = true;
                        break;

                    case "*BOUNDARY":
                        hasBoundary = true;
                        break;

                    case "*CLOAD":
                    case "*DLOAD":
                    case "*DSLOAD":
                    case "*TEMPERATURE":
                    case "*CFLUX":
                    case "*DFLUX":
                    case "*FILM":
                    case "*RADIATE":
                        hasLoadOrTemp = true;
                        break;

                    case "*NODE FILE":
                    case "*EL FILE":
                        hasNodeFileOrElFile = true;
                        break;
                }
                continue;
            }

            // Data line handling
            dataLineInCard++;
            switch (currentCard)
            {
                case "*NODE":
                    nodeCount++;
                    break;

                case "*ELEMENT":
                    if (dataLineInCard == 1 || !lines[i - 1].TrimEnd().EndsWith(','))
                        elementCount++;
                    break;

                case "*ELASTIC":
                    if (dataLineInCard == 1 && (currentElasticType == null || currentElasticType.Equals("ISOTROPIC", StringComparison.OrdinalIgnoreCase)))
                    {
                        var nums = raw.Split(',').Select(s => s.Trim()).ToArray();
                        if (nums.Length >= 2 &&
                            double.TryParse(nums[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double E) &&
                            double.TryParse(nums[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double nu))
                        {
                            if (E <= 0)
                                errors.Add(new("error", "CCX_NONPOSITIVE_E", lineNo, $"Material '{currentMaterial}': Young's modulus E={E} must be positive."));
                            if (nu <= -1.0 || nu >= 0.5)
                                errors.Add(new("error", "CCX_INVALID_NU", lineNo, $"Material '{currentMaterial}': Poisson's ratio nu={nu} must satisfy -1 < nu < 0.5 for isotropic elasticity."));
                        }
                    }
                    break;

                case "*SHELL SECTION" when currentCardIsComposite:
                    {
                        // Format: thickness, [numIntPts], materialName, [orientationName]
                        var cols = raw.Split(',').Select(s => s.Trim()).ToArray();
                        if (cols.Length >= 3)
                        {
                            if (double.TryParse(cols[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double t) && t <= 0)
                                errors.Add(new("error", "CCX_PLY_THICKNESS", lineNo, $"Composite ply thickness '{t}' must be positive."));
                            string plyMat = cols[2];
                            if (!string.IsNullOrWhiteSpace(plyMat))
                                referencedMaterials.Add((plyMat, lineNo, "*SHELL SECTION, COMPOSITE"));
                        }
                    }
                    break;

                case "*DLOAD":
                    if (raw.Contains(",GRAV", StringComparison.OrdinalIgnoreCase) ||
                        raw.Contains(",CENTRIF", StringComparison.OrdinalIgnoreCase))
                        hasGravityOrCentrif = true;
                    break;
            }
        }

        if (nodeCount == 0)
            errors.Add(new("error", "CCX_NO_NODES", null, "Deck defines zero *NODE entries."));
        if (elementCount == 0)
            errors.Add(new("error", "CCX_NO_ELEMENTS", null, "Deck defines zero *ELEMENT entries."));
        if (openSteps > 0)
            errors.Add(new("error", "CCX_UNCLOSED_STEP", null, "A *STEP block was opened without a closing *END STEP."));
        if (totalSteps == 0)
            warnings.Add(new("warning", "CCX_NO_STEP", null, "No *STEP card found — this is a mesh-only deck and cannot be solved as-is."));

        foreach (var (mat, line, card) in referencedMaterials)
        {
            if (!definedMaterials.Contains(mat))
                errors.Add(new("error", "CCX_MISSING_MATERIAL", line,
                    $"{card} references undefined material '{mat}'.",
                    $"Add *MATERIAL, NAME={mat} or run workspace_set_material / workspace_save_composite_lamina."));
        }

        foreach (var (elset, line, card) in referencedElsets)
        {
            if (!definedElsets.Contains(elset) && !elset.Equals("EALL", StringComparison.OrdinalIgnoreCase))
                errors.Add(new("error", "CCX_MISSING_ELSET", line,
                    $"{card} references undefined element set '{elset}'."));
        }

        foreach (var (elset, line) in compositeElsets)
        {
            if (elsetElementTypes.TryGetValue(elset, out var types))
            {
                var bad = types.Where(t => !CompositeSupportedShellTypes.Contains(t)).ToArray();
                if (bad.Length > 0)
                {
                    errors.Add(new("error", "CCX_COMPOSITE_ELTYPE", line,
                        $"*SHELL SECTION, COMPOSITE on '{elset}' uses unsupported element type(s): {string.Join(", ", bad)}.",
                        "CalculiX only supports S8R (parabolic quad) and S6 (parabolic tria) for composite shell sections."));
                }
            }
        }

        if ((hasFrequencyOrBuckle && stepTypes.Any(s => s == "*FREQUENCY")) || hasGravityOrCentrif)
        {
            var missingDensity = definedMaterials.Where(m => !materialsWithDensity.Contains(m)).ToArray();
            if (missingDensity.Length > 0)
            {
                errors.Add(new("error", "CCX_MISSING_DENSITY", null,
                    $"Analysis uses *FREQUENCY or inertial body load (*GRAV/*CENTRIF), but material(s) lack *DENSITY: {string.Join(", ", missingDensity)}.",
                    "Define positive mass density consistent with your unit system (e.g., 7.85e-9 ton/mm³ for steel in mm-N-s)."));
            }
        }

        bool hasStatic = stepTypes.Any(s => s is "*STATIC" or "*COUPLED TEMPERATURE-DISPLACEMENT");
        if (hasStatic && !hasBoundary)
            warnings.Add(new("warning", "CCX_NO_BOUNDARY", null,
                "Static step has no *BOUNDARY card — unconstrained rigid-body modes will likely cause a singular stiffness matrix (zero pivot)."));
        if (hasStatic && !hasLoadOrTemp)
            warnings.Add(new("warning", "CCX_NO_LOAD", null,
                "Static step defines no mechanical or thermal load (*CLOAD, *DLOAD, *TEMPERATURE, etc.)."));
        if (totalSteps > 0 && !hasNodeFileOrElFile)
            warnings.Add(new("warning", "CCX_NO_FRD_OUTPUT", null,
                "No *NODE FILE or *EL FILE card found — CalculiX will not write 3D FRD contour fields.",
                "Add *NODE FILE (U) and *EL FILE (S, E) inside the *STEP block."));

        bool hasShells = elementTypes.Any(t => ShellElementTypes.Contains(t));
        int dofsPerNode = hasShells ? 6 : (stepTypes.All(s => s == "*HEAT TRANSFER") && stepTypes.Count > 0 ? 1 : 3);
        int estimatedDofs = nodeCount * dofsPerNode;
        notes.Add(new("info", "CCX_SUMMARY", null,
            $"Parsed {nodeCount} nodes, {elementCount} elements ({string.Join(", ", elementTypes.Order(StringComparer.Ordinal))}), {totalSteps} step(s), ~{estimatedDofs:N0} estimated DOFs."));

        return new CalculixLintReport(
            Valid: errors.Count == 0,
            NodeCount: nodeCount,
            ElementCount: elementCount,
            EstimatedDofs: estimatedDofs,
            ElementTypes: elementTypes.Order(StringComparer.Ordinal).ToArray(),
            StepTypes: stepTypes.ToArray(),
            CardCounts: cardCounts,
            Errors: errors.ToArray(),
            Warnings: warnings.ToArray(),
            Notes: notes.ToArray());
    }

    public static CalculixCardReference[] ListReferenceCards(string? query = null)
    {
        if (string.IsNullOrWhiteSpace(query))
            return CardCatalog;
        string q = query.Trim();
        return CardCatalog
            .Where(c => c.Keyword.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                        c.Category.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                        c.Summary.Contains(q, StringComparison.OrdinalIgnoreCase))
            .ToArray();
    }

    public static CalculixCardReference? ExplainCard(string keyword)
    {
        if (string.IsNullOrWhiteSpace(keyword)) return null;
        string clean = keyword.Trim();
        if (!clean.StartsWith('*')) clean = "*" + clean;
        return CardCatalog.FirstOrDefault(c => c.Keyword.Equals(clean, StringComparison.OrdinalIgnoreCase))
            ?? CardCatalog.FirstOrDefault(c => c.Keyword.Contains(clean, StringComparison.OrdinalIgnoreCase));
    }

    public static CalculixLogDiagnosis DiagnoseSolverLog(string stdout, string? staContent = null, string? cvgContent = null)
    {
        string text = (stdout ?? "") + "\n" + (staContent ?? "") + "\n" + (cvgContent ?? "");
        var errorLines = new List<string>();
        var findings = new List<string>();
        var fixes = new List<string>();

        int increments = 0;
        int cutbacks = 0;

        foreach (string rawLine in text.Replace("\r\n", "\n").Split('\n'))
        {
            string line = rawLine.Trim();
            if (line.Length == 0) continue;
            if (line.Contains("*ERROR", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("ERROR in ", StringComparison.OrdinalIgnoreCase))
                errorLines.Add(line);
            if (line.Contains("increment size", StringComparison.OrdinalIgnoreCase) &&
                line.Contains("smaller than minimum", StringComparison.OrdinalIgnoreCase))
                cutbacks++;
        }

        if (!string.IsNullOrWhiteSpace(staContent))
        {
            foreach (string rawLine in staContent.Replace("\r\n", "\n").Split('\n'))
            {
                string line = rawLine.Trim();
                if (Regex.IsMatch(line, @"^\d+\s+\d+\s+\d+"))
                {
                    increments++;
                    if (line.Contains("U", StringComparison.Ordinal)) cutbacks++;
                }
            }
        }

        if (text.Contains("nonpositive jacobian", StringComparison.OrdinalIgnoreCase))
        {
            findings.Add("Non-positive Jacobian determinant detected in one or more elements.");
            fixes.Add("Inspect mesh quality (Prepare → Mesh quality / remove bad elements) or flip inverted element connectivity / reduce quadratic midside curvature.");
        }
        if (text.Contains("factorization", StringComparison.OrdinalIgnoreCase) &&
            (text.Contains("zero", StringComparison.OrdinalIgnoreCase) || text.Contains("singular", StringComparison.OrdinalIgnoreCase)) ||
            text.Contains("zero pivot", StringComparison.OrdinalIgnoreCase))
        {
            findings.Add("Singular stiffness matrix / zero pivot detected during factorization.");
            fixes.Add("Verify all 6 rigid-body degrees of freedom are constrained on every disconnected part, check contact/tie gaps, and ensure positive elastic moduli.");
        }
        if (text.Contains("too many cutbacks", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("divergence", StringComparison.OrdinalIgnoreCase))
        {
            findings.Add("Nonlinear increment cutback limit exceeded (divergence).");
            fixes.Add("Reduce InitialTimeIncrement/MinTimeIncrement, check contact overclosure/friction stability, verify plasticity stress-strain curve monotonicity, or switch to linear static first.");
        }
        if (text.Contains("composite", StringComparison.OrdinalIgnoreCase) &&
            (text.Contains("S8R", StringComparison.OrdinalIgnoreCase) || text.Contains("not allowed", StringComparison.OrdinalIgnoreCase)))
        {
            findings.Add("CalculiX rejected composite shell section element formulation.");
            fixes.Add("Convert shell parts to S8R (parabolic quad) or S6 (parabolic tria) before assigning *SHELL SECTION, COMPOSITE.");
        }
        if (text.Contains("density", StringComparison.OrdinalIgnoreCase) && text.Contains("*ERROR", StringComparison.OrdinalIgnoreCase))
        {
            findings.Add("Missing or invalid material density (*DENSITY) for dynamic/modal/inertial step.");
            fixes.Add("Assign positive mass density to every material participating in *FREQUENCY, *GRAV, or *CENTRIF.");
        }

        bool finished = text.Contains("Job finished", StringComparison.OrdinalIgnoreCase);
        string status = errorLines.Count > 0 ? "error"
            : findings.Count > 0 && !finished ? "diverged"
            : finished ? "converged"
            : "unknown";

        if (findings.Count == 0 && finished)
            findings.Add("CalculiX completed cleanly with 'Job finished' and zero *ERROR lines.");

        return new CalculixLogDiagnosis(
            Status: status,
            IncrementsCompleted: increments,
            Cutbacks: cutbacks,
            ErrorLines: errorLines.Take(20).ToArray(),
            Findings: findings.ToArray(),
            RecommendedFixes: fixes.ToArray());
    }

    private static readonly CalculixCardReference[] CardCatalog =
    [
        new("*ELASTIC", "Material", "Defines linear isotropic, orthotropic (ENGINEERING CONSTANTS), or 2D lamina elasticity.",
            "*ELASTIC\n210000., 0.3\n*ELASTIC, TYPE=ENGINEERING CONSTANTS\nE1, E2, E3, nu12, nu13, nu23, G12, G13\nG23, Temp",
            ["Poisson's ratio must satisfy -1 < nu < 0.5.", "For orthotropic laminas, the compliance matrix must be positive-definite (Cholesky check)."],
            "workspace_set_material / workspace_save_composite_lamina"),
        new("*DENSITY", "Material", "Defines mass density required for *FREQUENCY, *DYNAMIC, *GRAV, and *CENTRIF.",
            "*DENSITY\n7.85e-9",
            ["In mm-N-s units, steel density is 7.85e-9 ton/mm³ (NOT 7850 kg/m³)."],
            "workspace_set_material"),
        new("*PLASTIC", "Material", "Defines von Mises isotropic or kinematic hardening plasticity via yield stress vs plastic strain pairs.",
            "*PLASTIC, HARDENING=ISOTROPIC\n235., 0.0\n340., 0.15",
            ["First plastic strain value must be 0.0; subsequent plastic strains must strictly increase."],
            "workspace_set_material"),
        new("*SOLID SECTION", "Section", "Assigns a material (and optional orientation) to a 3D solid element set.",
            "*SOLID SECTION, ELSET=Part_1, MATERIAL=Steel",
            ["Every active solid element must belong to an assigned section before solving."],
            "workspace_get_summary"),
        new("*SHELL SECTION", "Section", "Defines homogeneous or layered COMPOSITE shell sections (CalculiX expands shells to 3D elements internally).",
            "*SHELL SECTION, ELSET=PLATE, COMPOSITE, OFFSET=0\n0.5, , Ply, Ori_0\n0.5, , Ply, Ori_90",
            ["CalculiX requires S8R or S6 elements for COMPOSITE shell sections (S4/S4R/S8 will fail).", "CalculiX writes expanded 3D elements into the FRD grouped by Section_LAYER-1..N."],
            "POST /api/workspace/composites/composite-section/add"),
        new("*ORIENTATION", "Composite", "Defines a local rectangular or cylindrical material orientation coordinate system.",
            "*ORIENTATION, NAME=Ori_0, SYSTEM=RECTANGULAR\n1., 0., 0., 0., 1., 0.",
            ["Points a and b cannot be collinear; orientation rotation around local 3-axis rotates ply fiber directions."],
            "POST /api/workspace/composites/orientation/add"),
        new("*STEP", "Analysis", "Opens a solver analysis step (must be closed by *END STEP).",
            "*STEP, NLGEOM=NO, INC=100\n*STATIC\n0.1, 1.0, 1e-5, 1.0\n...\n*END STEP",
            ["Every *STEP must have a matching *END STEP.", "Output cards (*NODE FILE, *EL FILE) live inside the step."],
            "workspace_run_calculix"),
        new("*STATIC", "Analysis", "Linear or nonlinear quasi-static stress analysis step.",
            "*STATIC\ninitialInc, timePeriod, minInc, maxInc",
            ["Ensure all rigid-body motions are constrained via *BOUNDARY to avoid zero pivots."],
            "workspace_run_calculix"),
        new("*FREQUENCY", "Analysis", "Computes natural eigenfrequencies and mode shapes.",
            "*FREQUENCY\n6",
            ["Requires *DENSITY on all active materials.", "Eigenvalues are reported in Hz in both .dat and .frd."],
            "workspace_run_calculix"),
        new("*BUCKLE", "Analysis", "Linear eigenvalue buckling load-factor analysis.",
            "*BUCKLE\n4",
            ["Requires compressive/destabilizing loads in the step; eigenvalues represent critical load multipliers."],
            "workspace_run_calculix"),
        new("*HEAT TRANSFER", "Thermal", "Steady-state or transient conduction/convection/radiation thermal solve.",
            "*HEAT TRANSFER, STEADY STATE\n1., 1.",
            ["Requires *CONDUCTIVITY (and *SPECIFIC HEAT + *DENSITY for transient runs)."],
            "workspace_run_calculix"),
        new("*BOUNDARY", "BoundaryCondition", "Constrains nodal displacements/rotations (DOFs 1..6) or temperatures (DOF 11).",
            "*BOUNDARY\nFixedNodes, 1, 3, 0.0",
            ["Solid elements have translational DOFs 1–3 only (rotational DOFs 4–6 apply to shells/beams)."],
            "workspace_add_boundary_or_load"),
        new("*CLOAD", "Load", "Applies concentrated nodal force components to a node or node set.",
            "*CLOAD\nTipNodes, 3, -100.0",
            ["When applied to a *NSET, CalculiX applies the value to EACH node (unlike total surface traction)."],
            "workspace_add_boundary_or_load"),
        new("*DLOAD", "Load", "Applies distributed element face pressure (Pn), gravity (GRAV), or centrifugal (CENTRIF) body loads.",
            "*DLOAD\nTopFace, P3, 10.0\nEall, GRAV, 9810., 0., 0., -1.",
            ["GRAV and CENTRIF require *DENSITY on all loaded elements."],
            "workspace_add_boundary_or_load"),
        new("*CONTACT PAIR", "Contact", "Defines surface-to-surface or node-to-surface mechanical/thermal contact.",
            "*CONTACT PAIR, INTERACTION=Int_1, TYPE=SURFACE TO SURFACE\nSlaveSurf, MasterSurf",
            ["Requires a matching *SURFACE INTERACTION + *SURFACE BEHAVIOR.", "Master/slave element surfaces must have valid outward normals."],
            "POST /api/workspace/edit"),
        new("*TIE", "Constraint", "Ties displacements/temperatures between two dissimilar mesh surfaces.",
            "*TIE, NAME=Tie_1, POSITION TOLERANCE=0.5\nSlaveSurf, MasterSurf",
            ["Master and slave surfaces must be distinct element/node surfaces within tolerance."],
            "POST /api/workspace/edit"),
        new("*NODE FILE", "Output", "Requests nodal 3D result fields in the .frd output file (U, RF, NT, etc.).",
            "*NODE FILE\nU, RF",
            ["Required for 3D browser contour visualization and deformed shapes."],
            "workspace_query_results"),
        new("*EL FILE", "Output", "Requests element 3D result fields extrapolated to nodes in the .frd file (S, E, PEEQ, HFL).",
            "*EL FILE\nS, E",
            ["Composite ply stresses require *EL FILE with S and shell expansion (default in CalculiX for composites)."],
            "workspace_query_results"),
    ];
}
