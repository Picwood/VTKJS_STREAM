using System.Text;
using System.Text.Json.Nodes;
using CaeGlobals;
using CaeMesh;
using CaeModel;
using PrePoMax.Application;
using PrePoMax.Persistence;

internal static class ProjectSurfaceCommandChecks
{
    public static void Run(Action<bool, string> check)
    {
        string root = Directory.CreateTempSubdirectory("surface-commands-").FullName;
        try
        {
            var model = new StaticModelWorkflow(2).Model;
            var fixedSurface = new FeSurface("FIXED", "LEFT") { NodeSetName = "LEFT" };
            fixedSurface.AddElementFace(FeFaceName.S6, "SOLID");
            model.Mesh.Surfaces.Add("FIXED", fixedSurface);
            model.Constraints.Add("tie", new Tie("tie", .01, false, "LOADED", RegionTypeEnum.SurfaceName,
                "FIXED", RegionTypeEnum.SurfaceName, false) { Active = false });
            var law = new SurfaceInteraction("law"); law.AddProperty(new Friction(.2, 5000)); model.SurfaceInteractions.Add("law", law);
            model.ContactPairs.Add("contact", new ContactPair("contact", "law", ContactPairMethod.NodeToSurface, false, false, 0,
                "LOADED", RegionTypeEnum.SurfaceName, "FIXED", RegionTypeEnum.SurfaceName));
            foreach (var step in model.StepCollection.StepsList)
                step.AddLoad(new DLoad("pressure", "LOADED", RegionTypeEnum.SurfaceName, 2, false, false, 0));
            string source = Path.Combine(root, "source.pma");
            StaticProjectArchive.Save(source, model, geometrySource: new ProjectGeometrySource("retained.step", [1, 2, 3]));
            var opened = StaticProjectArchive.Open(source);
            check(AnalysisArchive.Describe(source).Version == 11 && opened.SurfaceIdentities.SequenceEqual(StaticProjectArchive.Open(source).SurfaceIdentities),
                "PMA v11 persists surface identities");
            string legacy = Path.Combine(root, "v10.pma");
            AnalysisArchive.Save(legacy, AnalysisArchive.Open(source) with { SurfaceIdentities = null });
            var migrated = StaticProjectArchive.Open(legacy);
            check(AnalysisArchive.Describe(legacy).Version == 10 && migrated.SurfaceIdentities.SequenceEqual(StaticProjectArchive.Open(legacy).SurfaceIdentities),
                "surface migration from v10 is deterministic");
            string upgraded = Path.Combine(root, "upgraded.pma");
            StaticProjectArchive.Save(upgraded, migrated);
            check(AnalysisArchive.Describe(upgraded).Version == 11 && migrated.SurfaceIdentities.SequenceEqual(StaticProjectArchive.Open(upgraded).SurfaceIdentities),
                "resave persists migrated surface IDs");
            foreach (string reserved in new[] { "__surface_1_S1", "__surface_nodes_1" })
            {
                string target = Path.Combine(root, reserved + ".pma");
                ProjectSurfaces.AddCopy(source, target, reserved, [new(1, "S1")]);
                var mesh = StaticProjectArchive.Open(target).Model.Mesh;
                var names = mesh.GetAllMeshEntityNames();
                check(names.Distinct(StringComparer.OrdinalIgnoreCase).Count() == names.Length,
                    "generated backing names cannot collide with the surface being created");
            }
            var session = new ProjectCommandSession(root); session.Commit(source);
            var create = new SurfaceCreateCommand(Guid.NewGuid(), session.Revision, "USER", "10,11,10");
            var receipt = session.CreateSurface(create); Guid id = receipt.SurfaceId;
            var selected = ProjectSurfaces.Read(session.ProjectPath!, "USER");
            check(selected.Selected!.Faces!.Length == 2 && Math.Abs(selected.Surfaces.Single(s => s.Name == "USER").Area - 2) < 1e-12 &&
                session.CreateSurface(create with { FaceIds = string.Concat("10,", "11,10") }) == receipt && session.Revision == 2,
                "face creation deduplicates geometry and value-identical retries do not edit again");
            void Refused(Action action, Type type, string message)
            {
                int revision = session.Revision; byte[] bytes = File.ReadAllBytes(session.ProjectPath!);
                var commands = session.Commands; var identities = session.Surfaces;
                bool failed = false;
                try { action(); } catch (Exception error) when (type.IsInstanceOfType(error)) { failed = true; }
                check(failed && revision == session.Revision && bytes.SequenceEqual(File.ReadAllBytes(session.ProjectPath!)) &&
                    commands.SequenceEqual(session.Commands) && identities.SequenceEqual(session.Surfaces), message);
            }
            foreach (string name in new[] { " Bad ", "Bad Name", "Bad#", "123", "left", "loaded", "solid" })
                Refused(() => session.CreateSurface(new(Guid.NewGuid(), session.Revision, name, "10")), typeof(ArgumentException), "invalid and colliding surface names cannot publish");
            foreach (string faces in new[] { "", "0", "9999990", "19", "1:100001", "NaN" })
                Refused(() => session.UpdateSurface(new(Guid.NewGuid(), session.Revision, id, FaceIds: faces)), typeof(ArgumentException), "invalid face selections cannot publish");
            Refused(() => session.UpdateSurface(new(Guid.NewGuid(), session.Revision, id)), typeof(ArgumentException), "empty surface update refused");
            Refused(() => session.CreateSurface(create with { OperationId = Guid.NewGuid() }), typeof(ProjectCommandConflictException), "stale create refused");
            Refused(() => session.CreateSurface(create with { FaceIds = "10" }), typeof(ProjectCommandConflictException), "operation IDs cannot change face membership");
            var before = StaticProjectArchive.Open(session.ProjectPath!);
            string backing = before.Model.Mesh.Surfaces["USER"].NodeSetName;
            int nodeCount = before.Model.Mesh.NodeSets.Count, elementCount = before.Model.Mesh.ElementSets.Count;
            session.UpdateSurface(new(Guid.NewGuid(), session.Revision, id, NewName: "RENAMED"));
            var after = StaticProjectArchive.Open(session.ProjectPath!);
            check(session.Surfaces.Single(s => s.Id == id).Name == "RENAMED" && after.Model.Mesh.Surfaces["RENAMED"].NodeSetName == backing &&
                after.Model.Mesh.NodeSets.Count == nodeCount && after.Model.Mesh.ElementSets.Count == elementCount,
                "name-only surface edits preserve ID and backing regions");
            session.UpdateSurface(new(Guid.NewGuid(), session.Revision, id, FaceIds: "12"));
            check(ProjectSurfaces.Read(session.ProjectPath!, "RENAMED").Selected!.Faces!.Single() ==
                ProjectMeshNodeSelection.ElementFaces(model.Mesh, [12]).Single(), "membership update changes faces without changing identity");
            var remove = new SurfaceRemoveCommand(Guid.NewGuid(), session.Revision, id);
            var removed = session.RemoveSurface(remove); session.MoveHistory(false);
            check(session.RemoveSurface(remove) == removed && session.Surfaces.Any(s => s.Id == id), "undo restores identity and removal retry does not repeat");
            session.MoveHistory(true);
            var recreated = session.CreateSurface(new(Guid.NewGuid(), session.Revision, "RENAMED", "13"));
            check(recreated.SurfaceId != id && session.CreateSurface(create) == receipt && session.RemoveSurface(remove) == removed &&
                session.Surfaces.Any(s => s.Id == recreated.SurfaceId), "reused names get new IDs and old retries leave them alone");
            Refused(() => session.RemoveSurface(new(Guid.NewGuid(), session.Revision, id)), typeof(ProjectCommandConflictException), "deleted surface IDs cannot target a replacement");
            Guid loaded = session.Surfaces.Single(s => s.Name == "LOADED").Id;
            Refused(() => session.RemoveSurface(new(Guid.NewGuid(), session.Revision, loaded)), typeof(NotSupportedException), "loaded/contact/tied surfaces cannot be removed");
            session.UpdateSurface(new(Guid.NewGuid(), session.Revision, loaded, NewName: "LOADED_RENAMED", FaceIds: "14"));
            after = StaticProjectArchive.Open(session.ProjectPath!);
            check(after.Model.StepCollection.StepsList.All(step => step.Loads["force"].RegionName == "LOADED_RENAMED" &&
                step.Loads["pressure"].RegionName == "LOADED_RENAMED") &&
                after.Model.ContactPairs["contact"].MasterRegionName == "LOADED_RENAMED" &&
                ((Tie)after.Model.Constraints["tie"]).MasterRegionName == "LOADED_RENAMED",
                "surface edits retain traction, pressure, contact and inactive tie references across steps");
            check(after.GeometrySource!.Data.SequenceEqual(new byte[] { 1, 2, 3 }) && opened.ElementSetIdentities.All(old => after.ElementSetIdentities.Contains(old)) &&
                after.MaterialIdentities.SequenceEqual(opened.MaterialIdentities) && after.SectionIdentities.SequenceEqual(opened.SectionIdentities),
                "surface commands retain geometry and unrelated entity identities");
            var valid = AnalysisArchive.Open(source);
            foreach (Action<JsonNode> change in new Action<JsonNode>[] {
                json => json["Version"] = 99,
                json => json["Surfaces"]![0]!["Id"] = Guid.Empty.ToString(),
                json => json["Surfaces"]![1]!["Id"] = json["Surfaces"]![0]!["Id"]!.DeepClone(),
                json => json["Surfaces"]![0]!["Name"] = "MISSING",
                json => json["Surfaces"]!.AsArray().RemoveAt(0),
                json => json["Extra"] = true })
            {
                var json = JsonNode.Parse(valid.SurfaceIdentities!)!; change(json);
                string invalid = Path.Combine(root, Guid.NewGuid() + ".pma");
                AnalysisArchive.Save(invalid, valid with { SurfaceIdentities = Encoding.UTF8.GetBytes(json.ToJsonString()) });
                bool openRefused = false, sceneRefused = false;
                try { StaticProjectArchive.Open(invalid); } catch (InvalidDataException) { openRefused = true; }
                try { StaticProjectArchive.OpenModelForScene(invalid); } catch (InvalidDataException) { sceneRefused = true; }
                check(openRefused && sceneRefused, "editable and streaming readers reject malformed surface identities");
            }
            bool orphanRefused = false;
            try { AnalysisArchive.Save(Path.Combine(root, "orphan.pma"), valid with { ElementSetIdentities = null }); }
            catch (InvalidDataException) { orphanRefused = true; }
            check(orphanRefused, "surface identities require preceding identity maps");
        }
        finally { Directory.Delete(root, true); }
    }
}
