using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PrePoMax.Application;

// =========================================================================
// 1. UNATTENDED BATCH RUN EXIT CODES & STRUCTURED RUN REPORTS (M13-T02/T03)
// =========================================================================

public static class AutomationExitCodes
{
    public const int Ok = 0;
    public const int InvalidArguments = 1;
    public const int RegenerationFailed = 2;
    public const int ScriptError = 3;
    public const int TimedOut = 4;
    public const int PromptRefused = 5;
    public const int Cancelled = 7;

    public static string StatusName(int code) => code switch
    {
        Ok => "Ok",
        InvalidArguments => "InvalidArguments",
        RegenerationFailed => "RegenerationFailed",
        ScriptError => "ScriptError",
        TimedOut => "TimedOut",
        PromptRefused => "PromptRefused",
        Cancelled => "Cancelled",
        _ => "Failed",
    };
}

public sealed record AutomationPromptRecord(
    string Caption,
    string Text,
    string Buttons,
    bool Refused,
    string? Answer = null);

public sealed record AutomationArtifactInfo(
    string RelativePath,
    long Bytes);

public sealed record AutomationRunReport(
    Guid RunId,
    Guid OwnerId,
    Guid? ProjectId,
    string Kind,                        // exec | replay | regenerate | batch
    string Status,                      // Running | Ok | InvalidArguments | RegenerationFailed | ScriptError | TimedOut | PromptRefused | Cancelled
    int ExitCode,
    string ExitStatus,
    bool ReadOnly,
    bool RecordScript,
    bool StrictPrompts,
    bool IsRerun,
    int? RevisionBefore,
    int? RevisionAfter,
    int CommandsRecorded,
    DateTimeOffset StartedUtc,
    DateTimeOffset? FinishedUtc,
    long DurationMs,
    string Stdout,
    string Stderr,
    bool OutputTruncated,
    AutomationPromptRecord[] Prompts,
    AutomationArtifactInfo[] Artifacts,
    string? Error = null,
    string? ScriptPreview = null);

// =========================================================================
// 2. CANONICAL PYTHON API ENUM VOCABULARY & DESCRIPTOR REGISTRY (M13-T01)
// =========================================================================

public sealed record PythonEnumDescriptor(
    string ArgumentKey,
    string EnumName,
    string[] Values,
    string Description);

public sealed record PythonApiMethodDescriptor(
    string Path,
    string Signature,
    string Returns,
    bool MutatesModel,
    bool RecordedInJournal,
    string Description,
    string[] EnumArguments);

public sealed record PythonApiCatalog(
    string Version,
    string TransportMode,
    string AdapterNotice,
    PythonEnumDescriptor[] EnumVocabulary,
    PythonApiMethodDescriptor[] Methods);

