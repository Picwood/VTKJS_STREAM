using System.Diagnostics;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using CaeGlobals;
using CaeResults;
using Mustelem.Persistence;

namespace Mustelem.Application;

/// <summary>
/// Index of a verified, privately owned PMA-v4 payload. Only the known 2.5.1 static-real
/// layout is indexed. Cold opening validates mesh/history with the production reader and
/// scans every field record. When admitted, the result surface and node lookup can be reused
/// while reading only the requested field records directly from the private payload.
/// </summary>
internal sealed partial class BinaryResultIndex : IDisposable
{
    private sealed record Record(long Offset, int Length, ResultField[] Selections, int ValueCount, bool CanProject);
    private sealed record RetainedTopology(FeResults FieldView, SceneTopology Scene, long EstimatedBytes,
                                           SurfaceProjection? Projection);
    private sealed record SurfaceProjection(int[] NodeIds, int[] Indexes, int RequiredValueCount)
    {
        internal long EstimatedBytes => EstimateBytes(NodeIds.Length);
        internal static long EstimateBytes(int count) => 128L + 2L * sizeof(int) * count;
    }
    private sealed class UnsupportedIndex : Exception { }
    private readonly string? _directory, _payload;
    private readonly FileStream? _prepared;
    private readonly long _payloadStart;
    private readonly ResultPayloadHeader _header;
    private readonly UnitSystem _units;
    private readonly long _binaryStart, _prefixLength, _historyStart;
    private readonly Record[] _records;
    private RetainedTopology? _topology;
    internal ResultField[] Fields { get; }
    internal int RecordCount => _records.Length;
    // Conservative metadata accounting, separate from transient mesh/decoder allocation.
    internal long MetadataBytes { get; }
    internal long TopologyBytes => _topology?.EstimatedBytes ?? 0;
    internal bool IsPrepared => _prepared != null;
    internal ResultWorkerAccess? LastWorkerAccess { get; private set; }

    private BinaryResultIndex(string? directory, ResultPayloadHeader header, UnitSystem units,
                              long binaryStart, long prefixLength, long historyStart, Record[] records,
                              FileStream? prepared = null, long payloadStart = 0)
    {
        _directory = directory; _payload = directory == null ? null : Path.Combine(directory, "results.bin");
        _prepared = prepared; _payloadStart = payloadStart;
        _header = header; _units = units; _binaryStart = binaryStart;
        _prefixLength = prefixLength; _historyStart = historyStart; _records = records;
        Fields = records.SelectMany(r => r.Selections).ToArray();
        MetadataBytes = 4096L + records.Length * 128L + Fields.Sum(f => 128L + 2L * (f.Name.Length + f.Component.Length));
    }

