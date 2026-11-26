using System.Globalization;
using CaeGlobals;
using CaeMesh;
using CaeModel;
using PrePoMax.Persistence;

namespace PrePoMax.Application;

/// <summary>Materialized static histories with explicit dialect and bounded region support. Unsupported histories are reported, never converted to another analysis type.</summary>
internal static class InpStaticImport
{
    internal static bool Apply(string path, FeModel model, Action<string>? report, InpHistoryDialect dialect)
    {
        var initial = new List<InpAnalysisImport.Block>();
        var contents = new List<InpAnalysisImport.Block>();
        var scope = new Stack<string>();
        InpAnalysisImport.Block? header = null;
        int declared = 0, amplitudeBarrier = int.MaxValue;
        var amplitudeNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool transformedCoordinates = false;
        var steps = new List<(InpAnalysisImport.Block Header, List<InpAnalysisImport.Block> Contents)>();
        foreach (var block in InpAnalysisImport.Blocks(InpMeshImport.ReadLines(path)))
        {
            string key = block.Keyword;
            if (key is "*PART" or "*ASSEMBLY" or "*INSTANCE") { scope.Push(key[1..]); continue; }
            if (key.StartsWith("*END ") && scope.Count > 0 && key[5..] == scope.Peek()) { scope.Pop(); continue; }
            if (scope.Count > 0) continue;
            if (key == "*TRANSFORM") transformedCoordinates = true;
            if (key == "*AMPLITUDE" && header == null)
            {
                if (declared == 0) InpAmplitudeImport.Add(model, block, dialect, amplitudeNames, report);
                else
                {
                    amplitudeBarrier = Math.Min(amplitudeBarrier, steps.Count);
                    report?.Invoke("Skipped INP *AMPLITUDE after the first STEP; dependent history cannot be reconstructed safely.");
                }
                continue;
            }
            if (key == "*STEP")
            {
                if (header != null) throw new InvalidDataException("Invalid INP nested STEP.");
                if (++declared > 1000) throw new NotSupportedException("INP contains more than 1000 steps.");
                header = block; contents = [];
            }
            else if (key == "*END STEP")
            {
                if (header == null) throw new InvalidDataException("Invalid INP END STEP without STEP.");
                if (block.Options.Count != 0 || block.Rows.Length != 0) throw new InvalidDataException("Invalid INP END STEP data.");
                steps.Add((header, contents));
                header = null; contents = [];
            }
            else if (header != null)
            {
                if (contents.Count >= 1000) throw new NotSupportedException("INP step exceeds 1000 keyword blocks.");
                contents.Add(block);
            }
            else if (key == "*BOUNDARY")
            {
                if (declared != 0) { report?.Invoke("Skipped *BOUNDARY outside an initial definition or supported step."); continue; }
                if (initial.Count >= 1000) throw new NotSupportedException("INP initial boundary definitions exceed 1000 blocks.");
                initial.Add(block);
            }
            else if (key is "*STATIC" or "*CLOAD") report?.Invoke("Skipped " + key + " outside a supported step.");
        }
        if (header != null) throw new InvalidDataException("Invalid INP unclosed STEP.");
        var history = new History(dialect);
        bool blocked = false;
        int totalConditions = 0;
        for (int index = 0; index < steps.Count; index++)
        {
            var item = steps[index];
            if (index >= amplitudeBarrier) blocked = true;
            if (blocked) { report?.Invoke("Skipped dependent INP step after an unsupported or incomplete history step."); continue; }
            if (transformedCoordinates) { report?.Invoke("Skipped INP static history with unsupported TRANSFORM coordinates; no default step substituted."); blocked = true; continue; }
            bool incomplete = false;
            void Notice(string message) { incomplete = true; report?.Invoke(message); }
            var nodeSetsBefore = model.Mesh.NodeSets.Keys.ToHashSet(StringComparer.Ordinal);
            try { blocked = !Add(model, item.Header, item.Contents, model.StepCollection.StepsList.Count == 0 ? initial : [], history, Notice) || incomplete; }
            catch (UnsupportedHistory error)
            {
                foreach (string name in model.Mesh.NodeSets.Keys.Where(name => !nodeSetsBefore.Contains(name)).ToArray()) model.Mesh.NodeSets.Remove(name);
                report?.Invoke("Skipped INP history step: " + error.Message);
                blocked = true;
            }
            if (model.StepCollection.StepsList.LastOrDefault() is { } last)
                totalConditions = checked(totalConditions + last.BoundaryConditions.Count + last.Loads.Count);
            if (totalConditions > 100000) throw new NotSupportedException("INP static histories exceed 100000 materialized conditions.");
        }
        if (declared == 0 && initial.Count != 0) report?.Invoke("Skipped initial boundary definitions because no STEP was declared.");
        return declared != 0;
    }