public static class PythonEnumVocabularyRegistry
{
    private static readonly PythonEnumDescriptor[] Vocabulary =
    [
        new("model_space", "ModelSpaceEnum", ["ThreeD", "PlaneStress", "PlaneStrain", "Axisymmetric"],
            "Model dimensionality; 'Undefined' is refused by pmx.new_model and model_space assignment."),
        new("unit_system", "UnitSystemType", ["M_KG_S_C", "MM_TON_S_C", "M_TON_S_C", "IN_LB_S_F", "UNIT_LESS"],
            "Consistent engineering unit system; 'Undefined' is refused by pmx.new_model."),
        new("model_type", "ModelType", ["GeneralModel", "Submodel", "SlipWearModel"],
            "High-level PrePoMax analysis model type."),
        new("view", "SelectionView", ["geometry", "femodel", "results"],
            "Lowercase selection view passed to pmx.create.selection_by_ids."),
        new("target", "SelectionTarget", ["parts", "elements", "nodes", "surfaces"],
            "Lowercase entity target returned by pmx.create.selection_by_ids."),
        new("source", "SelectionSource", ["parts", "elements", "nodes", "surfaces"],
            "Lowercase entity source resolved by pmx.create.selection_by_ids."),
        new("region_type", "RegionTypeEnum", ["PartName", "ElementSetName", "NodeSetName", "SurfaceName", "ReferencePointName"],
            "Region reference kind passed to pmx.create.region and section/BC/load builders."),
        new("hardening", "PlasticHardening", ["Isotropic", "Kinematic", "Combined"],
            "CalculiX *PLASTIC hardening law."),
        new("damping_type", "DampingTypeEnum", ["Off", "Rayleigh"],
            "Global Rayleigh damping mode passed to pmx.create.damping."),
        new("modal_damping_type", "ModalDampingTypeEnum", ["Off", "Constant", "Direct", "Rayleigh"],
            "Modal damping mode passed to pmx.create.modal_damping."),
        new("step_type", "StepTypeEnum", ["Static", "Frequency", "Buckle", "HeatTransfer", "CoupledTempDisp", "Dynamic"],
            "Analysis step physics type."),
        new("incrementation_type", "IncrementationTypeEnum", ["Automatic", "Direct"],
            "CalculiX step incrementation control."),
        new("bc_type", "BoundaryConditionTypeEnum", ["Fixed", "DisplacementRotation", "Temperature"],
            "Supported boundary condition kinds."),
        new("load_type", "LoadTypeEnum", ["ConcentratedForce", "Pressure", "Gravity", "Centrifugal", "SurfaceTraction", "HeatFlux"],
            "Supported step load kinds."),
        new("time_span", "AmplitudeTimeSpan", ["StepTime", "TotalTime"],
            "Time base for tabular amplitudes."),
        new("export_format", "ExportFormatEnum", ["Calculix", "Abaqus", "Gmsh", "Mmg", "Stl"],
            "Explicit override format for pmx.export_mesh / pmx.export_geometry / pmx.export_model."),
        new("fatigue_backend", "FatigueBackendEnum", FatigueBackends.All,
            "Fatigue calculation engine (legacy 'FATLAB Runtime' is explicitly refused)."),
        new("fatigue_stress", "FatigueStressEnum", FatigueBackends.StressModes,
            "Fatigue equivalent stress extraction mode."),
        new("cycle_counter", "FatigueCycleCounterEnum", FatigueBackends.CycleCounters,
            "Cycle counting algorithm."),
        new("mean_mode", "FatigueMeanStressEnum", FatigueBackends.MeanStressModes,
            "Mean-stress correction model."),
        new("multiaxial_criterion", "FatigueMultiaxialEnum", FatigueBackends.MultiaxialCriteria,
            "Critical-plane multiaxial fatigue criterion."),
        new("load_reduction", "FatigueReductionEnum", FatigueBackends.ReductionModes,
            "Time-history load reduction method."),
        new("exit_status", "AutomationExitStatus", ["Ok", "InvalidArguments", "RegenerationFailed", "ScriptError", "TimedOut", "PromptRefused", "Cancelled"],
            "Structured unattended run exit status vocabulary mapped to codes 0, 1, 2, 3, 4, 5, 7."),
    ];