    internal static BinaryResultIndex? TryOpen(string archive, long retentionBudget, CancellationToken stop,
                                               out ResultLoadTimings timings, string? scratchRoot = null)
    {
        timings = new(0, 0);
        if (!AnalysisArchive.Describe(archive).Payloads.Contains("results.bin", StringComparer.Ordinal)) return null;
        string directory = ProjectScratch.Create(scratchRoot, "mustelem-result-index-");
        bool keep = false;
        var watch = Stopwatch.StartNew();
        double archiveMilliseconds = 0;
        try
        {
            using var metadata = new MemoryStream();
            string payload = Path.Combine(directory, "results.bin");
            using (var output = File.Create(payload))
                AnalysisArchive.CopyPayloads(archive, new Dictionary<string, Stream>
                    { ["model.json"] = metadata, ["results.bin"] = output }, stop);
            var units = StaticModelMetadata.ReadUnitSystem(metadata.ToArray());
            archiveMilliseconds = watch.Elapsed.TotalMilliseconds;
            watch.Restart();
            using var input = File.OpenRead(payload);
            var header = ResultPayload.ReadHeader(input, input.Length);
            if (header.BinaryVersion != 2_005_001 || header.ResultNames.Length != 1) return null;
            long binaryStart = input.Position;
            if (Tools.ReadIntFromFileStream(input) != 1 ||
                !string.Equals(Tools.ReadStringFromFileStream(input), header.ResultNames[0], StringComparison.OrdinalIgnoreCase) ||
                Tools.ReadIntFromFileStream(input) != 1)
                throw new InvalidDataException("Invalid indexed result collection.");
            int meshBytes = ReadBlockLength(input);
            input.Position += meshBytes;
            long prefixLength = input.Position - binaryStart;
            var records = ScanRecords(input, header.BinaryVersion, stop);
            long historyStart = input.Position;
            var index = new BinaryResultIndex(directory, header, units, binaryStart, prefixLength, historyStart, records);
            // Validate the full mesh and history once with the existing version-aware reader.
            var verified = index.ReadSlice([], includeHistory: true, stop);
            if (index.MetadataBytes < retentionBudget)
            {
                var scene = new SceneTopology(verified.Mesh);
                long bytes = scene.EstimateBytes() + verified.IndexedNodeLookupBytes;
                long available = retentionBudget - index.MetadataBytes;
                if (bytes <= available)
                {
                    var projection = records.Any(record => record.CanProject)
                        ? CreateProjection(verified, scene, available - bytes, stop) : null;
                    index._topology = new(verified.CreateIndexedFieldView(), scene,
                        bytes + (projection?.EstimatedBytes ?? 0), projection);
                }
            }
            stop.ThrowIfCancellationRequested();
            keep = true;
            return index;
        }
        catch (UnsupportedIndex) { return null; }
        finally
        {
            timings = new(archiveMilliseconds, watch.Elapsed.TotalMilliseconds);
            if (!keep) Directory.Delete(directory, recursive: true);
        }
    }

    private static Record[] ScanRecords(FileStream input, int version, CancellationToken stop,
                                        Action<Record, FieldData, string[]>? observe = null)
    {
        int state = Tools.ReadIntFromFileStream(input);
        if (state is not (-1 or 1)) throw new InvalidDataException("Invalid indexed field state.");
        int count = state == 1 ? Tools.ReadIntFromFileStream(input) : 0;
        if (count is < 0 or > 100_000) throw new InvalidDataException("Invalid indexed field count.");
        var records = new List<Record>();
        var hashes = new HashSet<string>(StringComparer.Ordinal);
        long metadataBytes = 4096;
        var scratch = new byte[64 * 1024];
        for (int i = 0; i < count; i++)
        {
            stop.ThrowIfCancellationRequested();
            long offset = input.Position;
            int compressed = ReadBlockLength(input);
            using var segment = new ReadLimitStream(input, compressed, false, stop);
            using var inflater = new DeflateStream(segment, CompressionMode.Decompress, leaveOpen: true);
            using var bounded = new ReadLimitStream(inflater, 1024L * 1024 * 1024, true, stop);
            using var reader = new IndexReader(bounded);
            var data = FieldData.ReadFromBinaryReader(reader, version)
                ?? throw new InvalidDataException("Missing indexed field metadata.");
            var field = ReadField(reader, scratch, null, out int valueCount, out bool canProject);
            if (reader.BaseStream.ReadByte() != -1) throw new InvalidDataException("Trailing indexed field data.");
            // No projection of complex or deferred-computation semantics into a static index.
            if (data.StepType != StepTypeEnum.Static || data.StepId < 1 || data.StepIncrementId < 1 ||
                data.Name != field.Name || field.Complex || field.DataState != DataStateEnum.OK ||
                FeResults.ComplexFieldNames.Any(names => names.Skip(1).Contains(data.Name, StringComparer.OrdinalIgnoreCase)))
                throw new UnsupportedIndex();
            if (!hashes.Add(data.GetHashKey())) throw new InvalidDataException("Duplicate indexed result field.");
            string[]? rawComponents = observe == null ? null : field.GetComponentNames();
            field.ComputeInvariants(); // one dummy value: production component ordering, no engineering data
            var selections = field.GetComponentNames().Select(c =>
                new ResultField(data.Name, c, data.StepId, data.StepIncrementId, data.Time)).ToArray();
            metadataBytes += 128 + selections.Sum(f => 128L + 2L * (f.Name.Length + f.Component.Length));
            if (metadataBytes > 128L * 1024 * 1024) throw new UnsupportedIndex();
            records.Add(new(offset, checked(compressed + 4), selections, valueCount, canProject));
            observe?.Invoke(records[^1], data, rawComponents!);
            input.Position = offset + 4L + compressed;
        }
        return records.ToArray();
    }

