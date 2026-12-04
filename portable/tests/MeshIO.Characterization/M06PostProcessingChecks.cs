using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Mustelem.Application;
using Mustelem.Persistence;

internal static class M06PostProcessingChecks
{
    public static void Run(Action<bool, string> check)
    {
        string root = Path.Combine(Path.GetTempPath(), "m06-post-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string frdFixture = Path.Combine(AppContext.BaseDirectory, "fixtures", "archive-cube.frd");
            check(File.Exists(frdFixture), "M06 characterization located archive-cube.frd fixture");

            string basePma = Path.Combine(root, "base.pma");
            StaticProjectArchive.Save(basePma, new StaticModelWorkflow(1).Model);

            // 1. Handoff manifest & portable ZIP bundle.
            var bundle = ProjectHandoff.Build(basePma, revision: 3, projectId: Guid.NewGuid(), projectName: "Cube-M06");
            string zipPath = Path.Combine(root, "handoff.zip");
            ProjectHandoff.WriteBundleZip(bundle, zipPath);
            string computedSha = Convert.ToHexString(SHA256.HashData(bundle.InputBytes)).ToLowerInvariant();
            check(bundle.Manifest.Revision == 3 && bundle.Manifest.InputSha256 == computedSha &&
                  bundle.Manifest.Nodes == 8 && bundle.Manifest.Elements == 1 && bundle.Manifest.ActiveSteps == 1 &&
                  bundle.Manifest.ProvenanceNote.Contains("SHA-256"),
                "M06 handoff manifest captures revision, exact input SHA-256, mesh counts and provenance note");

            using (var zip = ZipFile.OpenRead(zipPath))
            {
                var names = zip.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal).ToArray();
                check(names.SequenceEqual(["README.txt", "analysis-r3.inp", "handoff-manifest.json"]),
                    "M06 handoff ZIP bundle includes input deck, manifest JSON and README");
                using var reader = new StreamReader(zip.GetEntry("handoff-manifest.json")!.Open());
                var parsed = JsonDocument.Parse(reader.ReadToEnd()).RootElement;
                check(parsed.GetProperty("InputSha256").GetString() == computedSha,
                    "M06 handoff ZIP manifest JSON matches exported input SHA-256");
            }

            // 2. Attach FRD + DAT and verify independent DAT attachment & atomic rejection of corrupt DAT.
            string datText = """

             displacements (vx,vy,vz) for set RIGHT and time  0.5000000E+00

             2 5.000000E-04 0.000000E+00 0.000000E+00
             3 5.000000E-04 0.000000E+00 0.000000E+00

             displacements (vx,vy,vz) for set RIGHT and time  0.1000000E+01

             2 1.000000E-03 0.000000E+00 0.000000E+00
             3 1.000000E-03 0.000000E+00 0.000000E+00

            """;
            string datPath = Path.Combine(root, "cube.dat");
            File.WriteAllText(datPath, datText);
            string withFrd = Path.Combine(root, "with-frd.pma");
            ProjectExternalResults.AttachCopy(basePma, withFrd, frdFixture);
            string withDat = Path.Combine(root, "with-frd-dat.pma");
            ProjectExternalResults.AttachDatCopy(withFrd, withDat, datPath);

            var fields = ProjectResults.List(withDat);
            var histories = ProjectHistoryResults.List(withDat);
            check(fields.Length > 0 && histories.Series.Any(s => s.Set == "RIGHT" && s.Component == "U1"),
                "M06 AttachDatCopy preserves existing FRD fields while attaching validated DAT history series");

            string badDat = Path.Combine(root, "empty.dat");
            File.WriteAllText(badDat, "no valid calculix history records here");
            bool rejectedBadDat = false;
            try { ProjectExternalResults.AttachDatCopy(withFrd, Path.Combine(root, "bad-out.pma"), badDat); }
            catch (InvalidDataException) { rejectedBadDat = true; }
            check(rejectedBadDat && !File.Exists(Path.Combine(root, "bad-out.pma")),
                "M06 invalid DAT upload fails atomically without writing candidate archive");

            // 3. Field summary & node probe across positive, negative and zero deformation scales.
            var dispU1 = fields.First(f => f.Name == "DISP" && f.Component == "U1");
            var summary = ProjectResults.Summarize(StaticProjectArchive.Open(withDat), dispU1);
            var probe0 = ProjectResults.ProbeNode(withDat, dispU1, summary.MaximumNodeId, scale: 0);
            var probe10 = ProjectResults.ProbeNode(withDat, dispU1, summary.MaximumNodeId, scale: 10);
            var probeNeg = ProjectResults.ProbeNode(withDat, dispU1, summary.MaximumNodeId, scale: -5);
            check(summary.ValueCount == 8 && summary.Maximum >= summary.Minimum &&
                  probe0.Value == probe10.Value && probe0.Value == probeNeg.Value &&
                  probe0.DeformedX == probe0.X && probe0.DeformedY == probe0.Y && probe0.DeformedZ == probe0.Z &&
                  probe10.U1 is double u1 && Math.Abs(probe10.DeformedX - (probe10.X + 10 * u1)) < 1e-12 &&
                  Math.Abs(probeNeg.DeformedX - (probeNeg.X - 5 * u1)) < 1e-12,
                "M06 node probe preserves scale-independent physical scalar values and exact x + scale*U coordinates");

            // 4. Standalone FRD opening without a pre-existing model.
            string standalonePma = Path.Combine(root, "standalone.pma");
            ProjectExternalResults.OpenStandaloneFrdCopy(standalonePma, frdFixture, datPath, "StandaloneCube");
            var standaloneProject = StaticProjectArchive.Open(standalonePma);
            var standaloneFields = ProjectResults.List(standaloneProject);
            var standaloneProbe = ProjectResults.ProbeNode(standaloneProject, dispU1, summary.MaximumNodeId, scale: 1);
            check(standaloneProject.Model.Mesh.Nodes.Count == 8 && standaloneProject.Model.Mesh.Elements.Count == 1 &&
                  standaloneFields.Length == fields.Length && standaloneProbe.Value == probe0.Value &&
                  ProjectHistoryResults.List(standalonePma).Series.Length == histories.Series.Length,
                "M06 standalone FRD opening constructs an inspectable model with identical fields, probe values and histories");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