    private static readonly PythonApiMethodDescriptor[] Methods =
    [
        new("pmx.new_model", "(model_space: str, unit_system: str, discard_changes: bool = False)", "None", true, false,
            "Creates a new empty model. Refused inside a recorded script; refuses 'Undefined' and non-bool discard_changes.", ["model_space", "unit_system"]),
        new("pmx.open", "(file_name: str, discard_changes: bool = False)", "None", true, false,
            "Opens a .pma/.pmx project inside pmx.work_directory. Refused inside a recorded script and for .frd result files.", []),
        new("pmx.import_file", "(file_name: str, only_materials: bool = False)", "None", true, true,
            "Imports a geometry or mesh file (.inp, .stl, .step, .msh, .mesh) from pmx.work_directory.", []),
        new("pmx.save", "(file_name: str)", "None", false, true,
            "Saves a copy of the active project archive inside pmx.work_directory.", []),
        new("pmx.export_to_calculix", "(file_name: str)", "None", false, true,
            "Exports the active model as a CalculiX .inp deck inside pmx.work_directory.", []),
        new("pmx.export_to_abaqus", "(file_name: str)", "None", false, true,
            "Exports the active model as an Abaqus-dialect .inp deck inside pmx.work_directory.", []),
        new("pmx.export_to_3mf", "(file_name: str, edge_thickness_ratio: float = 1.0)", "None", false, true,
            "Validates finite positive edge_thickness_ratio and exports model mesh metadata inside pmx.work_directory.", []),
        new("pmx.model.is_open", "()", "bool", false, false, "Returns True when a project/model is currently open.", []),
        new("pmx.model.parameters.add", "(name: str, expression: float | str, description: str = '')", "dict", true, true,
            "Adds or updates a named model parameter expression.", []),
        new("pmx.model.parameters.set_all", "(names: list[str], expressions: list[float | str], descriptions: list[str] | None = None)", "list[dict]", true, true,
            "Replaces the parameter table and regenerates dependent values.", []),
        new("pmx.model.parameters.remove", "(names: list[str])", "None", true, true, "Removes named parameters.", []),
        new("pmx.model.parameters.export_to_file", "(file_name: str)", "None", false, true,
            "Exports parameters as JSON/.pmp inside pmx.work_directory.", []),
        new("pmx.model.parameters.import_from_file", "(file_name: str)", "list[str]", true, true,
            "Imports parameters from a file inside pmx.work_directory.", []),
        new("pmx.model.materials.add", "(name: str, properties: list[dict] | dict, description: str | None = None)", "MaterialProxy", true, true,
            "Creates a material from pmx.create.elastic / density / plastic / elastic_lamina definitions.", ["hardening"]),
        new("pmx.model.materials.replace", "(name: str, properties: list[dict] | None = None, description: str | None = None, new_name: str | None = None)", "MaterialProxy", true, true,
            "Replaces selected material properties while preserving unspecified fields.", ["hardening"]),
        new("pmx.model.materials.remove", "(names: list[str])", "None", true, true, "Removes named materials.", []),
        new("pmx.model.sections.add_solid", "(name: str, material_name: str, region: dict)", "SectionProxy", true, true,
            "Adds a solid section assignment.", ["region_type"]),
        new("pmx.model.sections.add_shell", "(name: str, material_name: str, region: dict, thickness: float = 1.0)", "SectionProxy", true, true,
            "Adds an isotropic shell section assignment.", ["region_type"]),
        new("pmx.model.sections.remove", "(names: list[str])", "None", true, true, "Removes named sections.", []),
        new("pmx.model.node_sets.add", "(name: str, selection: dict | list[int])", "dict", true, true, "Creates a named node set.", []),
        new("pmx.model.element_sets.add", "(name: str, selection: dict | list[int])", "dict", true, true, "Creates a named element set.", []),
        new("pmx.model.surfaces.add", "(name: str, selection: dict | list[int])", "dict", true, true, "Creates a named element-face surface.", []),
        new("pmx.model.amplitudes.add", "(name: str, data_points: list[list[float]], time_span: str = 'StepTime', shift_x: float = 0.0, shift_y: float = 0.0)", "dict", true, true,
            "Creates a tabular amplitude curve.", ["time_span"]),
        new("pmx.model.parts.translate", "(part_name: str, translate_vector: list[float], number_of_copies: int = 0)", "None", true, true,
            "Translates or copies a mesh part with finite vector and integer copy validation.", []),
        new("pmx.model.parts.rotate", "(part_name: str, rotate_center: list[float], rotate_axis: list[float], rotate_angle_deg: float, number_of_copies: int = 0)", "None", true, true,
            "Rotates a mesh part about an axis with finite coordinate validation.", []),
        new("pmx.model.parts.mirror", "(part_name: str, mirror_point: list[float], mirror_normal: list[float], copy: bool = False)", "None", true, true,
            "Mirrors a mesh part across a plane with strict bool/finite validation.", []),
        new("pmx.model.parts.scale", "(part_name: str, scale_center: list[float], scale_factors: list[float], copy: bool = False)", "None", true, true,
            "Scales a mesh part around a center with finite factor validation.", []),
        new("pmx.model.nodes.renumber", "(start_id: int)", "None", true, true, "Validates integer start_id >= 1 and renumbers nodes.", []),
        new("pmx.model.elements.renumber", "(start_id: int)", "None", true, true, "Validates integer start_id >= 1 and renumbers elements.", []),
        new("pmx.model.steps.add_static", "(name: str, nlgeom: bool = False, time_period: float = 1.0, initial_time_increment: float = 1.0, incrementation: str = 'Automatic')", "StepProxy", true, true,
            "Creates a static analysis step.", ["incrementation_type"]),
        new("pmx.model.steps.add_frequency", "(name: str, num_frequencies: int = 10)", "StepProxy", true, true, "Creates a modal frequency step.", []),
        new("pmx.model.steps.add_heat_transfer", "(name: str, steady_state: bool = True)", "StepProxy", true, true, "Creates a heat transfer step.", []),
        new("step.bcs.add_fixed", "(name: str, region: dict)", "dict", true, true, "Adds a Fixed boundary condition.", ["region_type"]),
        new("step.bcs.add_displacement_rotation", "(name: str, region: dict, u1=None, u2=None, u3=None, ur1=None, ur2=None, ur3=None)", "dict", true, true,
            "Adds a Displacement/Rotation boundary condition.", ["region_type"]),
        new("step.bcs.replace_displacement_rotation", "(name: str, free_dofs: list[str] | None = None, u1=None, u2=None, u3=None)", "dict", true, true,
            "Replaces DOFs on a Displacement/Rotation boundary condition while preserving unspecified DOFs.", []),
        new("step.loads.add_concentrated_force", "(name: str, region: dict, f1: float = 0.0, f2: float = 0.0, f3: float = 0.0)", "dict", true, true,
            "Adds a concentrated nodal force load.", ["region_type"]),
        new("step.loads.add_pressure", "(name: str, region: dict, magnitude: float)", "dict", true, true, "Adds a surface pressure load.", ["region_type"]),
        new("step.loads.add_gravity", "(name: str, region: dict, f1: float = 0.0, f2: float = 0.0, f3: float = 0.0)", "dict", true, true,
            "Adds a gravity body load.", ["region_type"]),
        new("pmx.jobs.add", "(name: str)", "JobProxy", false, true, "Registers a named CalculiX analysis job handle.", []),
        new("job.run", "(timeout: int = 120)", "dict", true, true,
            "Runs CalculiX inside the controlled hosted boundary; refuses missing section assignments with exit code 5 (PromptRefused) in strict prompt mode.", []),
        new("pmx.results.open", "(file_name: str)", "ResultProxy", true, true,
            "Attaches a .frd result file from pmx.work_directory (refuses .pma/.pmx project files).", []),
        new("result.history_outputs.create_history_output_from_field", "(name: str, field_name: str, component_names: list[str], region: dict)", "dict", false, false,
            "Builds a derived field-extraction history output descriptor.", []),
        new("result.history_outputs.create_history_output_from_table", "(name: str, data_points: list[list[float]], y_column_names: list[str], x_axis_unit: str = '', y_axis_unit: str = '')", "dict", false, false,
            "Builds a tabular derived history output descriptor.", []),
        new("result.history_outputs.add", "(output: dict)", "dict", true, true, "Adds a derived history output to the active result set.", []),
        new("result.history_outputs.replace_from_table", "(existing_name: str, new_name: str, data_points: list[list[float]], y_column_names: list[str], x_axis_unit: str = '', y_axis_unit: str = '')", "dict", true, true,
            "Case-insensitively replaces an existing derived table history output.", []),
        new("pmx.fatigue.get_setup", "()", "dict", false, false, "Reads the current project's durable fatigue setup.", []),
        new("pmx.fatigue.set_setup", "(setup: dict)", "dict", true, true, "Validates and persists the project's fatigue setup.", ["fatigue_backend", "fatigue_stress", "cycle_counter", "mean_mode", "multiaxial_criterion", "load_reduction"]),
        new("pmx.fatigue.export_package", "(file_name: str)", "str", false, true, "Exports a relocatable fatigue .zip package inside pmx.work_directory.", []),
        new("pmx.fatigue.run", "(backend: str = 'Python CPU', name: str | None = None, timeout: int = 120)", "dict", true, true,
            "Runs controlled fatigue analysis and returns summary metrics (including honest CUDA fallback status).", ["fatigue_backend"]),
        new("pmx.view.summary", "()", "dict", false, false, "Reads viewport/scene summary without mutating or recording in the command journal.", []),
    ];