    internal ResultValues Values(ResultField selected, bool displacement, bool surfaceOnly, CancellationToken stop,
                                 out int decodedRecords, out int projectedNodes, string? worker = null)
    {
        LastWorkerAccess = null;
        if (!Fields.Contains(selected)) throw new InvalidDataException("Unknown static result field or frame.");
        var selectedRecords = _records.Where(r => r.Selections.Contains(selected)).ToList();
        if (displacement)
        {
            var required = new[] { "U1", "U2", "U3" }.Select(c => new ResultField("DISP", c, selected.Step, selected.Increment, selected.Time)).ToArray();
            var vector = _records.SingleOrDefault(r => required.All(r.Selections.Contains))
                ?? throw new InvalidDataException("Selected frame has no complete displacement vector.");
            if (!selectedRecords.Contains(vector)) selectedRecords.Add(vector);
        }
        // Preserve source field order, including when DISP precedes STRESS.
        var records = _records.Where(selectedRecords.Contains).ToArray();
        var projection = surfaceOnly && _topology?.Projection is { } surface &&
            records.All(record => record.CanProject && record.ValueCount >= surface.RequiredValueCount) ? surface : null;
        if (worker != null && _payload != null && projection != null && _topology is { } retained &&
            selected is { Name: "STRESS", Component: "MISES" } &&
            TryWorkerValues(worker, selected, selectedRecords[0], displacement ? selectedRecords[^1] : null,
                            retained, projection, stop) is { } offloaded)
        {
            decodedRecords = records.Length;
            projectedNodes = projection.NodeIds.Length;
            return offloaded;
        }
        var result = _topology is { } topology ? ReadFields(topology.FieldView, records, projection, stop)
            : ReadSlice(records, includeHistory: false, stop);
        stop.ThrowIfCancellationRequested();
        var values = ProjectResults.Values(result, selected, displacement, _topology?.Scene, projection?.NodeIds);
        stop.ThrowIfCancellationRequested();
        decodedRecords = records.Length;
        projectedNodes = projection?.NodeIds.Length ?? 0;
        return values;
    }

    private FeResults ReadFields(FeResults fieldView, Record[] records, SurfaceProjection? projection, CancellationToken stop)
    {
        var results = fieldView.CreateIndexedFieldView();
        using var local = _prepared == null ? File.OpenRead(_payload!) : null;
        var input = _prepared ?? local!;
        using var buffer = projection == null ? new MemoryStream() : null;
        byte[] scratch = projection == null ? [] : new byte[64 * 1024];
        foreach (var record in records)
        {
            stop.ThrowIfCancellationRequested();
            var (data, field) = ReadRecord(input, _payloadStart, record, _header.BinaryVersion, projection, buffer, scratch, stop);
            field.ComputeInvariants();
            results.AddField(data, field);
        }
        results.PrepareComplexResults();
        return results;
    }

