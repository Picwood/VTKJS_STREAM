using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CaeModel;

namespace Mustelem.Persistence;

public sealed record ProjectElementSetIdentity(Guid Id, string Name);

/// <summary>Versioned, bounded element-set identities, parallel to <see cref="ProjectMaterialIdentities"/>.
/// They cover every stored node set; editing capabilities are checked separately.</summary>
public static class ProjectElementSetIdentities
{
    public const int MaximumBytes = 2 * 1024 * 1024;
    private sealed record Document(int Version, ProjectElementSetIdentity[] ElementSets);
    private static readonly JsonSerializerOptions Options = new() { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };

    public static ProjectElementSetIdentity[] Reconcile(FeModel model, ProjectElementSetIdentity[] previous)
    {
        Validate(previous);
        var names = previous.ToDictionary(item => item.Name, StringComparer.OrdinalIgnoreCase);
        return model.Mesh.ElementSets.Values.Select(set => names.TryGetValue(set.Name, out var old)
            ? old with { Name = set.Name } : new ProjectElementSetIdentity(Guid.NewGuid(), set.Name)).ToArray();
    }

    public static byte[] Serialize(ProjectElementSetIdentity[] identities, FeModel model)
    {
        ValidateModel(identities, model);
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new Document(1, identities), Options);
        if (bytes.Length > MaximumBytes) throw new InvalidDataException("ElementSet identity payload exceeds its size limit.");
        return bytes;
    }

    public static ProjectElementSetIdentity[] Deserialize(byte[] bytes, FeModel model)
    {
        if (bytes.Length > MaximumBytes) throw new InvalidDataException("ElementSet identity payload exceeds its size limit.");
        try
        {
            var document = JsonSerializer.Deserialize<Document>(bytes, Options);
            if (document?.Version != 1) throw new InvalidDataException("Unsupported element-set identity version.");
            ValidateModel(document.ElementSets, model);
            return document.ElementSets;
        }
        catch (JsonException error) { throw new InvalidDataException("Invalid element-set identities.", error); }
    }

    // Deterministic migration for archives older than v10. The salt keeps a element-set and a
    // material with the same name from deriving the same ID.
    internal static ProjectElementSetIdentity[] FromLegacy(byte[] metadata, byte[]? mesh, FeModel model)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData("prepomax-element-set-identity\0"u8);
        hash.AppendData(metadata);
        if (mesh != null) hash.AppendData(mesh);
        byte[] seed = hash.GetHashAndReset();
        return model.Mesh.ElementSets.Values.Select(set =>
        {
            hash.AppendData(seed);
            hash.AppendData(Encoding.UTF8.GetBytes(set.Name));
            return new ProjectElementSetIdentity(new Guid(hash.GetHashAndReset().AsSpan(0, 16)), set.Name);
        }).ToArray();
    }

    private static void ValidateModel(ProjectElementSetIdentity[] identities, FeModel model)
    {
        Validate(identities);
        var names = model.Mesh.ElementSets.Values.Select(item => item.Name).ToHashSet(StringComparer.Ordinal);
        if (identities.Length != names.Count || identities.Any(item => !names.Contains(item.Name)))
            throw new InvalidDataException("ElementSet identities do not match the model.");
    }

    private static void Validate(ProjectElementSetIdentity[] identities)
    {
        if (identities == null || identities.Length > 10000 || identities.Any(item => item == null || item.Id == Guid.Empty ||
            string.IsNullOrWhiteSpace(item.Name) || item.Name.Length > 1024) ||
            identities.Select(item => item.Id).Distinct().Count() != identities.Length ||
            identities.Select(item => item.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != identities.Length)
            throw new InvalidDataException("ElementSet identities must have unique, nonempty IDs and names.");
    }
}
