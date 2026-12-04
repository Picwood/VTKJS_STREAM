using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CaeModel;

namespace Mustelem.Persistence;

public sealed record ProjectSectionIdentity(Guid Id, string Name);

/// <summary>Versioned, bounded section identities, parallel to <see cref="ProjectMaterialIdentities"/>.
/// They cover every section in the model, including types without a browser editor.</summary>
public static class ProjectSectionIdentities
{
    public const int MaximumBytes = 2 * 1024 * 1024;
    private sealed record Document(int Version, ProjectSectionIdentity[] Sections);
    private static readonly JsonSerializerOptions Options = new() { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };

    public static ProjectSectionIdentity[] Reconcile(FeModel model, ProjectSectionIdentity[] previous)
    {
        Validate(previous);
        var names = previous.ToDictionary(item => item.Name, StringComparer.OrdinalIgnoreCase);
        return model.Sections.Values.Select(section => names.TryGetValue(section.Name, out var old)
            ? old with { Name = section.Name } : new ProjectSectionIdentity(Guid.NewGuid(), section.Name)).ToArray();
    }

    public static byte[] Serialize(ProjectSectionIdentity[] identities, FeModel model)
    {
        ValidateModel(identities, model);
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new Document(1, identities), Options);
        if (bytes.Length > MaximumBytes) throw new InvalidDataException("Section identity payload exceeds its size limit.");
        return bytes;
    }

    public static ProjectSectionIdentity[] Deserialize(byte[] bytes, FeModel model)
    {
        if (bytes.Length > MaximumBytes) throw new InvalidDataException("Section identity payload exceeds its size limit.");
        try
        {
            var document = JsonSerializer.Deserialize<Document>(bytes, Options);
            if (document?.Version != 1) throw new InvalidDataException("Unsupported section identity version.");
            ValidateModel(document.Sections, model);
            return document.Sections;
        }
        catch (JsonException error) { throw new InvalidDataException("Invalid section identities.", error); }
    }

    // Deterministic migration for archives older than v8. The salt keeps a section and a
    // material with the same name from deriving the same ID.
    internal static ProjectSectionIdentity[] FromLegacy(byte[] metadata, byte[]? mesh, FeModel model)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData("prepomax-section-identity\0"u8);
        hash.AppendData(metadata);
        if (mesh != null) hash.AppendData(mesh);
        byte[] seed = hash.GetHashAndReset();
        return model.Sections.Values.Select(section =>
        {
            hash.AppendData(seed);
            hash.AppendData(Encoding.UTF8.GetBytes(section.Name));
            return new ProjectSectionIdentity(new Guid(hash.GetHashAndReset().AsSpan(0, 16)), section.Name);
        }).ToArray();
    }

    private static void ValidateModel(ProjectSectionIdentity[] identities, FeModel model)
    {
        Validate(identities);
        var names = model.Sections.Values.Select(item => item.Name).ToHashSet(StringComparer.Ordinal);
        if (identities.Length != names.Count || identities.Any(item => !names.Contains(item.Name)))
            throw new InvalidDataException("Section identities do not match the model.");
    }

    private static void Validate(ProjectSectionIdentity[] identities)
    {
        if (identities == null || identities.Length > 10000 || identities.Any(item => item == null || item.Id == Guid.Empty ||
            string.IsNullOrWhiteSpace(item.Name) || item.Name.Length > 1024) ||
            identities.Select(item => item.Id).Distinct().Count() != identities.Length ||
            identities.Select(item => item.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != identities.Length)
            throw new InvalidDataException("Section identities must have unique, nonempty IDs and names.");
    }
}