    private static (FieldData Data, Field Field) ReadRecord(FileStream input, long payloadStart, Record record, int version,
                                                            SurfaceProjection? projection, MemoryStream? buffer, byte[] scratch,
                                                            CancellationToken stop)
    {
        input.Position = payloadStart + record.Offset + sizeof(int);
        using var segment = new ReadLimitStream(input, record.Length - sizeof(int), false, stop);
        using var inflater = new DeflateStream(segment, CompressionMode.Decompress, leaveOpen: true);
        using var bounded = new ReadLimitStream(inflater, 1024L * 1024 * 1024, true, stop);
        if (buffer != null)
        {
            buffer.SetLength(0);
            bounded.CopyTo(buffer);
            buffer.Position = 0;
        }
        using var reader = new IndexReader((Stream?)buffer ?? bounded);
        var data = FieldData.ReadFromBinaryReader(reader, version)
            ?? throw new InvalidDataException("Missing indexed field metadata.");
        var field = (projection == null ? Field.ReadFromBinaryReader(reader, version)
            : ReadField(reader, scratch, projection, out _, out _))
            ?? throw new InvalidDataException("Missing indexed field.");
        if (reader.BaseStream.ReadByte() != -1) throw new InvalidDataException("Trailing indexed field data.");
        return (data, field);
    }

    private FeResults ReadSlice(Record[] records, bool includeHistory, CancellationToken stop)
    {
        string slice = Path.Combine(_directory!, "selection-" + Guid.NewGuid().ToString("N") + ".bin");
        try
        {
            using (var source = File.OpenRead(_payload!))
            using (var output = File.Create(slice))
            {
                Copy(source, output, _binaryStart, _prefixLength, stop);
                Tools.WriteIntToFileStream(output, 1);
                Tools.WriteIntToFileStream(output, records.Length);
                foreach (var record in records) Copy(source, output, record.Offset, record.Length, stop);
                if (includeHistory) Copy(source, output, _historyStart, source.Length - _historyStart, stop);
                else Tools.WriteIntToFileStream(output, -1);
            }
            stop.ThrowIfCancellationRequested();
            return ProjectResults.ReadBinaryCollection(slice, _header, _units);
        }
        finally { if (File.Exists(slice)) File.Delete(slice); }
    }

    private static int ReadBlockLength(FileStream input)
    {
        int length = Tools.ReadIntFromFileStream(input);
        if (length is <= 0 or > 512 * 1024 * 1024 || length > input.Length - input.Position)
            throw new InvalidDataException("Invalid indexed compressed block length.");
        return length;
    }

    // The indexed format is version-pinned. The catalog uses dummy components
    // and validates whether future reads can evaluate just the visible nodes.
    private static Field ReadField(BinaryReader reader, byte[] scratch, SurfaceProjection? projection,
                                   out int valueCount, out bool canProject)
    {
        if (reader.ReadInt32() != 1) throw new InvalidDataException("Missing indexed field.");
        var field = new Field(reader.ReadString());
        int state = reader.ReadInt32();
        if (state is not (0 or 1)) throw new InvalidDataException("Invalid indexed component state.");
        int count = state == 1 ? reader.ReadInt32() : 0;
        if (count is < 0 or > 1024) throw new InvalidDataException("Invalid indexed component count.");
        valueCount = 0;
        canProject = BitConverter.IsLittleEndian;
        for (int i = 0; i < count; i++)
        {
            string name = reader.ReadString();
            bool invariant = reader.ReadBoolean();
            int values = reader.ReadInt32();
            if (values is < 0 or > 100_000_000) throw new InvalidDataException("Invalid indexed component value count.");
            if (i > 0 && valueCount != values) throw new UnsupportedIndex();
            valueCount = values;
            float[] stored = projection == null ? (values == 0 ? [] : [0f]) : new float[projection.NodeIds.Length];
            int selected = 0;
            for (int start = 0; start < values;)
            {
                int length = Math.Min(values - start, scratch.Length / sizeof(float));
                var bytes = scratch.AsSpan(0, length * sizeof(float));
                reader.BaseStream.ReadExactly(bytes);
                var block = MemoryMarshal.Cast<byte, float>(bytes);
                int end = start + length;
                if (projection != null)
                {
                    while (selected < stored.Length && projection.Indexes[selected] < end)
                    {
                        stored[selected] = block[projection.Indexes[selected] - start];
                        selected++;
                    }
                }
                else if (canProject && !WithinProjectionRange(block)) canProject = false;
                start = end;
            }
            if (projection != null && selected != stored.Length)
                throw new InvalidDataException("Field has missing surface node values.");
            if (field.ContainsComponent(name)) throw new InvalidDataException("Duplicate indexed component.");
            field.AddComponent(name, stored, invariant);
        }
        field.Complex = reader.ReadBoolean();
        field.DataState = (DataStateEnum)reader.ReadInt32();
        field.Active = reader.ReadBoolean(); field.Visible = reader.ReadBoolean();
        field.Valid = reader.ReadBoolean(); field.Internal = reader.ReadBoolean();
        return field;
    }