    private static bool Add(FeModel model, InpAnalysisImport.Block header, List<InpAnalysisImport.Block> blocks,
                            List<InpAnalysisImport.Block> initial, History history, Action<string>? report)
    {
        if (!Options(header, ["NAME", "NLGEOM", "INC"], report)) { report?.Invoke("Skipped INP step with unsupported step options; no default step substituted."); return false; }
        if (header.Rows.Length != 0) throw new InvalidDataException("Invalid INP STEP data.");
        if (initial.Concat(blocks).Where(block => block.Keyword is "*BOUNDARY" or "*CLOAD").Sum(block => block.Rows.Length) > 10000)
            throw new NotSupportedException("INP static conditions exceed 10000 rows.");
        var procedure = blocks.Where(block => block.Keyword is "*STATIC" or "*DYNAMIC" or "*FREQUENCY" or "*BUCKLE" or "*HEAT TRANSFER" or
            "*COUPLED TEMPERATURE-DISPLACEMENT" or "*UNCOUPLED TEMPERATURE-DISPLACEMENT").ToArray();
        if (procedure.Length != 1 || procedure[0].Keyword != "*STATIC")
        { report?.Invoke("Skipped INP step without one supported STATIC procedure; no default step substituted."); return false; }
        var control = procedure[0];
        if (!Options(control, [], report)) { report?.Invoke("Skipped INP step with unsupported STATIC settings; no default step substituted."); return false; }
        string name = header.Options.GetValueOrDefault("NAME", model.StepCollection.StepsList.Select(step => step.Name).ToArray().GetNextNumberedKey("Step"));
        if (string.IsNullOrWhiteSpace(name) || name.Length > 128 || name != name.Trim() || !NamedClass.CheckName(name, null))
            throw new InvalidDataException("Invalid INP step name.");
        if (model.StepCollection.StepsList.Any(step => step.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Invalid INP duplicate step name.");
        if (history.Dialect == InpHistoryDialect.Abaqus)
            foreach (string key in new[] { "*BOUNDARY", "*CLOAD" })
                if (blocks.Where(block => block.Keyword == key && block.Options.Keys.All(option => option is "OP" or "AMPLITUDE"))
                    .Select(Operation).Distinct().Count() > 1)
                    throw new UnsupportedHistory("mixed OP modes within an Abaqus step require consistent reset declarations.");
        var step = new StaticStep(name, false) { Nlgeom = model.StepCollection.StepsList.LastOrDefault()?.Nlgeom ?? false };
        bool previousNlgeom = step.Nlgeom;
        if (header.Options.TryGetValue("NLGEOM", out string? nlgeom))
            step.Nlgeom = nlgeom.ToUpperInvariant() switch { "" or "YES" => true, "NO" => false, _ => throw new InvalidDataException("Invalid INP NLGEOM value.") };
        if (previousNlgeom && !step.Nlgeom) throw new UnsupportedHistory("turning NLGEOM off after a nonlinear step cannot be exported faithfully.");
        if (header.Options.TryGetValue("INC", out string? inc)) step.MaxIncrements = PositiveInteger(inc);
        if (control.Rows.Length > 1) throw new InvalidDataException("Invalid INP STATIC data rows.");
        if (control.Rows.Length == 1)
        {
            var values = control.Rows[0].Split(',').Select(value => value.Trim()).ToArray();
            if (values.Length > 4) throw new InvalidDataException("Invalid INP STATIC data width.");
            double? At(int index) => index < values.Length && values[index].Length != 0 ? Number(values[index]) : null;
            var dt = At(0); var period = At(1); var min = At(2); var max = At(3);
            if (new[] { dt, period, min, max }.Any(value => value is <= 0)) throw new InvalidDataException("Invalid INP STATIC increments; require positive values.");
            step.IncrementationType = IncrementationTypeEnum.Automatic;
            // Period first avoids the setters silently clipping a valid increment against the default period.
            if (period != null) step.TimePeriod = period.Value;
            if (dt != null) step.InitialTimeIncrement = dt.Value;
            if (min != null) step.MinTimeIncrement = min.Value;
            if (max != null) step.MaxTimeIncrement = max.Value;
            if (step.MinTimeIncrement > step.MaxTimeIncrement) throw new InvalidDataException("Invalid INP STATIC increment range.");
        }
        if (model.StepCollection.StepsList.LastOrDefault() is StaticStep previous)
        {
            var independent = StaticModelMetadata.CopyStaticStep(previous);
            InpAmplitudeImport.FreezeStepTime(model, independent, previous.TimePeriod);
            foreach (var boundary in independent.BoundaryConditions.Values) step.AddBoundaryCondition(boundary);
            foreach (var force in independent.Loads.Values) step.AddLoad(force);
        }
        history.StartStep();
        foreach (var block in initial)
        {
            if (block.Options.ContainsKey("AMPLITUDE")) { report?.Invoke("Skipped initial BOUNDARY with AMPLITUDE; only in-step amplitude conditions are supported."); continue; }
            Operation(block); Boundary(model, step, block, history, report);
        }
        bool boundarySeen = false, forceSeen = false;
        if (blocks.Any(block => block.Keyword is "*NODE" or "*ELEMENT" or "*NSET" or "*ELSET" or "*SURFACE" or "*MODEL CHANGE" or "*RESTART" or "*AMPLITUDE"))
            throw new UnsupportedHistory("mesh changes/restarts or amplitude definitions inside a step are not supported.");
        foreach (var block in blocks)
        {
            if (block.Keyword is "*BOUNDARY" or "*CLOAD")
            {
                bool first = block.Keyword == "*BOUNDARY" ? !boundarySeen : !forceSeen;
                if (block.Keyword == "*BOUNDARY") boundarySeen = true; else forceSeen = true;
                if (!Options(block, ["OP", "AMPLITUDE"], report)) continue;
                if (InpAmplitudeImport.Resolve(model, block, report) == null) continue;
                bool reset = Operation(block) == "NEW" && first;
                if (block.Keyword == "*BOUNDARY")
                {
                    if (reset) step.BoundaryConditions.Clear();
                    Boundary(model, step, block, history, report);
                }
                else
                {
                    if (reset) { step.Loads.Clear(); history.LoadDofs.Clear(); history.InheritedLoads.Clear(); }
                    Forces(model, step, block, history, report);
                }
            }
            else if (block.Keyword is "*MATERIAL" or "*ELASTIC" or "*DENSITY" or "*SOLID SECTION")
                report?.Invoke("Skipped " + block.Keyword + " inside STEP; this definition belongs at model level.");
            else if (block.Keyword is not ("*STATIC" or "*NODE FILE" or "*EL FILE" or "*NODE PRINT" or "*EL PRINT" or "*OUTPUT" or "*NODE OUTPUT" or "*ELEMENT OUTPUT" or "*CONTACT FILE" or "*CONTACT PRINT" or "*CONTACT OUTPUT"))
                report?.Invoke("Skipped unsupported history keyword " + block.Keyword + "; dependent steps cannot be reconstructed safely.");
        }
        if (step.BoundaryConditions.Count + step.Loads.Count > 10000)
            throw new NotSupportedException("INP static step exceeds 10000 materialized conditions.");
        // Minimal FRD output makes the external-solver workflow usable; source output requests remain reported as skipped.
        step.AddFieldOutput(new NodalFieldOutput("displacement", NodalFieldVariable.U));
        step.AddFieldOutput(new ElementFieldOutput("stress", ElementFieldVariable.S));
        model.StepCollection.AddStep(step);
        return true;
    }

    private static void Boundary(FeModel model, StaticStep step, InpAnalysisImport.Block block, History history, Action<string>? report)
    {
        if (!Options(block, ["OP", "AMPLITUDE"], report)) return;
        string? amplitude = InpAmplitudeImport.Resolve(model, block, report);
        if (amplitude == null) return;
        foreach (string row in block.Rows)
        {
            var fields = row.TrimEnd(',').Split(',').Select(value => value.Trim()).ToArray();
            if (fields.Length < 2 || fields.Length > 4) throw new InvalidDataException("Invalid INP BOUNDARY row.");
            int first, last; double value;
            if (fields[1].Equals("ENCASTRE", StringComparison.OrdinalIgnoreCase))
            {
                if (fields.Length != 2) throw new InvalidDataException("Invalid INP ENCASTRE row.");
                first = 1; last = 6; value = 0;
            }
            else if (int.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out first))
            {
                last = fields.Length > 2 && fields[2].Length != 0 ? PositiveInteger(fields[2]) : first;
                value = fields.Length == 4 && fields[3].Length != 0 ? Number(fields[3]) : 0;
                if (first <= 0 || first > last) throw new InvalidDataException("Invalid INP boundary DOF range.");
                if (first is < 1 or > 6 || last > 6) { report?.Invoke("Skipped unsupported INP BOUNDARY degree of freedom."); continue; }
            }
            else { report?.Invoke("Skipped unsupported INP BOUNDARY type " + fields[1] + "."); continue; }
            var region = Region(model, fields[0], history, report);
            if (region == null) continue;
            foreach (var old in step.BoundaryConditions.Values.Cast<DisplacementRotation>().ToArray())
            {
                var values = Components(old);
                if (!old.RegionName.Equals(region, StringComparison.Ordinal))
                {
                    if (Enumerable.Range(first - 1, last - first + 1).Any(index => !double.IsNaN(values[index].Value) && (values[index].Value != value || old.AmplitudeName != amplitude)) &&
                        Overlaps(model, old.RegionName, region))
                        throw new UnsupportedHistory("overlapping boundary aliases with different prescribed values are not supported.");
                    continue;
                }
                for (int index = first - 1; index < last; index++) values[index].SetEquationFromValue(double.NaN);
                if (values.All(component => double.IsNaN(component.Value))) step.BoundaryConditions.Remove(old.Name);
            }
            string name = step.BoundaryConditions.GetNextNumberedKey("Displacement_rotation");
            var boundary = new DisplacementRotation(name, region, RegionTypeEnum.NodeSetName, false, false, 0) { AmplitudeName = amplitude };
            var components = Components(boundary);
            for (int dof = first; dof <= last; dof++) components[dof - 1].SetEquationFromValue(value);
            step.AddBoundaryCondition(boundary);
        }
    }
    private static void Forces(FeModel model, StaticStep step, InpAnalysisImport.Block block, History history, Action<string>? report)
    {
        if (!Options(block, ["OP", "AMPLITUDE"], report)) return;
        string? amplitude = InpAmplitudeImport.Resolve(model, block, report);
        if (amplitude == null) return;
        foreach (string row in block.Rows)
        {
            var fields = row.TrimEnd(',').Split(',').Select(value => value.Trim()).ToArray();
            if (fields.Length != 3) throw new InvalidDataException("Invalid INP CLOAD row.");
            int dof = PositiveInteger(fields[1]); double value = Number(fields[2]);
            if (dof > 3) { report?.Invoke("Skipped INP CLOAD moment/unsupported degree of freedom; only translational forces are supported."); continue; }
            var region = Region(model, fields[0], history, report);
            if (region == null) continue;
            var inherited = step.Loads.Values.Cast<CLoad>().Where(load => history.InheritedLoads.Contains(load.Name) &&
                history.LoadDofs.GetValueOrDefault(load.Name) == dof).ToArray();
            if (inherited.Any(load => load.RegionName != region && Overlaps(model, load.RegionName, region)))
                throw new UnsupportedHistory("overlapping load aliases require unsupported dialect-specific history remapping.");
            if (history.ModifiedForces.Add((region, dof)))
                foreach (var old in inherited.Where(load => load.RegionName == region))
                { step.Loads.Remove(old.Name); history.LoadDofs.Remove(old.Name); history.InheritedLoads.Remove(old.Name); }
            if (step.Loads.Values.Cast<CLoad>().Any(load => !history.InheritedLoads.Contains(load.Name) &&
                history.LoadDofs.GetValueOrDefault(load.Name) == dof && load.AmplitudeName != amplitude && Overlaps(model, load.RegionName, region)))
                throw new UnsupportedHistory("same-step overlapping forces with different amplitudes cannot be reconstructed safely.");
            double[] force = [0, 0, 0]; force[dof - 1] = value;
            string name = step.Loads.GetNextNumberedKey("Concentrated_force");
            step.AddLoad(new CLoad(name, region, RegionTypeEnum.NodeSetName, force[0], force[1], force[2], false, false, 0) { AmplitudeName = amplitude });
            history.LoadDofs[name] = dof;
        }
    }
    private static string? Region(FeModel model, string text, History history, Action<string>? report)
    {
        var set = model.Mesh.NodeSets.Values.SingleOrDefault(set => set.Name.Equals(text, StringComparison.OrdinalIgnoreCase));
        if (set != null) return set.Name;
        if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) && id > 0 && model.Mesh.Nodes.ContainsKey(id))
        {
            if (history.NodeRegions.TryGetValue(id, out string? saved)) return saved;
            string name = "__inp_node_" + id;
            int suffix = 1;
            while (model.Mesh.GetAllMeshEntityNames().Any(existing => existing.Equals(name, StringComparison.OrdinalIgnoreCase))) name = "__inp_node_" + id + "_" + suffix++;
            var single = new FeNodeSet(name, [id]); model.Mesh.UpdateNodeSetCenterOfGravity(single);
            model.Mesh.NodeSets.Add(name, single);
            history.NodeRegions[id] = name;
            return name;
        }
        report?.Invoke("Skipped INP condition on unavailable node/node set " + text + ".");
        return null;
    }
    private sealed class UnsupportedHistory(string message) : Exception(message);
    private sealed class History(InpHistoryDialect dialect)
    {
        internal InpHistoryDialect Dialect { get; } = dialect;
        internal Dictionary<int, string> NodeRegions { get; } = [];
        internal Dictionary<string, int> LoadDofs { get; } = new(StringComparer.Ordinal);
        internal HashSet<string> InheritedLoads { get; private set; } = [];
        internal HashSet<(string Region, int Dof)> ModifiedForces { get; } = [];
        internal void StartStep() { InheritedLoads = LoadDofs.Keys.ToHashSet(StringComparer.Ordinal); ModifiedForces.Clear(); }
    }
    private static EquationContainer[] Components(DisplacementRotation boundary)
        => [boundary.U1, boundary.U2, boundary.U3, boundary.UR1, boundary.UR2, boundary.UR3];
    private static bool Overlaps(FeModel model, string first, string second)
    {
        var a = model.Mesh.NodeSets[first].Labels; var b = model.Mesh.NodeSets[second].Labels;
        var smaller = a.Length < b.Length ? a : b; var larger = a.Length < b.Length ? b : a;
        var ids = smaller.ToHashSet();
        return larger.Any(ids.Contains);
    }
    private static string Operation(InpAnalysisImport.Block block)
    {
        string value = block.Options.GetValueOrDefault("OP", "MOD").ToUpperInvariant();
        return value is "MOD" or "NEW" ? value : throw new InvalidDataException("Invalid INP OP value; choose MOD or NEW.");
    }
    private static bool Options(InpAnalysisImport.Block block, string[] allowed, Action<string>? report)
    {
        var unsupported = block.Options.Keys.Where(key => !allowed.Contains(key, StringComparer.OrdinalIgnoreCase)).ToArray();
        if (unsupported.Length == 0) return true;
        report?.Invoke("Skipped " + block.Keyword + " block with unsupported options: " + string.Join(", ", unsupported) + ".");
        return false;
    }
    private static int PositiveInteger(string value) => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) && number > 0
        ? number : throw new InvalidDataException("Invalid INP positive integer.");
    private static double Number(string value) => double.TryParse(value.Replace('D', 'E').Replace('d', 'e'), NumberStyles.Float, CultureInfo.InvariantCulture, out double number) && double.IsFinite(number)
        ? number : throw new InvalidDataException("Invalid INP static/condition numeric value.");
}
