using CaeModel;
using Mustelem.Application;
using Mustelem.Persistence;

internal static class InpHistoryImportChecks
{
    internal static void Run(Action<bool, string> check)
    {
        string root = Directory.CreateTempSubdirectory("inp-history-").FullName;
        const string mesh = "*NODE,NSET=ALL\n1,0,0,0\n2,1,0,0\n3,0,1,0\n4,0,0,1\n*ELEMENT,TYPE=C3D4,ELSET=Body\n1,1,2,3,4\n*NSET,NSET=TIP\n2\n";
        static string Step(string name, string rows = "", string options = "") => $"*STEP,NAME={name}{options}\n*STATIC\n.1,1,1e-5,.2\n{rows}*END STEP\n";
        string first = Step("Load", "*BOUNDARY\nALL,2,3\n*CLOAD\n2,1,1\n");
        try
        {
            (string Path, StaticStep[] Steps, string[] Report) Import(string text, InpHistoryDialect dialect = InpHistoryDialect.Calculix)
            {
                string source = Path.Combine(root, "source.inp"), target = Path.Combine(root, Guid.NewGuid() + ".pma");
                File.WriteAllText(source, mesh + text);
                var report = ProjectMeshImport.ImportWithReport(source, target, 1000, 0, dialect);
                return (target, StaticProjectArchive.Open(target).Model.StepCollection.StepsList.Cast<StaticStep>().ToArray(), report);
            }
            static double Force(StaticStep step, int dof = 1) => step.Loads.Values.Cast<CLoad>().Sum(load => dof switch { 1 => load.F1.Value, 2 => load.F2.Value, _ => load.F3.Value });
            foreach (var dialect in Enum.GetValues<InpHistoryDialect>())
            {
                var result = Import(first + Step("Hold") + Step("Change", "*CLOAD,OP=MOD\n2,1,2\n2,1,3\n") + Step("Release", "*CLOAD,OP=NEW\n"), dialect);
                check(result.Report.Length == 0 && result.Steps.Select(step => Force(step)).SequenceEqual(new[] { 1d, 1d, 5d, 0d }),
                    $"{dialect}: omitted loads carry, redefinitions replace, same-step contributions add, empty reset clears");
                check(result.Steps.All(step => step.BoundaryConditions.Count == 1), $"{dialect}: omitted supports carry through all steps");
                ((CLoad)result.Steps[1].Loads.Values.Single()).F1.SetEquationFromValue(77);
                check(Force(result.Steps[0]) == 1 && Force(result.Steps[2]) == 5, $"{dialect}: inherited conditions are independent copies");
                var reopened = Path.Combine(root, Guid.NewGuid() + ".pma");
                StaticProjectArchive.Save(reopened, StaticProjectArchive.Open(result.Path));
                check(ProjectSteps.List(reopened).Length == 4 && ProjectLoads.List(reopened).Sum(load => load.F1) == 7, $"{dialect}: histories survive archive reopen/resave");
            }
            var partial = Import(first + Step("Change", "*BOUNDARY\nALL,2,2,.5\n"));
            var supports = partial.Steps[1].BoundaryConditions.Values.Cast<DisplacementRotation>().ToArray();
            check(supports.Any(bc => bc.U2.Value == .5) && supports.Any(bc => bc.U3.Value == 0) &&
                ((DisplacementRotation)partial.Steps[0].BoundaryConditions.Values.Single()).U2.Value == 0,
                "changing one support DOF preserves other inherited DOFs and the previous step");
            var reset = Import(first + Step("Reset", "*BOUNDARY,OP=NEW\nALL,1,1\n*CLOAD,OP=NEW\n2,1,2\n2,1,3\n*CLOAD,OP=MOD\n2,1,4\n"));
            check(Force(reset.Steps[1]) == 9 && reset.Steps[1].BoundaryConditions.Count == 1 &&
                double.IsNaN(((DisplacementRotation)reset.Steps[1].BoundaryConditions.Values.Single()).U2.Value),
                "reset clears inherited conditions before accumulating all new rows, including reused generated names");
            var lateNew = Import(first + Step("Change", "*CLOAD\n2,1,2\n*CLOAD,OP=NEW\n2,1,3\n"));
            check(Force(lateNew.Steps[1]) == 5, "CalculiX later OP=NEW cards do not reset a second time");
            var mixed = Import(first + Step("Change", "*CLOAD,OP=NEW\n2,1,2\n*CLOAD\n2,1,3\n") + Step("Dependent"), InpHistoryDialect.Abaqus);
            check(mixed.Steps.Length == 1 && mixed.Report.Any(row => row.Contains("mixed OP")) && mixed.Report.Any(row => row.Contains("dependent")),
                "Abaqus mixed reset modes skip the step and dependent histories");
            var combinedAliases = Import(first.Replace("2,1,1\n", "2,1,1\nTIP,1,2\n") + Step("Change", "*CLOAD\n2,1,3\n"));
            check(combinedAliases.Steps.Length == 1 && combinedAliases.Report.Any(row => row.Contains("overlapping load aliases")),
                "all inherited overlapping aliases are checked before removing a matching load");
            var zero = Import(first.Replace("2,1,1", "2,2,0") + Step("Change", "*CLOAD\n2,2,3\n") + Step("Hold"));
            check(zero.Steps[1].Loads.Count == 1 && Force(zero.Steps[2], 2) == 3, "zero forces retain their direction for later replacement");
            var numeric = StaticProjectArchive.Open(zero.Path).Model.Mesh.NodeSets.Values.Count(set => set.Name.StartsWith("__inp_node_"));
            check(numeric == 1, "numeric node regions are reused across steps");
            foreach (string rows in new[] { "*CLOAD\nTIP,1,3\n", "*BOUNDARY\nTIP,2,2,1\n", "*MODEL CHANGE,REMOVE\nBody\n" })
            {
                var blocked = Import(first + Step("Unsafe", rows) + Step("Dependent"));
                check(blocked.Steps.Length == 1 && blocked.Report.Any(row => row.Contains("Skipped INP history step")), "ambiguous aliases and unsupported mesh changes cannot seed later histories");
            }
            var incomplete = Import(first + Step("Incomplete", "*DLOAD\nBody,P,1\n") + Step("Dependent"));
            check(incomplete.Steps.Length == 2 && incomplete.Report.Any(row => row.Contains("dependent")), "reported unsupported conditions form a dependency barrier");
            var nonlinear = Import(first.Replace("NAME=Load", "NAME=Load,NLGEOM=YES") + Step("Hold") + Step("Off", "", ",NLGEOM=NO"));
            check(nonlinear.Steps.Length == 2 && nonlinear.Steps.All(step => step.Nlgeom) && nonlinear.Report.Any(row => row.Contains("NLGEOM off")),
                "nonlinear geometry carries forward; unsupported deactivation is reported");
            var meshChange = Import(first + Step("MeshChange", "*NSET,NSET=Injected\n1\n"));
            check(!StaticProjectArchive.Open(meshChange.Path).Model.Mesh.NodeSets.ContainsKey("Injected"), "model-data cards inside steps cannot alter the imported global mesh");
            foreach (string invalid in new[] { first + Step("Load"), first + Step("Bad", "*CLOAD,OP=INVALID\n2,1,1\n") })
            {
                bool refused = false;
                try { Import(invalid); } catch (InvalidDataException) { refused = true; }
                check(refused, "duplicate step names and invalid supported reset options are rejected");
            }
        }
        finally { Directory.Delete(root, true); }
    }
}
