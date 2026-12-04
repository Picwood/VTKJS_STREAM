using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CaeModel;
using FileInOut.Output;
using FileInOut.Output.Calculix;
using Mustelem.Persistence;

namespace Mustelem.Application;

public sealed record HandoffStepSummary(
    string Name,
    bool Active,
    bool Nlgeom,
    string IncrementationType,
    string SolverType,
    int Boundaries,
    int Loads,
    int FieldOutputs,
    int HistoryOutputs);

public sealed record HandoffManifest(
    string SchemaVersion,
    Guid? ProjectId,
    string ProjectName,
    int Revision,
    DateTimeOffset ExportedUtc,
    string UnitSystem,
    string InputFileName,
    string InputSha256,
    long InputBytes,
    int Nodes,
    int Elements,
    int ActiveSteps,
    HandoffStepSummary[] Steps,
    string ProvenanceNote);

public sealed record HandoffBundle(HandoffManifest Manifest, byte[] InputBytes, byte[] ManifestJsonBytes);

/// <summary>Produces immutable revision/input/unit/solver handoff manifests and portable ZIP bundles for external CalculiX execution.</summary>
public static class ProjectHandoff
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public const string DefaultProvenanceNote =
        "Verify the input SHA-256 against the deck run in your external solver. " +
        "Uploading a raw FRD/DAT validates mesh compatibility only; it does not prove material or load provenance without a matching handoff run.";

    public static HandoffBundle Build(string sourcePmaPath, int revision, Guid? projectId = null, string? projectName = null)
        => Build(StaticProjectArchive.Open(sourcePmaPath), revision, projectId, projectName);

    public static HandoffBundle Build(ReopenedStaticProject project, int revision, Guid? projectId = null, string? projectName = null)
    {
        var model = project.Model;
        string inputText = model.Mesh.GetInactivePartNames().Length == 0
            ? CalculixFileWriter.GetInputText(model, ConvertPyramidsToEnum.Wedges)
            : CalculixFileWriter.GetActiveInputText(model, ConvertPyramidsToEnum.Wedges);
        byte[] inputBytes = Encoding.UTF8.GetBytes(inputText);
        string inputSha = Convert.ToHexString(SHA256.HashData(inputBytes)).ToLowerInvariant();
        string inputFileName = $"analysis-r{revision}.inp";
        var steps = model.StepCollection.StepsList.OfType<StaticStep>().Select(step => new HandoffStepSummary(
            step.Name, step.Active, step.Nlgeom, step.IncrementationType.ToString(), step.SolverType.ToString(),
            step.BoundaryConditions.Count, step.Loads.Count, step.FieldOutputs.Count, step.HistoryOutputs.Count)).ToArray();

        var manifest = new HandoffManifest(
            SchemaVersion: "1.0",
            ProjectId: projectId,
            ProjectName: string.IsNullOrWhiteSpace(projectName) ? model.Name : projectName,
            Revision: revision,
            ExportedUtc: DateTimeOffset.UtcNow,
            UnitSystem: model.UnitSystem.UnitSystemType.ToString(),
            InputFileName: inputFileName,
            InputSha256: inputSha,
            InputBytes: inputBytes.LongLength,
            Nodes: model.Mesh.Nodes.Count,
            Elements: model.Mesh.Elements.Count,
            ActiveSteps: steps.Count(step => step.Active),
            Steps: steps,
            ProvenanceNote: DefaultProvenanceNote);

        byte[] manifestJson = JsonSerializer.SerializeToUtf8Bytes(manifest, JsonOptions);
        return new(manifest, inputBytes, manifestJson);
    }

    public static HandoffManifest WriteBundleZip(string sourcePmaPath, string destinationZipPath, int revision,
                                                 Guid? projectId = null, string? projectName = null)
    {
        var bundle = Build(sourcePmaPath, revision, projectId, projectName);
        WriteBundleZip(bundle, destinationZipPath);
        return bundle.Manifest;
    }

    public static void WriteBundleZip(HandoffBundle bundle, string destinationZipPath)
    {
        string target = Path.GetFullPath(destinationZipPath);
        string? directory = Path.GetDirectoryName(target);
        if (directory == null || !Directory.Exists(directory))
            throw new DirectoryNotFoundException("Handoff export directory does not exist.");
        string temporary = Path.Combine(directory, ".handoff-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: false))
            {
                AddEntry(zip, bundle.Manifest.InputFileName, bundle.InputBytes);
                AddEntry(zip, "handoff-manifest.json", bundle.ManifestJsonBytes);
                string stem = Path.GetFileNameWithoutExtension(bundle.Manifest.InputFileName);
                string readme = string.Join('\n', [
                    "Mustelem External Solver Handoff Bundle",
                    "========================================",
                    $"Project:     {bundle.Manifest.ProjectName}",
                    $"Revision:    {bundle.Manifest.Revision}",
                    $"Unit system: {bundle.Manifest.UnitSystem}",
                    $"Input file:  {bundle.Manifest.InputFileName}",
                    $"Input SHA256:{bundle.Manifest.InputSha256}",
                    $"Nodes/Elems: {bundle.Manifest.Nodes} / {bundle.Manifest.Elements}",
                    "",
                    "Run externally with CalculiX:",
                    $"  ccx -i {stem}",
                    "",
                    "Then upload the resulting files in 02 Results:",
                    $"  - {stem}.frd (nodal fields & deformation)",
                    $"  - {stem}.dat (optional history tables & plots)",
                    "",
                    bundle.Manifest.ProvenanceNote,
                    ""
                ]);
                AddEntry(zip, "README.txt", Encoding.UTF8.GetBytes(readme));
            }
            File.Move(temporary, target, overwrite: false);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private static void AddEntry(ZipArchive zip, string name, byte[] content)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var entryStream = entry.Open();
        entryStream.Write(content, 0, content.Length);
    }
}
