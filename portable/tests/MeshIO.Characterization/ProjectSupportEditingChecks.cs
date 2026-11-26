using CaeGlobals;
using CaeModel;
using PrePoMax.Application;
using PrePoMax.Persistence;

internal static class ProjectSupportEditingChecks
{
    internal static void Run(Action<bool, string> check)
    {
        string root = Directory.CreateTempSubdirectory("support-edit-").FullName;
        try
        {
            string source = Path.Combine(root, "source.pma");
            var model = new StaticModelWorkflow(2).Model;
            model.Amplitudes.Add("Ramp", new AmplitudeTabular("Ramp", [[0, 0], [1, 1]]));
            var original = model.StepCollection.StepsList[0].BoundaryConditions["left"];
            original.AmplitudeName = "Ramp"; original.Active = false;
            StaticProjectArchive.Save(source, model);
            byte[] bytes = File.ReadAllBytes(source);
            SupportDof free = new("Free"), fixedDof = new("Fixed");
            SupportDof[] dofs = [new("Prescribed", .002), free, new("Prescribed", 0), new("Prescribed", .125), free, new("Prescribed", 0)];
            string added = Path.Combine(root, "added.pma");
            ProjectSupportEditing.AddCopy(source, added, "load-1", new("New-support", "LEFT", "DisplacementRotation", dofs));
            var addedSupport = ProjectSupportEditing.List(added).Single(item => item.Name == "New-support");
            check(addedSupport.Dofs.SequenceEqual(dofs) && addedSupport.Region == "LEFT", "support editor retains all six free/prescribed displacement and rotation components");
            string edited = Path.Combine(root, "edited.pma");
            ProjectSupportEditing.SaveCopy(source, edited, "load-1", "left", new("Renamed", "RIGHT", "DisplacementRotation", dofs));
            var saved = ProjectSupportEditing.List(edited).Single(item => item.Name == "Renamed");
            check(saved.Region == "RIGHT" && saved.Amplitude == "Ramp" && !saved.Active && saved.CoordinateSystem == "Global", "replacement preserves amplitude, active state and coordinates while changing name/region/components");
            check(ProjectSupportEditing.List(edited).Single(item => item.Step == "load-2" && item.Name == "left").Region == "LEFT" && File.ReadAllBytes(source).SequenceEqual(bytes), "support replacement leaves other steps and source bytes unchanged");
            string renamed = Path.Combine(root, "renamed.pma");
            ProjectSupportEditing.RenameCopy(edited, renamed, "load-1", "Renamed", "renamed");
            check(ProjectSupportEditing.List(renamed).Any(item => item.Name == "renamed"), "case-only support rename is retained");
            string removed = Path.Combine(root, "removed.pma");
            ProjectSupportEditing.RemoveCopy(renamed, removed, "load-1", "renamed");
            check(ProjectSupportEditing.List(removed).All(item => item.Name != "renamed") && ProjectSupportEditing.List(removed).Any(item => item.Step == "load-2" && item.Name == "left"), "support removal is scoped to the selected step");
            string held = Path.Combine(root, "held.pma");
            ProjectSupportEditing.AddCopy(source, held, "load-1", new("Hold", "LEFT", "DisplacementRotation", [fixedDof, free, free, free, free, free]));
            check(ProjectSupportEditing.List(held).Single(item => item.Name == "Hold").Dofs[0].Mode == "Fixed" &&
                System.Text.Encoding.UTF8.GetString(AnalysisArchive.Open(held).Input).Contains("*Boundary, Fixed"), "fixed translation holds remain distinct from prescribed zero through persistence and export");
            string fixedPath = Path.Combine(root, "fixed.pma");
            ProjectSupportEditing.AddCopy(source, fixedPath, "load-1", new("Clamp", "LEFT", "Fixed"));
            string moved = Path.Combine(root, "moved.pma");
            ProjectSupportEditing.SaveCopy(fixedPath, moved, "load-1", "Clamp", new("Moved-clamp", "RIGHT", "Fixed"));
            check(ProjectSupportEditing.List(moved).Single(item => item.Name == "Moved-clamp").Kind == "Fixed", "fixed support region/name changes preserve its type");
            string reopened = Path.Combine(root, "reopened.pma"); StaticProjectArchive.Save(reopened, StaticProjectArchive.Open(edited));
            check(ProjectSupportEditing.List(reopened).Single(item => item.Name == "Renamed").Dofs.SequenceEqual(dofs), "edited support values survive explicit archive resave");
            void Reject(Action<string> edit, string reason)
            {
                string target = Path.Combine(root, Guid.NewGuid() + ".pma"); bool rejected = false;
                try { edit(target); } catch (Exception error) when (error is ArgumentException or NotSupportedException) { rejected = true; }
                check(rejected && !File.Exists(target) && File.ReadAllBytes(source).SequenceEqual(bytes), reason);
            }
            foreach (var invalid in new SupportSettings[] {
                new("LEFT", "LEFT", "DisplacementRotation", dofs), new("Invalid name", "LEFT", "DisplacementRotation", dofs),
                new("Bad", "UNKNOWN", "DisplacementRotation", dofs), new("Bad", "LEFT", "Unknown", dofs),
                new("Bad", "LEFT", "DisplacementRotation", [free, free, free, free, free, free]),
                new("Bad", "LEFT", "DisplacementRotation", [fixedDof, new("Prescribed", 0), free, free, free, free]),
                new("Bad", "LEFT", "DisplacementRotation", [free, free, free, fixedDof, free, free]),
                new("Bad", "LEFT", "DisplacementRotation", [new("Prescribed", double.NaN), free, free, free, free, free]),
                new("Bad", "LEFT", "DisplacementRotation", [new("Free", 1), free, free, free, free, free]),
                new("Bad", "LEFT", "DisplacementRotation", [free]), new("Bad", "LEFT", "Fixed", dofs) })
                Reject(target => ProjectSupportEditing.AddCopy(source, target, "load-1", invalid), "invalid support name/region/type/DOF state is rejected atomically");
            Reject(target => ProjectSupportEditing.RenameCopy(source, target, "load-1", "left", "TRANSVERSE"), "support names are unique ignoring case within a step");
            Reject(target => ProjectSupportEditing.RemoveCopy(source, target, "load-1", "absent"), "unknown support removal is rejected atomically");
            Reject(target => ProjectSupportEditing.SaveCopy(source, target, "load-1", "left", new("left", "LEFT", "Fixed")), "replacement cannot silently convert support types");
        }
        finally { Directory.Delete(root, true); }
    }
}