    private static bool WithinProjectionRange(ReadOnlySpan<float> values)
    {
        // Bound raw values so the production vector/tensor invariants remain
        // finite even at interior nodes. Unusual inputs use the full validator.
        const float maxMagnitude = 1e15f;
        var limit = new Vector<float>(maxMagnitude);
        while (values.Length >= Vector<float>.Count)
        {
            if (!Vector.LessThanOrEqualAll(Vector.Abs(new Vector<float>(values)), limit)) return false;
            values = values[Vector<float>.Count..];
        }
        foreach (float value in values)
            if (!(MathF.Abs(value) <= maxMagnitude)) return false;
        return true;
    }

    private static SurfaceProjection? CreateProjection(FeResults results, SceneTopology scene, long budget,
                                                       CancellationToken stop)
    {
        if (results.IndexedNodeLookup is not { } lookup) return null;
        var surface = new HashSet<int>();
        foreach (var part in scene.Parts)
        {
            foreach (var cell in part.Cells)
            {
                stop.ThrowIfCancellationRequested();
                if (cell != null) surface.UnionWith(cell);
                if (SurfaceProjection.EstimateBytes(surface.Count) > budget) return null;
            }
        }
        if (surface.Count == 0) return null;
        int required = 0;
        foreach (int id in scene.Nodes.Keys)
        {
            stop.ThrowIfCancellationRequested();
            if (!lookup.TryGetValue(id, out int index)) return null;
            required = Math.Max(required, index + 1);
        }
        int[] nodeIds = surface.ToArray();
        int[] indexes = new int[nodeIds.Length];
        for (int i = 0; i < nodeIds.Length; i++)
            if (!lookup.TryGetValue(nodeIds[i], out indexes[i]) || !scene.Nodes.ContainsKey(nodeIds[i])) return null;
        Array.Sort(indexes, nodeIds);
        stop.ThrowIfCancellationRequested();
        return new(nodeIds, indexes, required);
    }

    private static void Copy(FileStream source, Stream destination, long offset, long count, CancellationToken stop)
    {
        source.Position = offset;
        byte[] buffer = new byte[128 * 1024];
        while (count > 0)
        {
            stop.ThrowIfCancellationRequested();
            int read = source.Read(buffer, 0, (int)Math.Min(count, buffer.Length));
            if (read == 0) throw new EndOfStreamException("Truncated indexed result payload.");
            destination.Write(buffer, 0, read); count -= read;
        }
    }

    public void Dispose()
    {
        _topology = null;
        _prepared?.Dispose();
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }

    private sealed class IndexReader(Stream stream) : BinaryReader(stream, Encoding.UTF8, leaveOpen: true)
    {
        public override string ReadString()
        {
            int bytes = Read7BitEncodedInt();
            if (bytes is < 0 or > 4096) throw new InvalidDataException("Indexed result name exceeds limit.");
            byte[] data = new byte[bytes]; BaseStream.ReadExactly(data);
            return Encoding.UTF8.GetString(data);
        }
    }

    private sealed class ReadLimitStream(Stream source, long limit, bool checkOverflow, CancellationToken stop) : Stream
    {
        private long _read;
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            stop.ThrowIfCancellationRequested();
            if (buffer.Length == 0) return 0;
            if (_read == limit)
            {
                if (checkOverflow && source.ReadByte() != -1) throw new InvalidDataException("Indexed block exceeds inflation limit.");
                return 0;
            }
            int read = source.Read(buffer[..(int)Math.Min(buffer.Length, limit - _read)]);
            _read += read; return read;
        }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => _read; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
