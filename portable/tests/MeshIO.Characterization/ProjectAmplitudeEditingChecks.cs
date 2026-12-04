using CaeModel;
using Mustelem.Application;
using Mustelem.Persistence;

internal static class ProjectAmplitudeEditingChecks
{
    internal static void Run(Action<bool, string> check)
    {
        string root = Directory.CreateTempSubdirectory("amplitude-editor-").FullName;
        try
        {
            string source = Path.Combine(root, "source.pma");
            var model = new StaticModelWorkflow(2).Model;
            StaticProjectArchive.Save(source, model);
            byte[] before = File.ReadAllBytes(source);
            string added = Path.Combine(root, "added.pma");
            ProjectAmplitudes.AddCopy(source, added, new("Ramp", "StepTime", .125, .25, [[0, 0], [.5, 1], [1, .5]]));
            var reopened = StaticProjectArchive.Open(added).Model;
            check(ProjectAmplitudes.Detail(reopened, "ramp").Points[1][1] == 1 && ProjectAmplitudes.List(reopened).Single().ShiftX == .125, "tabular curve creation retains points/shifts and resolves names ignoring case");
            string support = Path.Combine(root, "support.pma");
            ProjectAmplitudes.AssignCopy(added, support, "load-1", "left", "Support", "ramp");
            check(ProjectSupportEditing.List(support).Single(item => item.Step == "load-1" && item.Name == "left").Amplitude == "Ramp" &&
                ProjectSupportEditing.List(support).Single(item => item.Step == "load-2" && item.Name == "left").Amplitude == "Default", "amplitude assignment affects only the selected support and step");
            // Existing workflow force is a surface traction: the nodal assignment boundary must reject it.
            string target = Path.Combine(root, "refused.pma"); bool refused = false;
            try { ProjectAmplitudes.AssignCopy(support, target, "load-1", "force", "NodalForce", "Ramp"); } catch (ArgumentException) { refused = true; }
            check(refused && !File.Exists(target), "nodal amplitude assignment cannot silently reinterpret a surface force");
            var withNodal = StaticProjectArchive.Open(support);
            withNodal.Model.StepCollection.StepsList[0].AddLoad(new CLoad("Nodal", "RIGHT", CaeGlobals.RegionTypeEnum.NodeSetName, 1, 0, 0, false, false, 0));
            string nodal = Path.Combine(root, "nodal.pma"); StaticProjectArchive.Save(nodal, withNodal);
            string assigned = Path.Combine(root, "assigned.pma"); ProjectAmplitudes.AssignCopy(nodal, assigned, "load-1", "Nodal", "NodalForce", "Ramp");
            string edited = Path.Combine(root, "edited.pma");
            ProjectAmplitudes.SaveCopy(assigned, edited, "ramp", new("Changed", "TotalTime", 0, .5, [[0, 0], [1, 2]]));
            var changed = StaticProjectArchive.Open(edited).Model;
            check(changed.StepCollection.StepsList[0].BoundaryConditions["left"].AmplitudeName == "Changed" && changed.StepCollection.StepsList[0].Loads["Nodal"].AmplitudeName == "Changed" &&
                ProjectAmplitudes.List(changed).Single().Dependents.Length == 2, "curve replace-and-rename repairs support and force references and reports dependents");
            check(ProjectAmplitudes.Detail(changed, "Changed").TimeSpan == "TotalTime" && ProjectAmplitudes.Detail(changed, "Changed").Points[1][1] == 2, "curve replacement changes table and time basis without losing links");
            string renamed = Path.Combine(root, "renamed.pma"); ProjectAmplitudes.RenameCopy(edited, renamed, "changed", "changed");
            check(StaticProjectArchive.Open(renamed).Model.StepCollection.StepsList[0].Loads["Nodal"].AmplitudeName == "changed", "case-only rename retains canonical amplitude links");
            bool usedRejected = false;
            try { ProjectAmplitudes.RemoveCopy(renamed, target, "changed"); } catch (ArgumentException) { usedRejected = true; }
            check(usedRejected && !File.Exists(target), "used amplitude removal refuses dangling references");
            string detached = Path.Combine(root, "detached.pma"); ProjectAmplitudes.AssignCopy(renamed, detached, "load-1", "left", "Support", "Default");
            string detachedForce = Path.Combine(root, "detached-force.pma"); ProjectAmplitudes.AssignCopy(detached, detachedForce, "load-1", "Nodal", "NodalForce", "Default");
            string removed = Path.Combine(root, "removed.pma"); ProjectAmplitudes.RemoveCopy(detachedForce, removed, "changed");
            check(StaticProjectArchive.Open(removed).Model.Amplitudes.Count == 0, "unused curves can be removed after explicit Default assignments");
            check(File.ReadAllBytes(source).SequenceEqual(before), "curve operations preserve the original archive bytes");
            string copy = Path.Combine(root, "copy.pma"); StaticProjectArchive.Save(copy, StaticProjectArchive.Open(edited));
            check(ProjectAmplitudes.Detail(StaticProjectArchive.Open(copy).Model, "Changed").Points[1][1] == 2, "edited curve data survives explicit PMA resave");
            var detail = ProjectAmplitudes.Detail(changed, "Changed"); detail.Points[0][1] = 99;
            check(ProjectAmplitudes.Detail(changed, "Changed").Points[0][1] == 0, "curve read details do not expose mutable cached model arrays");
            foreach (var invalid in new AmplitudeSettings[] {
                new("Default", "StepTime", 0, 0, [[0, 0]]), new("Bad name", "StepTime", 0, 0, [[0, 0]]),
                new("Bad", "Unknown", 0, 0, [[0, 0]]), new("Bad", "StepTime", double.NaN, 0, [[0, 0]]),
                new("Bad", "StepTime", 0, 0, []), new("Bad", "StepTime", 0, 0, [[0]]),
                new("Bad", "StepTime", 0, 0, [[0, 1], [0, 2]]), new("Bad", "StepTime", 0, 0, [[-1, 1]]),
                new("Bad", "StepTime", 0, 0, [[0, double.PositiveInfinity]]) })
            {
                string rejected = Path.Combine(root, Guid.NewGuid()+".pma"); bool failed = false;
                try { ProjectAmplitudes.AddCopy(source, rejected, invalid); } catch (ArgumentException) { failed = true; }
                check(failed && !File.Exists(rejected) && File.ReadAllBytes(source).SequenceEqual(before), "invalid amplitude definitions reject without changing source/destination");
            }
            var inactive = StaticProjectArchive.Open(added); inactive.Model.Amplitudes["Ramp"].Active = false;
            string inactivePath = Path.Combine(root, "inactive.pma"); StaticProjectArchive.Save(inactivePath, inactive);
            string updatedInactive = Path.Combine(root, "updated-inactive.pma"); ProjectAmplitudes.SaveCopy(inactivePath, updatedInactive, "Ramp", new("Ramp", "StepTime", 0, 0, [[0, 0], [1, 1]]));
            check(!StaticProjectArchive.Open(updatedInactive).Model.Amplitudes["Ramp"].Active, "curve replacement preserves active state");
        }
        finally { Directory.Delete(root, true); }
    }
}
