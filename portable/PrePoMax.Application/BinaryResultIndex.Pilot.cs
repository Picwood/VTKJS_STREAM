using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using CaeGlobals;
using PrePoMax.Persistence;

namespace PrePoMax.Application;

internal sealed partial class BinaryResultIndex
{
    internal static void StagePilot(string archive, string directory, int step, int increment)
    {
        directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        if (Path.Exists(directory)) throw new IOException("Choose a new staging directory.");
        using var index = TryOpen(archive, ProjectResultSession.DefaultRetentionBudgetBytes, default, out _)
            ?? throw new InvalidDataException("Expected indexed binary results.");
        var projection = index._topology?.Projection ?? throw new InvalidDataException("Missing surface projection.");
        var selected = index.Fields.Single(field => field is { Name: "STRESS", Component: "MISES" } &&
                                                   field.Step == step && field.Increment == increment);
        var expected = index.Values(selected, true, true, default, out _, out int projected);
        if (projected != projection.NodeIds.Length) throw new InvalidDataException("Expected surface result values.");

        string pending = ProjectScratch.Create(Path.GetDirectoryName(directory), ".result-pilot-");
        try
        {
            File.Copy(index._payload!, Path.Combine(pending, "results.bin"));
            WriteSurfaceMap(Path.Combine(pending, "surface.bin"), selected, projection, default);
            string surfaceSha256 = HashSurface(projection.NodeIds, (i, row) =>
            {
                int id = projection.NodeIds[i];
                var displacement = expected.Displacements![id];
                WriteValues(row, expected.Values[id], displacement.X, displacement.Y, displacement.Z);
            });
            File.WriteAllText(Path.Combine(pending, "oracle.json"), JsonSerializer.Serialize(new { surfaceSha256, units = expected.Units }));
            Directory.Move(pending, directory);
        }
        finally
        {
            if (Directory.Exists(pending)) Directory.Delete(pending, recursive: true);
        }
    }

    internal static void RunPilot(string directory)
    {
        using var map = new BinaryReader(File.OpenRead(Path.Combine(directory, "surface.bin")));
        if (!map.ReadBytes(8).AsSpan().SequenceEqual("PMXPIL1\0"u8)) throw new InvalidDataException("Invalid surface map.");
        int step = map.ReadInt32(), increment = map.ReadInt32();
        uint timeBits = map.ReadUInt32();
        int required = map.ReadInt32(), nodes = map.ReadInt32();
        if (step < 1 || increment < 1 || required is < 1 or > 10_000_000 || nodes < 1 || nodes > 10_000_000 ||
            map.BaseStream.Length - map.BaseStream.Position != 8L * nodes)
            throw new InvalidDataException("Invalid surface map bounds.");
        var projection = new SurfaceProjection(new int[nodes], new int[nodes], required);
        for (int i = 0; i < nodes; i++)
        {
            int id = map.ReadInt32(), offset = map.ReadInt32();
            if (id < 1 || offset < 0 || offset >= required || (i > 0 && offset < projection.Indexes[i - 1]))
                throw new InvalidDataException("Invalid surface map entry.");
            projection.NodeIds[i] = id;
            projection.Indexes[i] = offset;
        }

        using var input = File.OpenRead(Path.Combine(directory, "results.bin"));
        var header = ResultPayload.ReadHeader(input, input.Length);
        if (header.BinaryVersion != 2_005_001 || header.ResultNames.Length != 1 ||
            Tools.ReadIntFromFileStream(input) != 1 ||
            !string.Equals(Tools.ReadStringFromFileStream(input), header.ResultNames[0], StringComparison.OrdinalIgnoreCase) ||
            Tools.ReadIntFromFileStream(input) != 1)
            throw new InvalidDataException("Expected one supported result set.");
        int meshBytes = ReadBlockLength(input);
        input.Position += meshBytes;
        var catalog = new List<object>();
        var records = ScanRecords(input, header.BinaryVersion, default, (record, data, raw) =>
            catalog.Add(new { name = data.Name, step = data.StepId, increment = data.StepIncrementId, timeBits = BitConverter.SingleToUInt32Bits(data.Time),
                components = raw, offset = record.Offset, bytes = record.Length, values = record.ValueCount, projectable = record.CanProject }));

        byte[] scratch = new byte[64 * 1024];
        float[][] ReadComponents(string name, string component, string[] order)
        {
            var selection = new ResultField(name, component, step, increment, BitConverter.UInt32BitsToSingle(timeBits));
            var record = records.Single(item => item.Selections.Contains(selection));
            if (!record.CanProject || record.ValueCount < required) throw new InvalidDataException("Expected projectable result values.");
            var (_, field) = ReadRecord(input, 0, record, header.BinaryVersion, projection, null, scratch, default);
            if (!field.GetComponentNames().SequenceEqual(order)) throw new InvalidDataException("Unexpected pilot component order.");
            return order.Select(field.GetComponentValues).ToArray();
        }
        var stress = ReadComponents("STRESS", "MISES", ["S11", "S22", "S33", "S12", "S23", "S13"]);
        var vector = ReadComponents("DISP", "U1", ["U1", "U2", "U3"]);
        string surfaceSha256 = HashSurface(projection.NodeIds, (i, row) =>
        {
            float a = stress[0][i] - stress[1][i], b = stress[1][i] - stress[2][i], c = stress[2][i] - stress[0][i];
            float x = stress[3][i], y = stress[4][i], z = stress[5][i];
            float mises = (float)Math.Sqrt(0.5f * (a * a + b * b + c * c + 6 * (x * x + y * y + z * z)));
            WriteValues(row, mises, vector[0][i], vector[1][i], vector[2][i]);
        });
        Console.WriteLine(JsonSerializer.Serialize(new { catalog, nodes, surfaceSha256 }));
    }

    private delegate void WriteSurfaceValues(int index, Span<byte> row);

    private static string HashSurface(int[] ids, WriteSurfaceValues write)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[20 * 4096];
        int used = 0;
        for (int i = 0; i < ids.Length; i++)
        {
            var row = buffer.AsSpan(used, 20);
            BinaryPrimitives.WriteInt32LittleEndian(row, ids[i]);
            write(i, row[sizeof(int)..]);
            used += 20;
            if (used == buffer.Length)
            {
                hash.AppendData(buffer);
                used = 0;
            }
        }
        hash.AppendData(buffer.AsSpan(0, used));
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    private static void WriteValues(Span<byte> row, float mises, float u1, float u2, float u3)
    {
        BinaryPrimitives.WriteSingleLittleEndian(row, mises);
        BinaryPrimitives.WriteSingleLittleEndian(row[4..], u1);
        BinaryPrimitives.WriteSingleLittleEndian(row[8..], u2);
        BinaryPrimitives.WriteSingleLittleEndian(row[12..], u3);
    }
}
