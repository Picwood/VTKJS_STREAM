using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using CaeResults;

internal static class FrdProfile
{
    public static void Run(string path)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var clock = Stopwatch.StartNew();
        var data = FrdFileReader.ReadData(path) ?? throw new InvalidDataException("FRD mesh is missing or unreadable.");
        clock.Stop();
        long peakReadKiB = Process.GetCurrentProcess().PeakWorkingSet64 / 1024;

        using var hash = SHA256.Create();
        using var checksum = new CryptoStream(Stream.Null, hash, CryptoStreamMode.Write);
        using (var writer = new BinaryWriter(checksum, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            writer.Write((int)data.UnitSystem.UnitSystemType);
            writer.Write(data.Mesh.Nodes.Count);
            foreach (var (id, node) in data.Mesh.Nodes.OrderBy(pair => pair.Key))
            {
                writer.Write(id);
                writer.Write(node.X);
                writer.Write(node.Y);
                writer.Write(node.Z);
                writer.Write(data.NodeIdsLookUp[id]);
            }
            writer.Write(data.Mesh.Elements.Count);
            foreach (var (id, element) in data.Mesh.Elements.OrderBy(pair => pair.Key))
            {
                writer.Write(id);
                writer.Write(element.GetVtkCellType());
                writer.Write(element.NodeIds.Length);
                foreach (int nodeId in element.NodeIds) writer.Write(nodeId);
            }
            writer.Write(data.Fields.Count);
            foreach (var (metadata, field) in data.Fields)
            {
                writer.Write(metadata.Name);
                writer.Write(metadata.GlobalIncrementId);
                writer.Write(metadata.MethodId);
                writer.Write((int)metadata.StepType);
                writer.Write(metadata.StepId);
                writer.Write(metadata.StepIncrementId);
                writer.Write(metadata.Time);
                var components = field.GetComponentNames();
                writer.Write(components.Length);
                foreach (string component in components)
                {
                    writer.Write(component);
                    float[] values = field.GetComponentValues(component);
                    writer.Write(values.Length);
                    writer.Write(MemoryMarshal.AsBytes(values.AsSpan()));
                }
            }
        }
        checksum.FlushFinalBlock();
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            InputBytes = new FileInfo(path).Length,
            Nodes = data.Mesh.Nodes.Count,
            Elements = data.Mesh.Elements.Count,
            Fields = data.Fields.Count,
            RawFingerprint = Convert.ToHexString(hash.Hash),
            ReadMilliseconds = clock.Elapsed.TotalMilliseconds,
            PeakReadKiB = peakReadKiB
        }));
    }
}