    public static PythonApiCatalog Describe(string transportMode = "hosted_python_sandbox_and_http_rpc")
        => new(
            Version: "1.0.0-m13",
            TransportMode: transportMode,
            AdapterNotice: "Hosted PrePoMax Web serves public pmx.* automation over a sandboxed Python subprocess bridge (in-app) and an authenticated JSON-RPC 2.0 HTTP adapter (/api/automation/rpc + prepomax_pmx_sdk.py). Desktop WinForms named pipes and embedded pythonnet CLR assemblies remain desktop-only.",
            EnumVocabulary: Vocabulary,
            Methods: Methods);

    public static PythonEnumDescriptor? FindEnum(string argumentKey)
        => Vocabulary.FirstOrDefault(e => e.ArgumentKey.Equals(argumentKey, StringComparison.OrdinalIgnoreCase));

    public static string ValidateEnumValue(string argumentKey, string? rawValue)
    {
        var desc = FindEnum(argumentKey)
            ?? throw new ArgumentException($"Unknown enum argument '{argumentKey}'.");
        if (string.IsNullOrWhiteSpace(rawValue))
            throw new ArgumentException($"Argument '{argumentKey}' cannot be empty. Valid values: {string.Join(", ", desc.Values)}.");
        string trimmed = rawValue.Trim();
        string? matched = desc.Values.FirstOrDefault(v => string.Equals(v, trimmed, StringComparison.OrdinalIgnoreCase));
        if (matched == null)
            throw new ArgumentException($"Invalid value '{trimmed}' for '{argumentKey}' ({desc.EnumName}). Valid values: {string.Join(", ", desc.Values)}.");
        return matched;
    }
}

