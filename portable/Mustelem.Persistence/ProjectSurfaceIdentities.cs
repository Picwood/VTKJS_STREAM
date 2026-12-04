using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CaeModel;

namespace Mustelem.Persistence;

public sealed record ProjectSurfaceIdentity(Guid Id, string Name);

/// <summary>Versioned, bounded surface identities, parallel to <see cref="ProjectMaterialIdentities"/>.
/// They cover every stored surface; editing capabilities are checked separately.</summary>
public static class ProjectSurfaceIdentities
{
    public const int MaximumBytes = 2 * 1024 * 1024;
    private sealed record Document(int Version, ProjectSurfaceIdentity[] Surfaces);
    private static readonly JsonSerializerOptions Options = new() { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };

    public static ProjectSurfaceIdentity[] Reconcile(FeModel model, ProjectSurfaceIdentity[] previous)
    {
        Validate(previous);
        var names = previous.ToDictionary(item => item.Name, StringComparer.OrdinalIgnoreCase);
        return model.Mesh.Surfaces.Values.Select(set => names.TryGetValue(set.Name, out var old)
            ? old with { Name = set.Name } : new ProjectSurfaceIdentity(Guid.NewGuid(), set.Name)).ToArray();
    }

    public static byte[] Serialize(ProjectSurfaceIdentity[] identities, FeModel model)
    {
        ValidateModel(identities, model);
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new Document(1, identities), Options);
        if (bytes.Length > MaximumBytes) throw new InvalidDataException("Surface identity payload exceeds its size limit.");
        return bytes;
    }

    public static ProjectSurfaceIdentity[] Deserialize(byte[] bytes, FeModel model)
    {
        if (bytes.Length > MaximumBytes) throw new InvalidDataException("Surface identity payload exceeds its size limit.");
        try
        {
            var document = JsonSerializer.Deserialize<Document>(bytes, Options);
            if (document?.Version != 1) throw new InvalidDataException("Unsupported surface identity version.");
            ValidateModel(document.Surfaces, model);
            return document.Surfaces;
        }
        catch (JsonException error) { throw new InvalidDataException("Invalid surface identities.", error); }
    }

    // Deterministic migration for archives older than v11. The salt keeps a surface and a
    // material with the same name from deriving the same ID.
    internal static ProjectSurfaceIdentity[] FromLegacy(byte[] metadata, byte[]? mesh, FeModel model)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData("prepomax-surface-identity\0"u8);
        hash.AppendData(metadata);
        if (mesh != null) hash.AppendData(mesh);
        byte[] seed = hash.GetHashAndReset();
        return model.Mesh.Surfaces.Values.Select(set =>
        {
            hash.AppendData(seed);
            hash.AppendData(Encoding.UTF8.GetBytes(set.Name));
            return new ProjectSurfaceIdentity(new Guid(hash.GetHashAndReset().AsSpan(0, 16)), set.Name);
        }).ToArray();
    }

    private static void ValidateModel(ProjectSurfaceIdentity[] identities, FeModel model)
    {
        Validate(identities);
        var names = model.Mesh.Surfaces.Values.Select(item => item.Name).ToHashSet(StringComparer.Ordinal);
        if (identities.Length != names.Count || identities.Any(item => !names.Contains(item.Name)))
            throw new InvalidDataException("Surface identities do not match the model.");
    }

    private static void Validate(ProjectSurfaceIdentity[] identities)
    {
        if (identities == null || identities.Length > 10000 || identities.Any(item => item == null || item.Id == Guid.Empty ||
            string.IsNullOrWhiteSpace(item.Name) || item.Name.Length > 1024) ||
            identities.Select(item => item.Id).Distinct().Count() != identities.Length ||
            identities.Select(item => item.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != identities.Length)
            throw new InvalidDataException("Surface identities must have unique, nonempty IDs and names.");
    }
}
