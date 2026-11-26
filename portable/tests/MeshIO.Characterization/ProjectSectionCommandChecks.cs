using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using CaeGlobals;
using CaeModel;
using PrePoMax.Application;
using PrePoMax.Persistence;

/// <summary>Persistent section identity and the typed section commands of the shared command session.</summary>
internal static class ProjectSectionCommandChecks
{
    public static void Run(Action<bool, string> check)
    {
        string root = Directory.CreateTempSubdirectory("section-commands-").FullName;
        try
        {
            var model = new StaticModelWorkflow(1).Model;
            var other = new Material("OTHER");
            other.AddProperty(new Elastic([[500, .1, 0]]));
            model.Materials.Add(other.Name, other);
            string source = Path.Combine(root, "source.pma");
            string frd = Path.Combine(AppContext.BaseDirectory, "fixtures/archive-cube.frd");
            StaticProjectArchive.Save(source, model, File.ReadAllBytes(frd), geometrySource: new ProjectGeometrySource("retained.step", [1, 2, 3]));
            JsonNode Metadata(string path) => JsonNode.Parse(AnalysisArchive.Open(path).ModelMetadata!)!;

            // Persistence and migration.
            var opened = StaticProjectArchive.Open(source);
            Guid id = opened.SectionIdentities.Single().Id;
            check(id != Guid.Empty && opened.SectionIdentities.Single().Name == "solid" && AnalysisArchive.Describe(source).Version == 11 &&
                opened.SectionIdentities.SequenceEqual(StaticProjectArchive.Open(source).SectionIdentities) &&
                opened.MaterialIdentities.All(item => item.Id != id), "section IDs persist across PMA reopen in archive v8");
            string versionSeven = Path.Combine(root, "v7.pma");
            AnalysisArchive.Save(versionSeven, AnalysisArchive.Open(source) with { SectionIdentities = null, NodeSetIdentities = null, SurfaceIdentities = null, ElementSetIdentities = null });
            var migrated = StaticProjectArchive.Open(versionSeven);
            check(AnalysisArchive.Describe(versionSeven).Version == 7 && migrated.SectionIdentities.SequenceEqual(StaticProjectArchive.Open(versionSeven).SectionIdentities) &&
                migrated.MaterialIdentities.SequenceEqual(opened.MaterialIdentities),
                "v7 archives remain readable with deterministic section IDs and unchanged material IDs");
            string upgraded = Path.Combine(root, "upgraded.pma");
            ProjectNodeSets.AddCopy(versionSeven, upgraded, "UPGRADE", [1, 2]);
            check(AnalysisArchive.Describe(upgraded).Version == 11 && migrated.SectionIdentities.SequenceEqual(StaticProjectArchive.Open(upgraded).SectionIdentities),
                "first edit of a v7 archive stores the same section IDs in v8");
            string legacy = Path.Combine(root, "legacy.pma");
            AnalysisArchive.Save(legacy, AnalysisArchive.Open(source) with { MaterialIdentities = null, SectionIdentities = null, NodeSetIdentities = null, SurfaceIdentities = null, ElementSetIdentities = null });
            var legacyProject = StaticProjectArchive.Open(legacy);
            check(legacyProject.SectionIdentities.Select(item => item.Id).Intersect(legacyProject.MaterialIdentities.Select(item => item.Id)).Count() == 0,
                "legacy section and material IDs derive from distinct seeds");
            bool orphan = false;
            try { AnalysisArchive.Save(Path.Combine(root, "orphan.pma"), AnalysisArchive.Open(source) with { MaterialIdentities = null }); }
            catch (InvalidDataException) { orphan = true; }
            check(orphan, "section identities cannot be stored without material identities");

            var session = new ProjectCommandSession(root);
            session.Commit(source);
            Guid elastic = session.Materials.Single(item => item.Name == "ELASTIC").Id;
            Guid otherId = session.Materials.Single(item => item.Name == "OTHER").Id;

            void Refused(Action action, Type type, string message)
            {
                int revision = session.Revision;
                string current = session.ProjectPath!;
                byte[] bytes = File.ReadAllBytes(current);
                object[] commands = session.Commands;
                var ids = session.Sections;
                bool rejected = false;
                try { action(); }
                catch (Exception error) when (type.IsInstanceOfType(error)) { rejected = true; }
                check(rejected && session.Revision == revision && current == session.ProjectPath && bytes.SequenceEqual(File.ReadAllBytes(current)) &&
                    commands.SequenceEqual(session.Commands) && ids.SequenceEqual(session.Sections), message);
            }

            // Rename.
            var rename = new SectionRenameCommand(Guid.NewGuid(), session.Revision, id, "core");
            var renamed = session.RenameSection(rename);
            var expected = Metadata(source);
            expected["Sections"]![0]!["Values"]!["Name"] = "core";
            var afterRename = StaticProjectArchive.Open(session.ProjectPath!);
            check(JsonNode.DeepEquals(expected, Metadata(session.ProjectPath!)) && afterRename.SectionIdentities.Single().Id == id &&
                afterRename.SectionIdentities.Single().Name == "core" && afterRename.Frd == null &&
                afterRename.MaterialIdentities.SequenceEqual(opened.MaterialIdentities) && afterRename.GeometrySource!.Data.SequenceEqual(new byte[] { 1, 2, 3 }),
                "rename changes exactly the section name, keeps its ID and material IDs, retains geometry and invalidates results");
            check(renamed.Kind == "section.rename/1" && renamed.SectionId == id && renamed.PreviousName == "solid" &&
                renamed.SourceRevision == 1 && renamed.CommittedRevision == 2 &&
                renamed.SourceSha256 == Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(source))) &&
                renamed.ResultSha256 == Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(session.ProjectPath!))) &&
                session.RenameSection(rename) == renamed && session.Revision == 2, "rename receipt binds source, result and entity; retry is idempotent");
            session.MoveHistory(false);
            check(session.Sections.Single() == new ProjectSectionIdentity(id, "solid") && ProjectResults.List(session.ProjectPath!).Length > 0 &&
                session.RenameSection(rename) == renamed && session.Sections.Single().Name == "solid", "undo restores name and results; a retry does not redo the rename");
            session.MoveHistory(true);
            session.RenameSection(new(Guid.NewGuid(), session.Revision, id, "CORE"));
            check(session.Sections.Single() == new ProjectSectionIdentity(id, "CORE"), "case-only rename retains the ID");
            foreach (string name in new[] { "CORE", "", " padded ", "bad\nname", new string('x', 129) })
                Refused(() => session.RenameSection(new(Guid.NewGuid(), session.Revision, id, name)), typeof(ArgumentException), "no-op or malformed section rename is atomic");
            Refused(() => session.RenameSection(rename with { NewName = "changed" }), typeof(ProjectCommandConflictException), "rename operation ID cannot identify a different request");
            Refused(() => session.RenameSection(new(Guid.NewGuid(), 1, id, "stale")), typeof(ProjectCommandConflictException), "new rename at an old revision is rejected");
            Refused(() => session.RenameSection(new(Guid.NewGuid(), session.Revision, Guid.NewGuid(), "ghost")), typeof(ProjectCommandConflictException), "unknown section ID is rejected");
            Refused(() => session.RenameSection(new(Guid.NewGuid(), session.Revision, Guid.Empty, "ghost")), typeof(ArgumentException), "empty section ID is rejected");

            // Assignment by section ID survives the rename.
            var assigned = session.Assign(new(Guid.NewGuid(), session.Revision, null, otherId, id));
            check(assigned.SectionId == id && assigned.MaterialId == otherId &&
                ProjectMaterials.ListSolidSections(session.ProjectPath!).Single() is { Section: "CORE", Material: "OTHER" },
                "material assignment addresses a renamed section by ID");
            Refused(() => session.Assign(new(Guid.NewGuid(), session.Revision, "solid", elastic, id)), typeof(ProjectCommandConflictException),
                "a stale section name cannot accompany its ID");
            Refused(() => session.Assign(new(Guid.NewGuid(), session.Revision, null, elastic)), typeof(ArgumentException), "assignment requires a section ID or name");
            var byName = session.Assign(new(Guid.NewGuid(), session.Revision, "core", elastic));
            check(byName.SectionId == id, "name-addressed assignment remains accepted and reports the section ID");

            // Create.
            string beforeCreate = session.ProjectPath!;
            var create = new SectionCreateCommand(Guid.NewGuid(), session.Revision, "override", otherId, RegionTypeEnum.ElementSetName, "SOLID");
            var created = session.CreateSection(create);
            var reduced = Metadata(session.ProjectPath!);
            var addedNode = reduced["Sections"]![1]!.DeepClone();
            reduced["Sections"]!.AsArray().RemoveAt(1);
            check(JsonNode.DeepEquals(Metadata(beforeCreate), reduced) && addedNode["Values"]!["Name"]!.GetValue<string>() == "override" &&
                addedNode["Values"]!["MaterialName"]!.GetValue<string>() == "OTHER",
                "creation appends exactly one section across the full metadata document");
            Guid newId = created.SectionId;
            check(created.Kind == "section.solid.create/1" && created.MaterialId == otherId && newId != id && newId != Guid.Empty &&
                session.Sections.Select(item => item.Id).SequenceEqual(new[] { id, newId }) && session.CreateSection(create) == created,
                "creation allocates a new ID, keeps existing IDs and is idempotent");
            var coverage = ProjectSections.Read(session.ProjectPath!);
            check(coverage.Sections.Single(item => item.Name == "override").EffectiveElements == 1 && coverage.Coverage.OverlappingElements == 1,
                "created section participates in production coverage analysis");
            Refused(() => session.CreateSection(new(Guid.NewGuid(), session.Revision, "Override", otherId, RegionTypeEnum.ElementSetName, "SOLID")), typeof(ArgumentException), "creation rejects a case-insensitive name collision");
            Refused(() => session.CreateSection(new(Guid.NewGuid(), session.Revision, "another", Guid.NewGuid(), RegionTypeEnum.ElementSetName, "SOLID")), typeof(ProjectCommandConflictException), "creation rejects an unknown material ID");
            Refused(() => session.CreateSection(new(Guid.NewGuid(), session.Revision, "another", otherId, RegionTypeEnum.ElementSetName, "MISSING")), typeof(ArgumentException), "creation rejects an unknown region");
            Refused(() => session.CreateSection(new(Guid.NewGuid(), session.Revision, "another", otherId, RegionTypeEnum.NodeSetName, "SOLID")), typeof(ArgumentException), "creation rejects a non-element region type");
            Refused(() => session.RemoveSection(new(create.OperationId, create.ExpectedRevision, newId)), typeof(ProjectCommandConflictException), "operation IDs are shared across command kinds");

            // Activation.
            string beforeActive = session.ProjectPath!;
            var deactivate = new SectionActiveCommand(Guid.NewGuid(), session.Revision, newId, false);
            var deactivated = session.SetSectionActive(deactivate);
            var activeBefore = Metadata(beforeActive); var activeAfter = Metadata(session.ProjectPath!);
            activeBefore["Sections"]!.AsArray().RemoveAt(1); activeAfter["Sections"]!.AsArray().RemoveAt(1);
            check(JsonNode.DeepEquals(activeBefore, activeAfter) && !StaticProjectArchive.Open(session.ProjectPath!).Model.Sections["override"].Active &&
                deactivated.Kind == "section.set-active/1" && deactivated.SectionId == newId && session.SetSectionActive(deactivate) == deactivated,
                "deactivation changes only the addressed section and is idempotent");
            Refused(() => session.SetSectionActive(new(Guid.NewGuid(), session.Revision, newId, false)), typeof(ArgumentException), "a no-op activation change publishes nothing");
            session.SetSectionActive(new(Guid.NewGuid(), session.Revision, newId, true));
            check(JsonNode.DeepEquals(Metadata(beforeActive), Metadata(session.ProjectPath!)), "reactivation restores the exact previous metadata");

            // Remove, undo, recreate.
            string beforeRemove = session.ProjectPath!;
            var remove = new SectionRemoveCommand(Guid.NewGuid(), session.Revision, newId);
            var removed = session.RemoveSection(remove);
            var expectedRemoval = Metadata(beforeRemove);
            expectedRemoval["Sections"]!.AsArray().RemoveAt(1);
            check(JsonNode.DeepEquals(expectedRemoval, Metadata(session.ProjectPath!)) && session.Sections.Single().Id == id &&
                session.Materials.Length == 2, "removal deletes exactly the addressed section and leaves materials and regions");
            check(removed.Kind == "section.remove/1" && removed.SectionId == newId && removed.SectionName == "override" && session.RemoveSection(remove) == removed,
                "removal receipt survives deletion of its entity");
            session.MoveHistory(false);
            check(session.Sections.Any(item => item.Id == newId) && session.RemoveSection(remove) == removed && session.Sections.Any(item => item.Id == newId),
                "undo restores the removed ID and a removal retry does not delete it again");
            session.MoveHistory(true);
            var replacement = session.CreateSection(new(Guid.NewGuid(), session.Revision, "override", elastic, RegionTypeEnum.ElementSetName, "SOLID"));
            check(replacement.SectionId != newId && session.CreateSection(create) == created && session.Sections.Any(item => item.Id == replacement.SectionId),
                "recreating a name allocates a different ID and old retries leave it alone");
            Refused(() => session.RemoveSection(new(Guid.NewGuid(), session.Revision, newId)), typeof(ProjectCommandConflictException), "a deleted ID cannot remove its same-named replacement");

            // Other edit paths keep section IDs.
            var ids = session.Sections;
            string attached = Path.Combine(root, "attached.pma");
            ProjectExternalResults.AttachCopy(session.ProjectPath!, attached, frd);
            session.Commit(attached);
            string nodes = Path.Combine(root, "nodes.pma");
            ProjectNodeSets.AddCopy(session.ProjectPath!, nodes, "IDENTITY_CHECK", [1, 2]);
            session.Commit(nodes);
            session.Execute(new(Guid.NewGuid(), session.Revision, MaterialId: elastic, YoungsModulus: 1234));
            session.Rename(new MaterialRenameCommand(Guid.NewGuid(), session.Revision, elastic, "ALLOY"));
            check(ids.SequenceEqual(session.Sections), "result attachment, node-set, material patch and material rename preserve section IDs");
            string serviceRename = Path.Combine(root, "service-rename.pma");
            ProjectSections.SaveCopy(session.ProjectPath!, serviceRename, "CORE", new("frame", "OTHER", RegionTypeEnum.ElementSetName, "SOLID"));
            check(StaticProjectArchive.Open(serviceRename).SectionIdentities.Single(item => item.Name == "frame").Id == id,
                "the name-addressed desktop section editor also keeps the ID across a rename");

            // Projects with custom keywords refuse section commands before publication.
            var keyworded = StaticProjectArchive.Open(session.ProjectPath!);
            keyworded.Model.CalculixUserKeywords = new CaeGlobals.OrderedDictionary<int[], FileInOut.Output.Calculix.CalculixUserKeyword>("user keywords");
            keyworded.Model.CalculixUserKeywords.Add([0], new FileInOut.Output.Calculix.CalculixUserKeyword("*Node print, nset=ALL"));
            string opaque = Path.Combine(root, "opaque.pma");
            StaticProjectArchive.Save(opaque, keyworded);
            session.Commit(opaque);
            check(ids.SequenceEqual(session.Sections), "resaving an opened project preserves section IDs");
            Refused(() => session.RenameSection(new(Guid.NewGuid(), session.Revision, id, "blocked")), typeof(NotSupportedException),
                "section commands refuse projects whose custom keyword placement cannot be preserved");

            // Checksummed but inconsistent identity payloads.
            var valid = AnalysisArchive.Open(source);
            foreach (Action<JsonNode> mutate in new Action<JsonNode>[] {
                json => json["Version"] = 99,
                json => json["Sections"]![0]!["Id"] = Guid.Empty.ToString(),
                json => json["Sections"]![0]!["Name"] = "MISSING",
                json => json["Sections"]!.AsArray().RemoveAt(0),
                json => json["Sections"]!.AsArray().Add(json["Sections"]![0]!.DeepClone()),
                json => json["Unknown"] = true })
            {
                var json = JsonNode.Parse(valid.SectionIdentities!)!;
                mutate(json);
                string bad = Path.Combine(root, Guid.NewGuid() + ".pma");
                AnalysisArchive.Save(bad, valid with { SectionIdentities = Encoding.UTF8.GetBytes(json.ToJsonString()) });
                Refused(() => session.Commit(bad), typeof(InvalidDataException), "an invalid section identity payload cannot replace the open project");
                bool rejected = false;
                try { StaticProjectArchive.OpenModelForScene(bad); }
                catch (InvalidDataException) { rejected = true; }
                check(rejected, "the scene path also validates section identity bindings");
            }
            check(!Directory.EnumerateFiles(root, ".edit-*.pma").Any(), "section command failures leave no edit staging files");
        }
        finally { Directory.Delete(root, true); }
    }
}
