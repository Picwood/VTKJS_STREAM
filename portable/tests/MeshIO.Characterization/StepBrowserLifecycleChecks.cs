using CaeModel;
using Mustelem.Application;
using Mustelem.Persistence;

internal static class StepBrowserLifecycleChecks
{
    internal static void Run(Action<bool, string> check)
    {
        string root = Directory.CreateTempSubdirectory("browser-steps-").FullName;
        try
        {
            var model = new StaticModelWorkflow(2).Model;
            var first = (StaticStep)model.StepCollection.StepsList[0]; var second = (StaticStep)model.StepCollection.StepsList[1];
            model.Amplitudes.Add("Ramp", new AmplitudeTabular("Ramp", [[0, 0], [1, 1]]));
            first.Loads["force"].AmplitudeName = "Ramp"; first.BoundaryConditions["left"].AmplitudeName = "Ramp";
            second.AddFieldOutput(new NodalFieldOutput("target-only", NodalFieldVariable.RF));
            second.SolverType = SolverTypeEnum.Spooles; second.OutputFrequency = 3;
            string source = Path.Combine(root, "source.pma"); StaticProjectArchive.Save(source, model); byte[] bytes = File.ReadAllBytes(source);
            string copied = Path.Combine(root, "copied.pma"); ProjectSteps.CopyConditionsCopy(source, copied, "load-1", "load-2");
            var copyModel = StaticProjectArchive.Open(copied).Model; var target = (StaticStep)copyModel.StepCollection.StepsList[1];
            check(target.Loads["force"].AmplitudeName == "Ramp" && target.BoundaryConditions["left"].AmplitudeName == "Ramp", "explicit condition copy preserves amplitude references");
            check(target.FieldOutputs.ContainsKey("target-only") && target.FieldOutputs.Count == second.FieldOutputs.Count && target.SolverType == SolverTypeEnum.Spooles && target.OutputFrequency == 3,
                "copying conditions keeps target output requests and step controls");
            check(!ReferenceEquals(target.Loads["force"], copyModel.StepCollection.StepsList[0].Loads["force"]), "condition copies do not share mutable definitions");
            string changed = Path.Combine(root, "changed.pma"); ProjectLoads.SaveForceCopy(copied, changed, "load-2", "force", 9, 0, 0);
            var changedModel = StaticProjectArchive.Open(changed).Model;
            check(((STLoad)changedModel.StepCollection.StepsList[0].Loads["force"]).F1.Value == 1 && ((STLoad)changedModel.StepCollection.StepsList[1].Loads["force"]).F1.Value == 9,
                "later condition edits remain independent from the source step");
            string increments = Path.Combine(root, "increments.pma");
            ProjectSteps.SaveCopy(source, increments, "load-1", new("load-1", false, IncrementationTypeEnum.Automatic, 2, .5, .6, .25, 200, "Spooles", 2));
            var step = ProjectSteps.List(increments)[0];
            check(step.InitialTimeIncrement == .5 && step.MaxTimeIncrement == .25 && step.MinTimeIncrement == .6 && step.SolverType == "Spooles" && step.OutputFrequency == 2,
                "step controls preserve reference-permitted initial/max/min ordering without silently clipping the initial increment");
            string large = Path.Combine(root, "large.pma");
            ProjectSteps.AddCopy(source, large, new("Long", false, IncrementationTypeEnum.Automatic, 10, 2, .01, 3, 250));
            check(ProjectSteps.List(large).Last().InitialTimeIncrement == 2, "new period is configured before increments larger than constructor defaults");
            string direct = Path.Combine(root, "direct.pma");
            ProjectSteps.SaveCopy(increments, direct, "load-1", new("load-1", false, IncrementationTypeEnum.Direct, 1, .25, .6, .25, 100));
            var directStep = (StaticStep)StaticProjectArchive.Open(direct).Model.StepCollection.StepsList[0];
            check(directStep.Direct && directStep.SolverType == SolverTypeEnum.Spooles && directStep.OutputFrequency == 2, "direct mode synchronizes export flags and omitted solver/frequency changes preserve existing values");
            string tail = Path.Combine(root, "tail.pma"); ProjectSteps.SaveCopy(source, tail, "load-2", new("load-2", true));
            string nonlinear = Path.Combine(root, "nonlinear.pma"); ProjectSteps.SaveCopy(tail, nonlinear, "load-1", new("load-1", true));
            check(ProjectSteps.List(nonlinear).All(value => value.Nlgeom), "active nonlinear step sequences can be configured from the last step backward");
            void Refuse(Action<string> edit, string message)
            {
                string path = Path.Combine(root, Guid.NewGuid()+".pma"); bool rejected = false;
                try { edit(path); } catch (Exception error) when (error is ArgumentException or NotSupportedException) { rejected = true; }
                check(rejected && !File.Exists(path) && File.ReadAllBytes(source).SequenceEqual(bytes), message);
            }
            Refuse(path => ProjectSteps.SaveCopy(source, path, "load-1", new("load-1", true)), "nonlinear flags cannot silently remain active in a later step labelled linear");
            Refuse(path => ProjectSteps.SaveCopy(nonlinear, path, "load-2", new("load-2", false)), "turning NLGEOM off after an active nonlinear step is refused atomically");
            Refuse(path => ProjectSteps.AddCopy(nonlinear, path, new("Linear-tail")), "new linear tail steps cannot silently inherit nonlinear export behavior");
            Refuse(path => ProjectSteps.CopyConditionsCopy(source, path, "load-1", "load-1"), "condition copy requires distinct source/target steps");
            Refuse(path => ProjectSteps.CopyConditionsCopy(source, path, "absent", "load-1"), "condition copy refuses unknown steps");
            Refuse(path => ProjectSteps.SaveCopy(source, path, "load-1", new("load-1", SolverType: "Unknown")), "unknown solver types are refused");
            Refuse(path => ProjectSteps.SaveCopy(source, path, "load-1", new("load-1", OutputFrequency: -1)), "invalid output frequency values are refused");
            Refuse(path => ProjectSteps.AddCopy(source, path, new("Invalid name")), "step name validation follows the production named-model rules");
            string reopened = Path.Combine(root, "reopened.pma"); StaticProjectArchive.Save(reopened, StaticProjectArchive.Open(increments));
            check(ProjectSteps.List(reopened)[0] == ProjectSteps.List(increments)[0], "step settings and child counts survive explicit PMA resave");
        }
        finally { Directory.Delete(root, true); }
    }
}
