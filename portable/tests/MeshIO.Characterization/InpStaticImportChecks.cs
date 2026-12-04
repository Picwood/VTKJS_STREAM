using CaeGlobals;
using CaeModel;
using Mustelem.Application;
using Mustelem.Persistence;
using System.Text;

internal static class InpStaticImportChecks
{
    internal static void Run(Action<bool, string> check)
    {
        string root = Directory.CreateTempSubdirectory("inp-static-").FullName;
        const string mesh = "*NODE,NSET=ALL\n1,0,0,0\n2,1,0,0\n3,0,1,0\n4,0,0,1\n*ELEMENT,TYPE=C3D4,ELSET=Body\n1,1,2,3,4\n*NSET,NSET=LEFT\n1,3,4\n";
        const string step = "*STEP,NAME=Pull,NLGEOM=YES,INC=37\n*STATIC\n.1,1,1e-5,.2\n*BOUNDARY\nleft,1,3\n*CLOAD\n2,1,1D0\n*END STEP\n";
        try
        {
            string source = Path.Combine(root, "model.inp");
            string Import(string input, out string[] report)
            {
                File.WriteAllText(source, input);
                string target = Path.Combine(root, Guid.NewGuid() + ".pma");
                report = ProjectMeshImport.ImportWithReport(source, target, 1000, 0);
                return target;
            }
            string path = Import(mesh + step, out var report);
            var opened = StaticProjectArchive.Open(path); var model = opened.Model;
            var imported = (StaticStep)model.StepCollection.StepsList.Single();
            var boundary = (DisplacementRotation)imported.BoundaryConditions.Values.Single();
            var force = (CLoad)imported.Loads.Values.Single();
            check(report.Length == 0 && imported.Name == "Pull" && imported.Nlgeom && imported.MaxIncrements == 37 &&
                imported.IncrementationType == IncrementationTypeEnum.Automatic && imported.InitialTimeIncrement == .1 && imported.MaxTimeIncrement == .2,
                "INP static step retains its name, flags, increments and per-step membership without generating load-1");
            check(boundary.RegionName == "LEFT" && boundary.U1.Value == 0 && boundary.U2.Value == 0 && boundary.U3.Value == 0 &&
                double.IsNaN(boundary.UR1.Value), "INP ranged supports retain constrained and free components with canonical region names");
            check(model.Mesh.NodeSets[force.RegionName].Labels.SequenceEqual(new[] { 2 }) && force.F1.Value == 1 && force.F2.Value == 0 && force.F3.Value == 0,
                "numeric CLOAD nodes resolve through owned sets and preserve force-per-node components");
            string deck = Encoding.UTF8.GetString(AnalysisArchive.Open(path).Input);
            check(deck.Contains("*Static") && deck.Contains("*Boundary") && deck.Contains("*Cload") && deck.Contains("37"),
                "imported step, supports and forces drive production solver input");
            string copy = Path.Combine(root, "reopened.pma"); StaticProjectArchive.Save(copy, opened);
            check(ProjectSteps.List(copy).Single().Loads == 1 && ProjectLoads.List(copy).Single().F1 == 1 &&
                StaticProjectArchive.Open(copy).NodeSetIdentities.SequenceEqual(opened.NodeSetIdentities), "step conditions and generated node-set identities survive resave");
            string initial = Import(mesh + "*BOUNDARY\nLEFT,ENCASTRE\n" + step.Replace("*BOUNDARY\nleft,1,3\n", ""), out report);
            var encastre = (DisplacementRotation)StaticProjectArchive.Open(initial).Model.StepCollection.StepsList.Single().BoundaryConditions.Values.Single();
            check(encastre.U1.Value == 0 && encastre.UR3.Value == 0, "initial model-level ENCASTRE supports are applied to the imported first step");
            string defaultSettings = Import(mesh + "*STEP\n*STATIC\n*END STEP\n", out report);
            check(ProjectSteps.List(defaultSettings).Single().Name == "Step-1" && ProjectSteps.List(defaultSettings).Single().IncrementationType == "Default",
                "unnamed and default-increment static steps preserve source defaults");
            string upper = Import(mesh + step.Replace(".1,1,1e-5,.2", "2,10,.001,3"), out report);
            check(ProjectSteps.List(upper).Single().InitialTimeIncrement == 2, "valid increments larger than the constructor period are not silently clipped");
            foreach (string variant in new[] { step.Replace("*STATIC", "*FREQUENCY"), step.Replace("*STATIC", "*STATIC,DIRECT"), step.Replace("INC=37", "AMPLITUDE=Ramp"), "*TRANSFORM,NSET=LEFT\n0,1,0,1,0,0\n" + step })
            {
                string skipped = Import(mesh + variant, out report);
                check(StaticProjectArchive.Open(skipped).Model.StepCollection.StepsList.Count == 0 && report.Any(item => item.Contains("no default step")),
                    "unsupported procedures/settings never receive a fabricated default static step");
            }
            string history = Import(mesh + step + step.Replace("NAME=Pull", "NAME=Second"), out report);
            check(ProjectSteps.List(history).Length == 2 && ProjectLoads.List(history).All(load => load.F1 == 1), "later static steps replace inherited forces rather than accumulating them");
            string unsupported = Import(mesh + step.Replace("*BOUNDARY", "*BOUNDARY,AMPLITUDE=Ramp").Replace("2,1,1D0", "ALL,4,3"), out report);
            check(ProjectSteps.List(unsupported).Single().Boundaries == 0 && ProjectSteps.List(unsupported).Single().Loads == 0 &&
                report.Any(item => item.Contains("AMPLITUDE")) && report.Any(item => item.Contains("moment")), "unsupported amplitudes and moment DOFs are skipped without stripping their physical modifiers");
            string missing = Import(mesh + step.Replace("left,1,3", "MISSING,1,3").Replace("2,1,1D0", "999,1,1"), out report);
            check(ProjectSteps.List(missing).Single().Loads == 0 && report.Count(item => item.Contains("unavailable")) == 2,
                "conditions with unavailable regions are skipped without dangling model references");
            foreach (string invalid in new[] {
                step.Replace("INC=37", "INC=0"), step.Replace("NLGEOM=YES", "NLGEOM=maybe"), step.Replace(".1,1,1e-5,.2", "NaN,1"),
                step.Replace(".1,1,1e-5,.2", ".1,0"), step.Replace("left,1,3", "LEFT,3,1"), step.Replace("2,1,1D0", "2,1,NaN"),
                step.Replace("*END STEP\n", ""), step.Replace("*STATIC", "*STEP\n*STATIC"), "*END STEP\n", step.Replace("*CLOAD", "*CLOAD,X=1,X=2") })
            {
                File.WriteAllText(source, mesh + invalid); string target = Path.Combine(root, Guid.NewGuid() + ".pma");
                bool refused = false;
                try { ProjectMeshImport.ImportWithReport(source, target, 1000, 0); } catch (InvalidDataException) { refused = true; }
                check(refused && !File.Exists(target) && File.ReadAllText(source) == mesh + invalid, "malformed supported static definitions fail atomically without changing the source");
            }
        }
        finally { Directory.Delete(root, true); }
    }
}
