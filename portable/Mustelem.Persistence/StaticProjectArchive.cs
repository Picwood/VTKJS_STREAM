using System.Text;
using CaeModel;
using FileInOut.Output;
using FileInOut.Output.Calculix;

namespace Mustelem.Persistence;

public sealed record ProjectGeometrySource(string FileName, byte[] Data, ProjectCadTopology? Topology = null);
public sealed record ReopenedStaticProject(FeModel Model, byte[]? Frd, byte[]? Dat, byte[]? BinaryResults,
                                           ProjectGeometrySource? GeometrySource,
                                           ProjectMaterialIdentity[] MaterialIdentities,
                                           ProjectSectionIdentity[] SectionIdentities,
                                           ProjectNodeSetIdentity[] NodeSetIdentities,
                                           ProjectElementSetIdentity[] ElementSetIdentities,
                                           ProjectSurfaceIdentity[] SurfaceIdentities,
                                           PostProcessingState? PostProcessing = null);

public static class StaticProjectArchive
{
    /// <summary>Resave an opened project while preserving entity IDs and retained artifacts.</summary>
    public static void Save(string path, ReopenedStaticProject project)
        => Save(path, project.Model, project.Frd, project.Dat, project.BinaryResults, project.GeometrySource,
            ProjectMaterialIdentities.Reconcile(project.Model, project.MaterialIdentities),
            ProjectSectionIdentities.Reconcile(project.Model, project.SectionIdentities),
            ProjectNodeSetIdentities.Reconcile(project.Model, project.NodeSetIdentities),
            ProjectElementSetIdentities.Reconcile(project.Model, project.ElementSetIdentities),
            ProjectSurfaceIdentities.Reconcile(project.Model, project.SurfaceIdentities),
            project.PostProcessing);

    /// <summary>Save a model. New models get new IDs; callers resaving an opened project should
    /// use the project overload or supply its identity map explicitly.</summary>
    public static void Save(string path, FeModel model, byte[]? frd = null, byte[]? dat = null,
                            byte[]? binaryResults = null, ProjectGeometrySource? geometrySource = null,
                            ProjectMaterialIdentity[]? materialIdentities = null,
                            ProjectSectionIdentity[]? sectionIdentities = null,
                            ProjectNodeSetIdentity[]? nodeSetIdentities = null,
                            ProjectElementSetIdentity[]? elementSetIdentities = null, ProjectSurfaceIdentity[]? surfaceIdentities = null,
                            PostProcessingState? postProcessing = null)
    {
        CadFaceSizingBinding.Validate(model, geometrySource);
        var archive = StaticModelMetadata.SerializeArchive(model);
        byte[] identities = ProjectMaterialIdentities.Serialize(materialIdentities ?? ProjectMaterialIdentities.Reconcile(model, []), model);
        byte[] sections = ProjectSectionIdentities.Serialize(sectionIdentities ?? ProjectSectionIdentities.Reconcile(model, []), model);
        byte[] nodeSets = ProjectNodeSetIdentities.Serialize(nodeSetIdentities ?? ProjectNodeSetIdentities.Reconcile(model, []), model);
        byte[] elementSets = ProjectElementSetIdentities.Serialize(elementSetIdentities ?? ProjectElementSetIdentities.Reconcile(model, []), model);
        byte[] surfaces = ProjectSurfaceIdentities.Serialize(surfaceIdentities ?? ProjectSurfaceIdentities.Reconcile(model, []), model);
        byte[]? postBytes = postProcessing is { IsDefault: false } ? PostProcessingState.Serialize(postProcessing) : null;
        byte[] input = Encoding.UTF8.GetBytes(StaticModelMetadata.ExportInput(model));
        AnalysisArchive.Save(path, new AnalysisSnapshot(model.Name, input, frd, dat, archive.Metadata, archive.Mesh,
            binaryResults, geometrySource?.Data, geometrySource?.FileName,
            geometrySource?.Topology is { } topology ? CadTopologyCodec.Serialize(topology, geometrySource.Data) : null, identities, sections, nodeSets, elementSets, surfaces, postBytes));
    }

