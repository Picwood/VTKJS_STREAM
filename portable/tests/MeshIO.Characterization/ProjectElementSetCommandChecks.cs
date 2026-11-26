using System.Text;
using System.Text.Json.Nodes;
using CaeGlobals;
using PrePoMax.Application;
using PrePoMax.Persistence;

internal static class ProjectElementSetCommandChecks
{
    public static void Run(Action<bool, string> check)
    {
        string root = Directory.CreateTempSubdirectory("elementset-commands-").FullName;
        try
        {
            var model = MultiPartProjectChecks.Create();
            model.Sections["section2"].RegionType = RegionTypeEnum.ElementSetName;
            model.Sections["section2"].RegionName = "SOLID2";
            string source = Path.Combine(root, "source.pma");
            StaticProjectArchive.Save(source, model, geometrySource: new ProjectGeometrySource("retained.step", [1, 2, 3]));
            var opened = StaticProjectArchive.Open(source);
            check(AnalysisArchive.Describe(source).Version == 11 && opened.ElementSetIdentities.SequenceEqual(StaticProjectArchive.Open(source).ElementSetIdentities),
                "PMA v10 persists element-set identities across reopen");
            string legacy = Path.Combine(root, "version-nine.pma");
            AnalysisArchive.Save(legacy, AnalysisArchive.Open(source) with { SurfaceIdentities = null, ElementSetIdentities = null });
            var migrated = StaticProjectArchive.Open(legacy);
            check(AnalysisArchive.Describe(legacy).Version == 9 && migrated.ElementSetIdentities.SequenceEqual(StaticProjectArchive.Open(legacy).ElementSetIdentities),
                "v9 element-set identity migration is deterministic");
            string upgraded = Path.Combine(root, "upgraded.pma");
            ProjectMaterials.SaveElasticCopy(legacy, upgraded, "ELASTIC", 1200, .2);
            var stored = StaticProjectArchive.Open(upgraded);
            check(AnalysisArchive.Describe(upgraded).Version == 11 && stored.ElementSetIdentities.SequenceEqual(migrated.ElementSetIdentities) &&
                stored.NodeSetIdentities.SequenceEqual(migrated.NodeSetIdentities) && stored.MaterialIdentities.SequenceEqual(migrated.MaterialIdentities) &&
                stored.SectionIdentities.SequenceEqual(migrated.SectionIdentities), "unrelated edits retain all identity maps through migration");
            var session = new ProjectCommandSession(root);
            session.Commit(source);
            var create = new ElementSetCreateCommand(Guid.NewGuid(), session.Revision, "USER", "2,1,2");
            var receipt = session.CreateElementSet(create);
            Guid id = receipt.ElementSetId;
            var withoutNew = JsonNode.Parse(AnalysisArchive.Open(session.ProjectPath!).ModelMetadata!)!;
            withoutNew["ElementSets"]!.AsArray().RemoveAt(withoutNew["ElementSets"]!.AsArray().Count - 1);
            check(JsonNode.DeepEquals(JsonNode.Parse(AnalysisArchive.Open(source).ModelMetadata!), withoutNew) &&
                ProjectElementSets.Read(session.ProjectPath!, "USER").Selected!.ElementIds == "1:2", "creation appends exactly the requested set and normalizes membership");
            check(session.CreateElementSet(create with { ElementIds = string.Concat("2,", "1,2") }) == receipt && session.Revision == 2,
                "value-identical element membership retries return the same receipt");

            void Refused(Action action, Type type, string message)
            {
                int revision = session.Revision;
                byte[] bytes = File.ReadAllBytes(session.ProjectPath!);
                var ids = session.ElementSets;
                var commands = session.Commands;
                bool failed = false;
                try { action(); } catch (Exception error) when (type.IsInstanceOfType(error)) { failed = true; }
                check(failed && revision == session.Revision && bytes.SequenceEqual(File.ReadAllBytes(session.ProjectPath!)) &&
                    ids.SequenceEqual(session.ElementSets) && commands.SequenceEqual(session.Commands), message);
            }
            foreach (string name in new[] { " Bad ", "Bad Name", "Bad#", "123", "left", "loaded", "solid2" })
                Refused(() => session.CreateElementSet(new(Guid.NewGuid(), session.Revision, name, "1")), typeof(ArgumentException), "invalid names and mesh-namespace collisions are atomic");
            foreach (string ids in new[] { "", "0", "999999", "2:1", "1:100001", "NaN" })
                Refused(() => session.UpdateElementSet(new(Guid.NewGuid(), session.Revision, id, ElementIds: ids)), typeof(ArgumentException), "invalid element membership is rejected");
            Refused(() => session.UpdateElementSet(new(Guid.NewGuid(), session.Revision, id)), typeof(ArgumentException), "empty element-set updates are rejected");
            Refused(() => session.CreateElementSet(create with { OperationId = Guid.NewGuid() }), typeof(ProjectCommandConflictException), "stale create cannot publish");
            Refused(() => session.CreateElementSet(create with { ElementIds = "1" }), typeof(ProjectCommandConflictException), "an operation ID cannot change its membership");
            session.UpdateElementSet(new(Guid.NewGuid(), session.Revision, id, NewName: "RENAMED"));
            session.UpdateElementSet(new(Guid.NewGuid(), session.Revision, id, ElementIds: "2"));
            check(session.ElementSets.Single(set => set.Id == id).Name == "RENAMED" && ProjectElementSets.Read(session.ProjectPath!, "RENAMED").Selected!.ElementIds == "2",
                "rename and membership updates preserve the same entity ID and omitted fields");
            var remove = new ElementSetRemoveCommand(Guid.NewGuid(), session.Revision, id);
            var removed = session.RemoveElementSet(remove);
            session.MoveHistory(false);
            check(session.RemoveElementSet(remove) == removed && session.ElementSets.Any(set => set.Id == id), "undo restores the ID and removal retry does not repeat deletion");
            session.MoveHistory(true);
            var replacement = session.CreateElementSet(new(Guid.NewGuid(), session.Revision, "RENAMED", "1"));
            check(replacement.ElementSetId != id && session.CreateElementSet(create) == receipt && session.RemoveElementSet(remove) == removed &&
                session.ElementSets.Any(set => set.Id == replacement.ElementSetId), "recreation gets a new ID and old retries leave the replacement alone");
            Refused(() => session.RemoveElementSet(new(Guid.NewGuid(), session.Revision, id)), typeof(ProjectCommandConflictException), "deleted IDs cannot target a reused name");
            Guid second = session.ElementSets.Single(set => set.Name == "SOLID2").Id;
            var before = JsonNode.Parse(AnalysisArchive.Open(session.ProjectPath!).ModelMetadata!)!;
            session.UpdateElementSet(new(Guid.NewGuid(), session.Revision, second, NewName: "SECOND"));
            before["ElementSets"]![1]!["Name"] = "SECOND";
            before["Sections"]![1]!["Values"]!["RegionName"] = "SECOND";
            check(JsonNode.DeepEquals(before, JsonNode.Parse(AnalysisArchive.Open(session.ProjectPath!).ModelMetadata!)), "dependent rename changes exactly the set and its section reference");
            Refused(() => session.RemoveElementSet(new(Guid.NewGuid(), session.Revision, second)), typeof(NotSupportedException), "referenced element sets cannot be removed");
            Guid solid = session.ElementSets.Single(set => set.Name == "SOLID").Id;
            Refused(() => session.UpdateElementSet(new(Guid.NewGuid(), session.Revision, solid, ElementIds: "2")), typeof(NotSupportedException), "element surface membership remains locked");
            session.UpdateElementSet(new(Guid.NewGuid(), session.Revision, solid, NewName: "SURFACE_ELEMENTS"));
            var related = StaticProjectArchive.Open(session.ProjectPath!);
            check(related.Model.Mesh.Surfaces["LOADED"].ElementFaces.Values.All(name => name == "SURFACE_ELEMENTS") &&
                related.Model.Sections["solid"].RegionName == "SURFACE_ELEMENTS", "rename retains surface and section references");
            Guid parts = session.ElementSets.Single(set => set.Name == "ALL_PARTS").Id;
            session.UpdateElementSet(new(Guid.NewGuid(), session.Revision, parts, NewName: "PARTS_RENAMED"));
            var partSet = StaticProjectArchive.Open(session.ProjectPath!).Model.Mesh.ElementSets["PARTS_RENAMED"];
            check(partSet.CreatedFromParts && partSet.Labels.SequenceEqual([1, 17]) && ProjectElementSets.Read(session.ProjectPath!).Sets.Single(set => set.Name == "PARTS_RENAMED").Elements == 2,
                "rename preserves sparse part binding and resolved element membership");
            session.CreateElementSet(new(Guid.NewGuid(), session.Revision, "LONG", string.Join(',', Enumerable.Repeat("1", 100000))));
            check(ProjectElementSets.Read(session.ProjectPath!, "LONG").Selected!.ElementIds == "1", "typed requests retain the existing 100000-ID selection budget");
            session.MoveHistory(false);
            session.UpdateElementSet(new(Guid.NewGuid(), session.Revision, parts, NewName: "BRANCH"));
            check(!session.CanRedo && session.ElementSets.Single(set => set.Id == parts).Name == "BRANCH", "branching preserves IDs while discarding redo");
            var valid = AnalysisArchive.Open(source);
            foreach (Action<JsonNode> change in new Action<JsonNode>[] {
                json => json["Version"] = 99,
                json => json["ElementSets"]![0]!["Id"] = Guid.Empty.ToString(),
                json => json["ElementSets"]![1]!["Id"] = json["ElementSets"]![0]!["Id"]!.DeepClone(),
                json => json["ElementSets"]![0]!["Name"] = "MISSING",
                json => json["ElementSets"]!.AsArray().RemoveAt(0),
                json => json["Unknown"] = true })
            {
                var json = JsonNode.Parse(valid.ElementSetIdentities!)!;
                change(json);
                string bad = Path.Combine(root, Guid.NewGuid() + ".pma");
                AnalysisArchive.Save(bad, valid with { ElementSetIdentities = Encoding.UTF8.GetBytes(json.ToJsonString()) });
                Refused(() => session.Commit(bad), typeof(InvalidDataException), "invalid checksummed identity payload cannot replace the project");
                bool rejected = false;
                try { StaticProjectArchive.OpenModelForScene(bad); } catch (InvalidDataException) { rejected = true; }
                check(rejected, "scene reader validates element-set identity bindings");
            }
            model.CalculixUserKeywords = new CaeGlobals.OrderedDictionary<int[], FileInOut.Output.Calculix.CalculixUserKeyword>("user keywords");
            model.CalculixUserKeywords.Add([0], new FileInOut.Output.Calculix.CalculixUserKeyword("*Preprint, echo=NO"));
            string opaque = Path.Combine(root, "opaque.pma");
            StaticProjectArchive.Save(opaque, model); session.Commit(opaque);
            Refused(() => session.CreateElementSet(new(Guid.NewGuid(), session.Revision, "OPAQUE", "1")), typeof(NotSupportedException), "opaque solver text prevents unsafe region edits");
            check(!Directory.EnumerateFiles(root, ".edit-*.pma").Any(), "element-set staging files are cleaned");
        }
        finally { Directory.Delete(root, true); }
    }
}
