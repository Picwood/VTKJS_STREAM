using System.Security.Cryptography;
using CaeGlobals;
using CaeMesh;
using CaeModel;
using FileInOut.Output;
using FileInOut.Output.Calculix;
using PrePoMax.Application;
using PrePoMax.Persistence;

internal static class M05StaticAuthoringChecks
{
    public static void Run(Action<bool, string> check)
    {
        string root = Path.Combine(Path.GetTempPath(), "m05-authoring-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var workflow = new StaticModelWorkflow(1);
            var fixedSurface = new FeSurface("FIXED", "LEFT");
            fixedSurface.AddElementFace(FeFaceName.S6, "SOLID");
            workflow.Mesh.Surfaces.Add(fixedSurface.Name, fixedSurface);

            string stage = Path.Combine(root, "00-base.pma");
            StaticProjectArchive.Save(stage, workflow.Model);
            string StepFile(string tag) => Path.Combine(root, tag + ".pma");

            // 1. Reference points: add, edit, rename with dependent RigidBody & CLoad repair, guarded remove.
            string s1 = StepFile("01-rp-add");
            ProjectReferencePoints.AddCopy(stage, s1, new("RP-Main", 1.5, 0.5, 0.5));
            var rps = ProjectReferencePoints.List(s1);
            check(rps.Length == 1 && rps[0].Name == "RP-Main" && rps[0].X == 1.5 && rps[0].Y == 0.5 && rps[0].Z == 0.5,
                "M05 reference point creation stores exact coordinates");

            string s2 = StepFile("02-rigid-add");
            ProjectConstraints.AddRigidBodyCopy(s1, s2, new("RB-1", "RP-Main", "NodeSetName", "RIGHT"));
            string s3 = StepFile("03-rp-force");
            ProjectLoads.AddCopy(s2, s3, "load-1", "RP-Load", "RP-Main", ForceLoadCreationKind.ReferencePointForce, 12.5, -2.5, 0);

            bool blockedRpRemove = false;
            try { ProjectReferencePoints.RemoveCopy(s3, StepFile("bad-rp-rm"), "RP-Main"); }
            catch (NotSupportedException) { blockedRpRemove = true; }
            check(blockedRpRemove && !File.Exists(StepFile("bad-rp-rm")),
                "M05 reference point removal refuses deletion while referenced by RigidBody and CLoad");

            string s4 = StepFile("04-rp-rename");
            ProjectReferencePoints.RenameCopy(s3, s4, "RP-Main", "RP-Renamed");
            var reopened4 = StaticProjectArchive.Open(s4).Model;
            check(((RigidBody)reopened4.Constraints["RB-1"]).ReferencePointName == "RP-Renamed" &&
                  ((CLoad)reopened4.StepCollection.StepsList[0].Loads["RP-Load"]).RegionName == "RP-Renamed",
                "M05 reference point rename repairs dependent RigidBody and ReferencePointForce references");

            // 2. Constraints: Tie + SurfaceSpring + Rename + Active toggle + Validation refusal.
            string s5 = StepFile("05-tie-add");
            ProjectConstraints.AddTieCopy(s4, s5, new("Tie-1", "LOADED", "FIXED", 0.05, true));
            bool badTieSame = false;
            try { ProjectConstraints.AddTieCopy(s5, StepFile("bad-tie"), new("Tie-Bad", "LOADED", "LOADED", 0.01, true)); }
            catch (ArgumentException) { badTieSame = true; }
            check(badTieSame && !File.Exists(StepFile("bad-tie")),
                "M05 tie constraint refuses identical master and slave surfaces");

            string s6 = StepFile("06-spring-add");
            ProjectConstraints.AddSpringCopy(s5, s6, new("Spring-1", "FIXED", true, 100, 200, 300));
            string s7 = StepFile("07-tie-inactive");
            ProjectConstraints.SetActiveCopy(s6, s7, "Tie-1", false);
            string s8 = StepFile("08-spring-rename");
            ProjectConstraints.RenameCopy(s7, s8, "Spring-1", "Spring-Foundation");
            var constraints = ProjectConstraints.List(s8);
            check(constraints.Length == 3 &&
                  constraints.Any(c => c.Name == "Tie-1" && !c.Active && c.PositionTolerance == 0.05) &&
                  constraints.Any(c => c.Name == "Spring-Foundation" && c.StiffnessPerArea && c.K1 == 100 && c.K3 == 300),
                "M05 constraints preserve Tie, RigidBody and SurfaceSpring settings through active toggle and rename");

            // 3. Contacts: SurfaceInteraction + ContactPair + Rename + Dependent guard + ContactHistoryOutput.
            string s9 = StepFile("09-interaction-add");
            ProjectContacts.AddInteractionCopy(s8, s9, new("Law-1", "Linear", K: 5e6, FrictionCoefficient: 0.25, StickSlope: 1e4));
            string s10 = StepFile("10-pair-add");
            ProjectContacts.AddPairCopy(s9, s10, new("Pair-1", "Law-1", "SurfaceToSurface", SmallSliding: true, Adjust: true, AdjustmentSize: 0.01, "LOADED", "FIXED"));
            string s11 = StepFile("11-contact-hist");
            ProjectHistoryOutputs.AddCopy(s10, s11, "load-1", new("Contact-HO", HistoryOutputKind.Contact, ["CDIS", "CF"], RegionTypeEnum.ContactPair, "Pair-1"));

            bool blockedIntRemove = false;
            try { ProjectContacts.RemoveInteractionCopy(s11, StepFile("bad-int-rm"), "Law-1"); }
            catch (NotSupportedException) { blockedIntRemove = true; }
            bool blockedPairRemove = false;
            try { ProjectContacts.RemovePairCopy(s11, StepFile("bad-pair-rm"), "Pair-1"); }
            catch (NotSupportedException) { blockedPairRemove = true; }
            check(blockedIntRemove && blockedPairRemove,
                "M05 contact removal guards block referenced surface interactions and contact pairs");

            string s12 = StepFile("12-contact-rename");
            ProjectContacts.RenameInteractionCopy(s11, s12, "Law-1", "Law-Steel");
            string s13 = StepFile("13-pair-rename");
            ProjectContacts.RenamePairCopy(s12, s13, "Pair-1", "Pair-Main");
            var reopened13 = StaticProjectArchive.Open(s13).Model;
            check(reopened13.ContactPairs["Pair-Main"].SurfaceInteractionName == "Law-Steel" &&
                  reopened13.StepCollection.StepsList[0].HistoryOutputs["Contact-HO"].RegionName == "Pair-Main",
                "M05 contact renames repair ContactPair interaction links and ContactHistoryOutput references");

            // 4. Mechanical loads & support lifecycle (Density + Plasticity + Pressure + Gravity + Centrifugal + Active/Rename/Remove).
            string s14 = StepFile("14-density");
            ProjectMaterials.SaveElasticDensityCopy(s13, s14, "ELASTIC", 1000, 0, 2.5);
            string s15 = StepFile("15-plastic");
            ProjectMaterials.SavePlasticityCopy(s14, s15, "ELASTIC", PlasticHardening.Isotropic, [new(250, 0), new(350, 0.05)]);
            string s16 = StepFile("16-pressure");
            ProjectPressures.AddCopy(s15, s16, "load-1", "Press-1", "LOADED", -5.0);
            string s17 = StepFile("17-gravity");
            ProjectGravity.AddCopy(s16, s17, "load-1", "Grav-1", "SOLID", 0, -9.81, 0);
            string s18 = StepFile("18-centrif");
            ProjectCentrifugal.AddCopy(s17, s18, "load-1", "Cent-1", "SOLID", 0, 0, 0, 0, 0, 1, 20);
            string s19 = StepFile("19-load-toggle");
            ProjectLoads.RenameCopy(s18, s19, "load-1", "RP-Load", "RP-Load-2");
            string s20 = StepFile("20-bc-toggle");
            ProjectSupportEditing.SetActiveCopy(s19, s20, "load-1", "left", false);
            string s21 = StepFile("21-bc-restore");
            ProjectSupportEditing.SetActiveCopy(s20, s21, "load-1", "left", true);

            var finalModel = StaticProjectArchive.Open(s21).Model;
            string deck = CalculixFileWriter.GetInputText(finalModel, ConvertPyramidsToEnum.Wedges);
            check(deck.Contains("*Density", StringComparison.OrdinalIgnoreCase) &&
                  deck.Contains("*Plastic", StringComparison.OrdinalIgnoreCase) &&
                  deck.Contains("*Rigid body", StringComparison.OrdinalIgnoreCase) &&
                  deck.Contains("*Surface interaction", StringComparison.OrdinalIgnoreCase) &&
                  deck.Contains("*Contact pair", StringComparison.OrdinalIgnoreCase) &&
                  deck.Contains("*Dload", StringComparison.OrdinalIgnoreCase) &&
                  deck.Contains("GRAV", StringComparison.OrdinalIgnoreCase) &&
                  deck.Contains("CENTRIF", StringComparison.OrdinalIgnoreCase) &&
                  !deck.Contains("*Tie", StringComparison.OrdinalIgnoreCase), // Tie-1 was deactivated
                "M05 CalculiX export emits active density, plasticity, rigid body, contacts, pressures, body loads and omits deactivated tie");

            // Ensure invalid operations never touch source files.
            byte[] before = SHA256.HashData(File.ReadAllBytes(s21));
            bool rejectedZeroGravity = false;
            try { ProjectGravity.AddCopy(s21, StepFile("bad-grav"), "load-1", "Grav-Bad", "SOLID", 0, 0, 0); }
            catch (ArgumentOutOfRangeException) { rejectedZeroGravity = true; }
            check(rejectedZeroGravity && SHA256.HashData(File.ReadAllBytes(s21)).SequenceEqual(before),
                "M05 invalid authoring requests fail atomically without modifying the source project");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