// =========================================================================
// 3. PER-PROJECT DURABLE COMMAND JOURNAL & PYTHON GENERATOR (M13-T02)
// =========================================================================

public sealed record JournalCommandEntry(
    Guid EntryId,
    int Sequence,
    DateTimeOffset TimestampUtc,
    string Actor,                       // ui | python | mcp | plugin | system
    string Kind,                        // edit | command | import | script | solve | fatigue | history
    string Summary,
    int RevisionBefore,
    int RevisionAfter,
    string PythonCode,
    bool IsRecordedScript = false,
    bool PartialFailure = false,
    string? PartialFailureError = null,
    bool Undone = false);

public sealed record ProjectJournalSnapshot(
    int ActiveCount,
    int UndoneCount,
    int CurrentRevision,
    JournalCommandEntry[] Entries,
    string PythonScript);

public sealed class DurableProjectJournalStore
{
    private const int MaxJournalEntries = 2000;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private sealed record JournalFile(int Version, int NextSequence, List<JournalCommandEntry> Entries);

    private readonly string _filePath;
    private readonly object _sync = new();
    private int _nextSequence = 1;
    private readonly List<JournalCommandEntry> _entries = [];

    public DurableProjectJournalStore(string projectJobsDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectJobsDirectory);
        DurableArtifactStore.EnsurePrivateDirectory(projectJobsDirectory);
        _filePath = Path.Combine(projectJobsDirectory, "command-journal.json");
        LoadLocked();
    }

    public JournalCommandEntry Record(
        string actor,
        string kind,
        string summary,
        int revisionBefore,
        int revisionAfter,
        string pythonCode,
        bool isRecordedScript = false,
        bool partialFailure = false,
        string? partialFailureError = null)
    {
        lock (_sync)
        {
            // Any new mutation committed after Undo permanently prunes the undone redo branch.
            _entries.RemoveAll(e => e.Undone);

            var entry = new JournalCommandEntry(
                EntryId: Guid.NewGuid(),
                Sequence: _nextSequence++,
                TimestampUtc: DateTimeOffset.UtcNow,
                Actor: string.IsNullOrWhiteSpace(actor) ? "ui" : actor.Trim().ToLowerInvariant(),
                Kind: string.IsNullOrWhiteSpace(kind) ? "edit" : kind.Trim().ToLowerInvariant(),
                Summary: string.IsNullOrWhiteSpace(summary) ? "Workspace update" : summary.Trim(),
                RevisionBefore: revisionBefore,
                RevisionAfter: revisionAfter,
                PythonCode: (pythonCode ?? "").Trim(),
                IsRecordedScript: isRecordedScript,
                PartialFailure: partialFailure,
                PartialFailureError: partialFailureError,
                Undone: false);

            _entries.Add(entry);
            while (_entries.Count > MaxJournalEntries)
                _entries.RemoveAt(0);
            SaveLocked();
            return entry;
        }
    }

    /// <summary>
    /// Synchronizes journal active/undone state when the workspace executes Undo or Redo.
    /// Undone entries are excluded from the active count and exported Python journal,
    /// matching upstream PrePoMax Edit -> Undo semantics.
    /// </summary>
    public void SyncUndoRedo(bool isRedo, int currentRevision)
    {
        lock (_sync)
        {
            bool changed = false;
            if (!isRedo)
            {
                // Mark the most recent active entry as undone
                for (int i = _entries.Count - 1; i >= 0; i--)
                {
                    if (!_entries[i].Undone)
                    {
                        _entries[i] = _entries[i] with { Undone = true };
                        changed = true;
                        break;
                    }
                }
            }
            else
            {
                // Restore the oldest undone entry back onto the active branch
                for (int i = 0; i < _entries.Count; i++)
                {
                    if (_entries[i].Undone)
                    {
                        _entries[i] = _entries[i] with { Undone = false };
                        changed = true;
                        break;
                    }
                }
            }
            if (changed) SaveLocked();
        }
    }

    public void Clear()
    {
        lock (_sync)
        {
            _entries.Clear();
            _nextSequence = 1;
            SaveLocked();
        }
    }

    public ProjectJournalSnapshot Snapshot(int currentRevision, string? projectName = null)
    {
        lock (_sync)
        {
            var active = _entries.Where(e => !e.Undone).ToArray();
            int undone = _entries.Count - active.Length;
            string script = GeneratePythonScript(active, projectName);
            return new ProjectJournalSnapshot(
                ActiveCount: active.Length,
                UndoneCount: undone,
                CurrentRevision: currentRevision,
                Entries: _entries.ToArray(),
                PythonScript: script);
        }
    }

    public static string GeneratePythonScript(IReadOnlyList<JournalCommandEntry> activeEntries, string? projectName = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# PrePoMax Web Python Journal");
        sb.AppendLine("# The PrePoMax automation object is available as 'pmx'.");
        if (!string.IsNullOrWhiteSpace(projectName))
            sb.AppendLine($"# Project: {projectName}");
        sb.AppendLine($"# Active journal commands: {activeEntries.Count}");
        sb.AppendLine();

        if (activeEntries.Count == 0)
        {
            sb.AppendLine("# No active recorded mutations yet.");
            return sb.ToString();
        }

        int scriptIndex = 0;
        foreach (var entry in activeEntries)
        {
            sb.AppendLine($"# [{entry.Sequence}] ({entry.Actor}) {entry.Summary} [rev {entry.RevisionBefore} -> {entry.RevisionAfter}]");
            if (entry.IsRecordedScript)
            {
                scriptIndex++;
                if (entry.PartialFailure)
                {
                    sb.AppendLine($"# Recorded script #{scriptIndex} (stopped on partial error: {entry.PartialFailureError ?? "script error"})");
                    sb.AppendLine($"def _recorded_script_{scriptIndex}():");
                    AppendIndented(sb, entry.PythonCode, "    ");
                    sb.AppendLine("try:");
                    sb.AppendLine($"    _recorded_script_{scriptIndex}()");
                    sb.AppendLine("except (Exception, SystemExit):");
                    sb.AppendLine("    pass");
                }
                else
                {
                    // Isolate local variables (like selection_1) inside a helper function so later journal lines stay unaffected.
                    sb.AppendLine($"def _recorded_script_{scriptIndex}():");
                    AppendIndented(sb, entry.PythonCode, "    ");
                    sb.AppendLine($"_recorded_script_{scriptIndex}()");
                }
            }
            else if (!string.IsNullOrWhiteSpace(entry.PythonCode))
            {
                sb.AppendLine(entry.PythonCode);
            }
            else
            {
                sb.AppendLine($"# (non-scriptable action: {entry.Summary})");
            }
            sb.AppendLine();
        }
        return sb.ToString();
    }

    private static void AppendIndented(StringBuilder sb, string code, string indent)
    {
        string normalized = (code ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        if (normalized.Length == 0)
        {
            sb.Append(indent).AppendLine("pass");
            return;
        }
        foreach (string line in normalized.Split('\n'))
            sb.Append(indent).AppendLine(line);
    }

    public static string PyStr(string? value)
        => "'" + (value ?? "").Replace("\\", "\\\\").Replace("'", "\\'").Replace("\r", "\\r").Replace("\n", "\\n") + "'";

    public static string PyNum(double value)
        => value.ToString("G17", CultureInfo.InvariantCulture);

    private void LoadLocked()
    {
        if (!File.Exists(_filePath)) return;
        try
        {
            var doc = JsonSerializer.Deserialize<JournalFile>(File.ReadAllText(_filePath), JsonOptions);
            if (doc?.Entries != null)
            {
                _entries.Clear();
                _entries.AddRange(doc.Entries);
                _nextSequence = Math.Max(doc.NextSequence, (_entries.Count > 0 ? _entries.Max(e => e.Sequence) + 1 : 1));
            }
        }
        catch { }
    }

    private void SaveLocked()
    {
        var doc = new JournalFile(1, _nextSequence, _entries);
        DurableArtifactStore.WriteJsonAtomically(_filePath, doc, JsonOptions);
    }
}
