using CaeModel;
using Mustelem.Application;
using Mustelem.Persistence;

internal static class InpAmplitudeImportChecks
{
    internal static void Run(Action<bool, string> check)
    {
        string root = Directory.CreateTempSubdirectory("inp-amplitude-").FullName;
        const string mesh = "*NODE,NSET=ALL\n1,0,0,0\n2,1,0,0\n3,0,1,0\n4,0,0,1\n*ELEMENT,TYPE=C3D4,ELSET=Body\n1,1,2,3,4\n";
        const string curve = "*AMPLITUDE,NAME=Ramp\n0,0,.5,1,\n1,.5\n";
        static string Step(string name, string rows = "", string controls = ".25,1,.00001,.25") => $"*STEP,NAME={name}\n*STATIC\n{controls}\n{rows}*END STEP\n";
        string first = Step("Load", "*BOUNDARY,AMPLITUDE=ramp\nALL,2,2,2\n*CLOAD,AMPLITUDE=RAMP\n2,1,4\n");
        try
        {
            (string Path, FeModel Model, string[] Report) Import(string text, InpHistoryDialect dialect = InpHistoryDialect.Calculix)
            {
                string source = Path.Combine(root, "source.inp"), target = Path.Combine(root, Guid.NewGuid() + ".pma");
                File.WriteAllText(source, mesh + text);
                var report = ProjectMeshImport.ImportWithReport(source, target, 1000, 0, dialect);
                return (target, StaticProjectArchive.Open(target).Model, report);
            }
            foreach (var dialect in Enum.GetValues<InpHistoryDialect>())
            {
                var result = Import(curve + first + Step("Hold") + Step("Change", "*CLOAD\n2,1,7\n"), dialect);
                var steps = result.Model.StepCollection.StepsList;
                var amp = result.Model.Amplitudes["Ramp"];
                check(result.Report.Length == 0 && amp.TimeSpan == AmplitudeTimeSpanEnum.StepTime && amp.TimeAmplitude.Length == 3 && amp.TimeAmplitude[1][1] == 1,
                    $"{dialect}: multi-pair/trailing-comma tabular amplitudes and canonical references import");
                var firstForce = (CLoad)steps[0].Loads.Values.Single();
                var heldForce = (CLoad)steps[1].Loads.Values.Single();
                var heldBoundary = (DisplacementRotation)steps[1].BoundaryConditions.Values.Single();
                check(firstForce.F1.Value == 4 && firstForce.AmplitudeName == "Ramp" && heldForce.F1.Value == 2 && heldForce.AmplitudeName == Amplitude.DefaultAmplitudeName &&
                    heldBoundary.U2.Value == 1 && heldBoundary.AmplitudeName == Amplitude.DefaultAmplitudeName,
                    $"{dialect}: propagated step-time conditions freeze their actual endpoint without changing earlier steps");
                check(((CLoad)steps[2].Loads.Values.Single()).F1.Value == 7, $"{dialect}: later unmodified reference values replace frozen amplitude loads");
                string copy = Path.Combine(root, Guid.NewGuid() + ".pma"); StaticProjectArchive.Save(copy, StaticProjectArchive.Open(result.Path));
                check(StaticProjectArchive.Open(copy).Model.Amplitudes["Ramp"].TimeAmplitude[2][1] == .5 && ProjectSteps.List(copy).Length == 3,
                    $"{dialect}: amplitude definitions and materialized histories survive resave");
                var total = Import(curve.Replace("NAME=Ramp", "NAME=Ramp,TIME=TOTAL TIME") + first + Step("Hold"), dialect);
                check(total.Model.StepCollection.StepsList.All(step => ((CLoad)step.Loads.Values.Single()).AmplitudeName == "Ramp" &&
                    ((CLoad)step.Loads.Values.Single()).F1.Value == 4), $"{dialect}: total-time propagation retains the reference value and curve link");
            }
            var interpolated = Import(curve + first.Replace(".25,1,.00001,.25", ".25,.75,.00001,.25") + Step("Hold"));
            check(((CLoad)interpolated.Model.StepCollection.StepsList[1].Loads.Values.Single()).F1.Value == 3, "step-time endpoint interpolation uses the actual preceding period");
            foreach (var pair in new[] { (".25,.25,.00001,.25", 2d), (".25,2,.00001,.25", 2d) })
            {
                var clamped = Import(curve.Replace("0,0,.5,1,\n1,.5", ".5,.5,1,.5") + first.Replace(".25,1,.00001,.25", pair.Item1) + Step("Hold"));
                check(((CLoad)clamped.Model.StepCollection.StepsList[1].Loads.Values.Single()).F1.Value == pair.Item2, "amplitude endpoint continuation is constant outside its time range");
            }
            var shifted = Import(curve.Replace("NAME=Ramp", "NAME=Ramp,SHIFTX=.5,SHIFTY=.25") + first + Step("Hold"));
            check(((CLoad)shifted.Model.StepCollection.StepsList[1].Loads.Values.Single()).F1.Value == 5, "time and value shifts affect frozen endpoints");
            var abaqus = Import(curve.Replace("NAME=Ramp", "NAME=Ramp,DEFINITION=TABULAR,TIME=STEP TIME,VALUE=RELATIVE") + first, InpHistoryDialect.Abaqus);
            check(abaqus.Report.Length == 0 && abaqus.Model.Amplitudes["Ramp"].TimeSpan == AmplitudeTimeSpanEnum.StepTime, "explicit Abaqus tabular/relative/step-time definitions retain their meaning");
            foreach (string unsupported in new[] { "DEFINITION=SMOOTH STEP", "VALUE=ABSOLUTE", "SMOOTH=.1", "SCALEY=2", "NORMALIZED=YES", "USER" })
            {
                var result = Import(curve.Replace("NAME=Ramp", "NAME=Ramp," + unsupported) + first + Step("Dependent"), InpHistoryDialect.Abaqus);
                check(result.Model.Amplitudes.Count == 0 && result.Model.StepCollection.StepsList.Count == 1 &&
                    result.Model.StepCollection.StepsList[0].Loads.Count == 0 && result.Report.Any(row => row.Contains("dependent")),
                    "unsupported amplitude types/modifiers skip linked conditions and block dependent history");
            }
            var missing = Import(Step("Load", "*CLOAD\n2,1,4\n") + Step("Unavailable", "*CLOAD,OP=NEW,AMPLITUDE=Missing\n2,1,8\n"));
            check(((CLoad)missing.Model.StepCollection.StepsList[1].Loads.Values.Single()).F1.Value == 4, "unavailable amplitude skips the whole card including its reset");
            var mixed = Import(curve + Step("Mixed", "*CLOAD,AMPLITUDE=Ramp\n2,1,1\n*CLOAD\n2,1,2\n") + Step("Dependent"));
            check(mixed.Model.StepCollection.StepsList.Count == 0 && mixed.Report.Any(row => row.Contains("different amplitudes")), "same-node/DOF contributions with different curves are explicitly skipped");
            var distinct = Import(curve + Step("Mixed", "*BOUNDARY,AMPLITUDE=Ramp\nALL,1,1,1\n*BOUNDARY\n2,1,1,1\n"));
            check(distinct.Model.StepCollection.StepsList.Count == 0, "overlapping support aliases cannot hide different amplitude trajectories behind equal reference values");
            var late = Import(first.Replace(",AMPLITUDE=ramp", "").Replace(",AMPLITUDE=RAMP", "") + Step("Late", curve + "*CLOAD,AMPLITUDE=Ramp\n2,1,2\n") + Step("Dependent"));
            check(late.Model.Amplitudes.Count == 0 && late.Model.StepCollection.StepsList.Count == 1 && late.Report.Any(row => row.Contains("dependent")), "history-level amplitude definitions are reported rather than hoisted into earlier steps");
            var redefined = Import(curve + first + curve.Replace("1,.5", "1,9") + Step("Affected") + Step("Dependent"));
            check(redefined.Model.StepCollection.StepsList.Count == 1 && redefined.Report.Any(row => row.Contains("dependent")),
                "model-level redefinitions after a step cannot silently reuse an earlier amplitude");
            var exponent = Import(curve.Replace("1,.5", "1D0,5D-1") + first);
            check(exponent.Model.Amplitudes["Ramp"].TimeAmplitude[2][1] == .5, "Fortran D amplitude values parse independently of locale");
            var initial = Import(curve + "*BOUNDARY,AMPLITUDE=Ramp\nALL,1,1,1\n" + Step("Initial") + Step("Dependent"));
            check(initial.Model.StepCollection.StepsList.Count == 1 && initial.Model.StepCollection.StepsList[0].BoundaryConditions.Count == 0 && initial.Report.Any(row => row.Contains("initial BOUNDARY")),
                "amplitude-bearing initial boundaries are skipped without reinterpreting them as in-step conditions");
            foreach (string invalid in new[] { curve.Replace("1,.5", "1,NaN"), curve.Replace("1,.5", ".5,.5"), curve.Replace("0,0", "-1,0"),
                curve.Replace("1,.5", "1"), curve.Replace("NAME=Ramp", "NAME=Default"), curve + curve, curve + curve.Replace("NAME=Ramp", "NAME=Ramp,USER"), curve.Replace("NAME=Ramp", "NAME=Ramp,TIME=FREQUENCY"),
                curve.Replace("0,0,.5,1,\n1,.5", ""), curve.Replace("1,.5", "1,,.5") })
            {
                bool refused = false;
                try { Import(invalid + first); } catch (InvalidDataException) { refused = true; }
                check(refused, "malformed supported amplitude definitions reject atomically");
            }
        }
        finally { Directory.Delete(root, true); }
    }
}
