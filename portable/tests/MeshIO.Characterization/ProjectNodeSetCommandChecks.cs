using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using PrePoMax.Application;
using PrePoMax.Persistence;

internal static class ProjectNodeSetCommandChecks
{
    public static void Run(Action<bool, string> check)
    {
        string root = Directory.CreateTempSubdirectory("nodeset-commands-").FullName;
        try
        {
            var model = new StaticModelWorkflow(1).Model;
            string source = Path.Combine(root, "source.pma");
            StaticProjectArchive.Save(source, model, File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "fixtures/archive-cube.frd")),
                geometrySource: new ProjectGeometrySource("retained.step", [1, 2, 3]));
            var opened = StaticProjectArchive.Open(source);
            Guid leftId = opened.NodeSetIdentities.Single(item => item.Name == "LEFT").Id;
            check(leftId != Guid.Empty && opened.NodeSetIdentities.SequenceEqual(StaticProjectArchive.Open(source).NodeSetIdentities),
                "PMA v9 persists node-set IDs across reopen");
            string legacy = Path.Combine(root, "version-eight.pma");
            AnalysisArchive.Save(legacy, AnalysisArchive.Open(source) with { NodeSetIdentities = null, SurfaceIdentities = null, ElementSetIdentities = null });
            var migrated = StaticProjectArchive.Open(legacy);
            check(AnalysisArchive.Describe(legacy).Version == 8 && migrated.NodeSetIdentities.SequenceEqual(StaticProjectArchive.Open(legacy).NodeSetIdentities),
                "v8 node-set IDs migrate deterministically without changing existing material/section IDs");
            string upgraded = Path.Combine(root, "upgraded.pma");
            ProjectMaterials.SaveElasticCopy(legacy, upgraded, "ELASTIC", 2000, 0);
            check(AnalysisArchive.Describe(upgraded).Version == 11 && migrated.NodeSetIdentities.SequenceEqual(StaticProjectArchive.Open(upgraded).NodeSetIdentities) &&
                migrated.SectionIdentities.SequenceEqual(StaticProjectArchive.Open(upgraded).SectionIdentities), "unrelated edits persist migrated node IDs and existing section IDs");
            var session = new ProjectCommandSession(root);
            session.Commit(source);
            var create = new NodeSetCreateCommand(Guid.NewGuid(), session.Revision, "PICKED", "3,1,3");
            var receipt = session.CreateNodeSet(create);
            Guid id = receipt.NodeSetId;
            check(ProjectNodeSets.List(session.ProjectPath!).Single(set => set.Name == "PICKED").Nodes.SequenceEqual([1, 3]) &&
                id != Guid.Empty && session.NodeSets.Single(set => set.Id == id).Name == "PICKED", "node-set creation normalizes duplicate IDs and allocates one entity");
            check(session.CreateNodeSet(create with { NodeIds = string.Concat("3,", "1,3") }) == receipt && session.Revision == 2 &&
                receipt.SourceSha256 == Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(source))), "separately constructed value-identical membership retries return the same receipt");
            check(StaticProjectArchive.Open(session.ProjectPath!).Frd == null && opened.MaterialIdentities.SequenceEqual(session.Materials) &&
                opened.SectionIdentities.SequenceEqual(session.Sections), "node-set edits invalidate results and preserve other entity IDs");

            void Refused(Action action, Type type, string message)
            {
                int revision = session.Revision;
                byte[] bytes = File.ReadAllBytes(session.ProjectPath!);
                var ids = session.NodeSets;
                var commands = session.Commands;
                bool failed = false;
                try { action(); } catch (Exception error) when (type.IsInstanceOfType(error)) { failed = true; }
                check(failed && revision == session.Revision && bytes.SequenceEqual(File.ReadAllBytes(session.ProjectPath!)) &&
                    ids.SequenceEqual(session.NodeSets) && commands.SequenceEqual(session.Commands), message);
            }
            foreach (string name in new[] { " Bad ", "Bad Name", "Bad#", "123", "left", "SOLID", "LOADED" })
                Refused(() => session.CreateNodeSet(new(Guid.NewGuid(), session.Revision, name, "1")), typeof(ArgumentException), "invalid names and mesh-namespace collisions are atomic");
            foreach (string nodes in new[] { "", "99999", "0", "3:1", "1:100001", "-1", "NaN" })
                Refused(() => session.UpdateNodeSet(new(Guid.NewGuid(), session.Revision, id, NodeIds: nodes)), typeof(ArgumentException), "invalid or oversized membership is rejected before publication");
            Refused(() => session.UpdateNodeSet(new(Guid.NewGuid(), session.Revision, id)), typeof(ArgumentException), "empty node-set patches are refused");
            Refused(() => session.CreateNodeSet(create with { OperationId = Guid.NewGuid() }), typeof(ProjectCommandConflictException), "stale creates cannot publish");
            Refused(() => session.CreateNodeSet(create with { NodeIds = "1" }), typeof(ProjectCommandConflictException), "operation IDs cannot change membership");
            var renamed = session.UpdateNodeSet(new(Guid.NewGuid(), session.Revision, id, NewName: "RENAMED"));
            check(session.NodeSets.Single(set => set.Id == id).Name == "RENAMED" &&
                ProjectNodeSets.List(session.ProjectPath!).Single(set => set.Name == "RENAMED").Nodes.SequenceEqual([1, 3]), "rename preserves ID and omitted membership");
            session.UpdateNodeSet(new(Guid.NewGuid(), session.Revision, id, NodeIds: "2:4:2"));
            check(ProjectNodeSets.List(session.ProjectPath!).Single(set => set.Name == "RENAMED").Nodes.SequenceEqual([2, 4]), "membership patch preserves the display name and entity ID");
            var remove = new NodeSetRemoveCommand(Guid.NewGuid(), session.Revision, id);
            var removed = session.RemoveNodeSet(remove);
            session.MoveHistory(false);
            check(session.NodeSets.Any(set => set.Id == id) && session.RemoveNodeSet(remove) == removed && session.NodeSets.Any(set => set.Id == id),
                "undo restores the old entity and remove retry does not delete it again");
            session.MoveHistory(true);
            var replacement = session.CreateNodeSet(new(Guid.NewGuid(), session.Revision, "RENAMED", "1,8"));
            check(replacement.NodeSetId != id && session.CreateNodeSet(create) == receipt && session.RemoveNodeSet(remove) == removed &&
                session.NodeSets.Any(set => set.Id == replacement.NodeSetId), "recreation has a new ID and old retries cannot change it");
            Refused(() => session.RemoveNodeSet(new(Guid.NewGuid(), session.Revision, id)), typeof(ProjectCommandConflictException), "deleted IDs cannot remove a recreated name");
            var beforeRename = AnalysisArchive.Open(session.ProjectPath!);
            session.UpdateNodeSet(new(Guid.NewGuid(), session.Revision, leftId, NewName: "ANCHOR"));
            var expected = JsonNode.Parse(beforeRename.ModelMetadata!)!;
            expected["NodeSets"]![0]!["Name"] = "ANCHOR";
            expected["Steps"]![0]!["Boundaries"]![0]!["Values"]!["RegionName"] = "ANCHOR";
            check(JsonNode.DeepEquals(expected, JsonNode.Parse(AnalysisArchive.Open(session.ProjectPath!).ModelMetadata!)),
                "dependent rename changes exactly the named set and its boundary reference across all metadata");
            session.UpdateNodeSet(new(Guid.NewGuid(), session.Revision, leftId, NodeIds: "1,4"));
            check(ProjectNodeSets.List(session.ProjectPath!).Single(set => set.Name == "ANCHOR").Nodes.SequenceEqual([1, 4]),
                "membership updates keep boundary references attached to the same named entity");
            Refused(() => session.RemoveNodeSet(new(Guid.NewGuid(), session.Revision, leftId)), typeof(NotSupportedException), "referenced node sets cannot be removed");
            Guid rightId = session.NodeSets.Single(set => set.Name == "RIGHT").Id;
            Refused(() => session.UpdateNodeSet(new(Guid.NewGuid(), session.Revision, rightId, NodeIds: "2")), typeof(NotSupportedException), "derived surface membership is locked");
            session.UpdateNodeSet(new(Guid.NewGuid(), session.Revision, rightId, NewName: "SURFACE_NODES"));
            var related = StaticProjectArchive.Open(session.ProjectPath!);
            check(related.Model.Mesh.Surfaces["LOADED"].CreatedFromNodeSetName == "SURFACE_NODES" &&
                related.Model.StepCollection.StepsList[0].HistoryOutputs["right-history"].RegionName == "SURFACE_NODES",
                "rename updates surface and history references without changing surface membership");
            var large = session.CreateNodeSet(new(Guid.NewGuid(), session.Revision, "LONG_EXPRESSION", string.Join(',', Enumerable.Repeat("1", 100000))));
            check(ProjectNodeSets.List(session.ProjectPath!).Single(set => set.Name == "LONG_EXPRESSION").Nodes.SequenceEqual([1]),
                "typed requests support the existing 100000-ID budget beyond the shorter desktop text-field limit");
            session.MoveHistory(false);
            session.UpdateNodeSet(new(Guid.NewGuid(), session.Revision, leftId, NewName: "BRANCH"));
            check(!session.CanRedo && session.NodeSets.Single(set => set.Id == leftId).Name == "BRANCH" && session.UpdateNodeSet(renamed.Command) == renamed,
                "branching discards redo and keeps prior receipts and surviving entity identities");

            var valid = AnalysisArchive.Open(source);
            foreach (Action<JsonNode> change in new Action<JsonNode>[] {
                json => json["Version"] = 99,
                json => json["NodeSets"]![0]!["Id"] = Guid.Empty.ToString(),
                json => json["NodeSets"]![1]!["Id"] = json["NodeSets"]![0]!["Id"]!.DeepClone(),
                json => json["NodeSets"]![0]!["Name"] = "MISSING",
                json => json["NodeSets"]!.AsArray().RemoveAt(0),
                json => json["Unknown"] = true })
            {
                var json = JsonNode.Parse(valid.NodeSetIdentities!)!;
                change(json);
                string bad = Path.Combine(root, Guid.NewGuid() + ".pma");
                AnalysisArchive.Save(bad, valid with { NodeSetIdentities = Encoding.UTF8.GetBytes(json.ToJsonString()) });
                Refused(() => session.Commit(bad), typeof(InvalidDataException), "invalid but checksummed node-set identities cannot replace the current project");
                bool rejected = false;
                try { StaticProjectArchive.OpenModelForScene(bad); } catch (InvalidDataException) { rejected = true; }
                check(rejected, "scene reader validates node-set identity bindings too");
            }
            model.CalculixUserKeywords = new CaeGlobals.OrderedDictionary<int[], FileInOut.Output.Calculix.CalculixUserKeyword>("user keywords");
            model.CalculixUserKeywords.Add([0], new FileInOut.Output.Calculix.CalculixUserKeyword("*Preprint, echo=NO"));
            string opaque = Path.Combine(root, "opaque.pma");
            StaticProjectArchive.Save(opaque, model);
            session.Commit(opaque);
            Refused(() => session.CreateNodeSet(new(Guid.NewGuid(), session.Revision, "OPAQUE", "1")), typeof(NotSupportedException),
                "opaque solver text prevents region edits before publication");
            check(!Directory.EnumerateFiles(root, ".edit-*.pma").Any(), "node-set failure paths clean their staging files");
        }
        finally { Directory.Delete(root, true); }
    }
}
