using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CaeModel;

namespace PrePoMax.Persistence;

public sealed record ProjectNodeSetIdentity(Guid Id, string Name);

/// <summary>Versioned, bounded node-set identities, parallel to <see cref="ProjectMaterialIdentities"/>.
/// They cover every stored node set; editing capabilities are checked separately.</summary>
public static class ProjectNodeSetIdentities
{
    public const int MaximumBytes = 2 * 1024 * 1024;
    private sealed record Document(int Version, ProjectNodeSetIdentity[] NodeSets);
    private static readonly JsonSerializerOptions Options = new() { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };

    public static ProjectNodeSetIdentity[] Reconcile(FeModel model, ProjectNodeSetIdentity[] previous)
    {
        Validate(previous);
        var names = previous.ToDictionary(item => item.Name, StringComparer.OrdinalIgnoreCase);
        return model.Mesh.NodeSets.Values.Select(set => names.TryGetValue(set.Name, out var old)
            ? old with { Name = set.Name } : new ProjectNodeSetIdentity(Guid.NewGuid(), set.Name)).ToArray();
    }

    public static byte[] Serialize(ProjectNodeSetIdentity[] identities, FeModel model)
    {
        ValidateModel(identities, model);
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new Document(1, identities), Options);
        if (bytes.Length > MaximumBytes) throw new InvalidDataException("NodeSet identity payload exceeds its size limit.");
        return bytes;
    }

    public static ProjectNodeSetIdentity[] Deserialize(byte[] bytes, FeModel model)
    {
        if (bytes.Length > MaximumBytes) throw new InvalidDataException("NodeSet identity payload exceeds its size limit.");
        try
        {
            var document = JsonSerializer.Deserialize<Document>(bytes, Options);
            if (document?.Version != 1) throw new InvalidDataException("Unsupported node-set identity version.");
            ValidateModel(document.NodeSets, model);
            return document.NodeSets;
        }
        catch (JsonException error) { throw new InvalidDataException("Invalid node-set identities.", error); }
    }

    // Deterministic migration for archives older than v9. The salt keeps a node-set and a
    // material with the same name from deriving the same ID.
    internal static ProjectNodeSetIdentity[] FromLegacy(byte[] metadata, byte[]? mesh, FeModel model)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData("prepomax-node-set-identity\0"u8);
        hash.AppendData(metadata);
        if (mesh != null) hash.AppendData(mesh);
        byte[] seed = hash.GetHashAndReset();
        return model.Mesh.NodeSets.Values.Select(set =>
        {
            hash.AppendData(seed);
            hash.AppendData(Encoding.UTF8.GetBytes(set.Name));
            return new ProjectNodeSetIdentity(new Guid(hash.GetHashAndReset().AsSpan(0, 16)), set.Name);
        }).ToArray();
    }

    private static void ValidateModel(ProjectNodeSetIdentity[] identities, FeModel model)
    {
        Validate(identities);
        var names = model.Mesh.NodeSets.Values.Select(item => item.Name).ToHashSet(StringComparer.Ordinal);
        if (identities.Length != names.Count || identities.Any(item => !names.Contains(item.Name)))
            throw new InvalidDataException("NodeSet identities do not match the model.");
    }

    private static void Validate(ProjectNodeSetIdentity[] identities)
    {
        if (identities == null || identities.Length > 10000 || identities.Any(item => item == null || item.Id == Guid.Empty ||
            string.IsNullOrWhiteSpace(item.Name) || item.Name.Length > 1024) ||
            identities.Select(item => item.Id).Distinct().Count() != identities.Length ||
            identities.Select(item => item.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != identities.Length)
            throw new InvalidDataException("NodeSet identities must have unique, nonempty IDs and names.");
    }
}