    public static ReopenedStaticProject Open(string path)
    {
        var snapshot = AnalysisArchive.Open(path);
        if (snapshot.ModelMetadata == null) throw new InvalidDataException("Archive contains no editable model metadata.");
        var model = StaticModelMetadata.Deserialize(snapshot.ModelMetadata, snapshot.ModelMesh);
        string generated = StaticModelMetadata.ExportInput(model);
        if (snapshot.Name != model.Name || StaticModelMetadata.CanonicalInput(generated) != StaticModelMetadata.CanonicalInput(new UTF8Encoding(false, true).GetString(snapshot.Input)))
            throw new InvalidDataException("Editable metadata does not match archived solver input.");
        ProjectGeometrySource? geometry = snapshot.GeometrySource == null ? null :
            new(snapshot.GeometryFileName!, snapshot.GeometrySource, snapshot.GeometryTopology == null ? null :
                CadTopologyCodec.Deserialize(snapshot.GeometryTopology, snapshot.GeometrySource));
        CadFaceSizingBinding.Validate(model, geometry);
        var identities = snapshot.MaterialIdentities == null
            ? ProjectMaterialIdentities.FromLegacy(snapshot.ModelMetadata, snapshot.ModelMesh, model)
            : ProjectMaterialIdentities.Deserialize(snapshot.MaterialIdentities, model);
        // Version 7 archives carry material IDs only; their section IDs derive deterministically until the next edit.
        var sections = snapshot.SectionIdentities == null
            ? ProjectSectionIdentities.FromLegacy(snapshot.ModelMetadata, snapshot.ModelMesh, model)
            : ProjectSectionIdentities.Deserialize(snapshot.SectionIdentities, model);
        var nodeSets = snapshot.NodeSetIdentities == null
            ? ProjectNodeSetIdentities.FromLegacy(snapshot.ModelMetadata, snapshot.ModelMesh, model)
            : ProjectNodeSetIdentities.Deserialize(snapshot.NodeSetIdentities, model);
        var elementSets = snapshot.ElementSetIdentities == null
            ? ProjectElementSetIdentities.FromLegacy(snapshot.ModelMetadata, snapshot.ModelMesh, model)
            : ProjectElementSetIdentities.Deserialize(snapshot.ElementSetIdentities, model);
        var surfaces = snapshot.SurfaceIdentities == null
            ? ProjectSurfaceIdentities.FromLegacy(snapshot.ModelMetadata, snapshot.ModelMesh, model)
            : ProjectSurfaceIdentities.Deserialize(snapshot.SurfaceIdentities, model);
        var postProcessing = snapshot.PostProcessing == null ? null : PostProcessingState.Deserialize(snapshot.PostProcessing);
        return new ReopenedStaticProject(model, snapshot.Frd, snapshot.Dat, snapshot.BinaryResults, geometry, identities, sections, nodeSets, elementSets, surfaces, postProcessing);
    }

    /// <summary>Validates the full archive while retaining only payloads required for geometry publication.</summary>
    public static FeModel OpenModelForScene(string path, string? scratchDirectory = null, CancellationToken stop = default)
    {
        var description = AnalysisArchive.Describe(path);
        if (!description.Payloads.Contains("model.mesh", StringComparer.Ordinal)) return Open(path).Model;
        string directory = scratchDirectory ?? Directory.CreateTempSubdirectory("mustelem-scene-model-").FullName;
        string meshPath = Path.Combine(directory, "model-" + Guid.NewGuid().ToString("N") + ".mesh");
        try
        {
            using var metadata = new MemoryStream();
            using var identities = new MemoryStream();
            using var sections = new MemoryStream();
            using var nodeSets = new MemoryStream();
            using var elementSets = new MemoryStream();
            using var surfaces = new MemoryStream();
            using (var meshOutput = new FileStream(meshPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var destinations = new Dictionary<string, Stream>(StringComparer.Ordinal)
                {
                    ["model.json"] = metadata,
                    ["model.mesh"] = meshOutput
                };
                if (description.Payloads.Contains("material-identities.json", StringComparer.Ordinal))
                    destinations.Add("material-identities.json", identities);
                if (description.Payloads.Contains("section-identities.json", StringComparer.Ordinal))
                    destinations.Add("section-identities.json", sections);
                if (description.Payloads.Contains("nodeset-identities.json", StringComparer.Ordinal))
                    destinations.Add("nodeset-identities.json", nodeSets);
                if (description.Payloads.Contains("elementset-identities.json", StringComparer.Ordinal))
                    destinations.Add("elementset-identities.json", elementSets);
                if (description.Payloads.Contains("surface-identities.json", StringComparer.Ordinal))
                    destinations.Add("surface-identities.json", surfaces);
                var info = AnalysisArchive.CopyPayloads(path, destinations, stop);
                if (!info.Payloads.Contains("model.json", StringComparer.Ordinal) ||
                    !info.Payloads.Contains("model.mesh", StringComparer.Ordinal))
                    throw new InvalidDataException("External mesh requires editable model metadata.");
                if (info.Name != description.Name || info.Version != description.Version)
                    throw new InvalidDataException("Archive identity changed while opening.");
            }
            using var meshInput = new FileStream(meshPath, FileMode.Open, FileAccess.Read, FileShare.Read,
                                                 128 * 1024, FileOptions.SequentialScan);
            var model = StaticModelMetadata.DeserializeWithMeshStream(metadata.ToArray(), meshInput);
            if (model.Name != description.Name) throw new InvalidDataException("Model identity does not match archive metadata.");
            if (description.Payloads.Contains("material-identities.json", StringComparer.Ordinal))
                ProjectMaterialIdentities.Deserialize(identities.ToArray(), model);
            if (description.Payloads.Contains("section-identities.json", StringComparer.Ordinal))
                ProjectSectionIdentities.Deserialize(sections.ToArray(), model);
            if (description.Payloads.Contains("nodeset-identities.json", StringComparer.Ordinal))
                ProjectNodeSetIdentities.Deserialize(nodeSets.ToArray(), model);
            if (description.Payloads.Contains("elementset-identities.json", StringComparer.Ordinal))
                ProjectElementSetIdentities.Deserialize(elementSets.ToArray(), model);
            if (description.Payloads.Contains("surface-identities.json", StringComparer.Ordinal))
                ProjectSurfaceIdentities.Deserialize(surfaces.ToArray(), model);
            stop.ThrowIfCancellationRequested();
            return model;
        }
        finally
        {
            if (scratchDirectory == null) Directory.Delete(directory, true);
            else File.Delete(meshPath);
        }
    }
}
