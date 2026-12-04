using System.Text;
using CaeGlobals;
using CaeMesh;
using CaeResults;
using Mustelem.Persistence;

namespace Mustelem.Application;

internal sealed partial class BinaryResultIndex
{
    private static readonly byte[] PreparedFormat =
    [
        .. "PMXRES1\0"u8,
        .. typeof(BinaryResultIndex).Module.ModuleVersionId.ToByteArray(),
        .. typeof(ResultPayload).Module.ModuleVersionId.ToByteArray(),
        .. typeof(FeResults).Module.ModuleVersionId.ToByteArray(),
        .. typeof(FeMesh).Module.ModuleVersionId.ToByteArray(),
        .. typeof(UnitSystem).Module.ModuleVersionId.ToByteArray()
    ];
    private const int DigestBytes = 32;
    private const int FileBufferBytes = 128 * 1024;
    private const long MaxPayload = ResultPayload.MaxBytes + 4L * 1024 * 1024;
    private const long MaxDescription = ProjectResultSession.DefaultRetentionBudgetBytes;
    private static int PreparedHeaderBytes => PreparedFormat.Length + 2 * DigestBytes;

    internal static BinaryResultIndex? TryOpenPrepared(string directory, string identity, long budget,
                                                       CancellationToken stop)
    {
        string path = Path.Combine(directory, "results.bin");
        FileStream? input = null;
        try
        {
            if (new FileInfo(path).LinkTarget != null) return null;
            input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, FileBufferBytes);
            long bodyBytes = input.Length - PreparedHeaderBytes;
            if (bodyBytes is <= sizeof(long) or > MaxPayload + MaxDescription + sizeof(long)) return null;
            byte[] header = new byte[PreparedHeaderBytes];
            input.ReadExactly(header);
            if (!header.AsSpan(0, PreparedFormat.Length).SequenceEqual(PreparedFormat) ||
                !header.AsSpan(PreparedFormat.Length, DigestBytes).SequenceEqual(Convert.FromHexString(identity))) return null;
            string digest = ProjectResultSession.CopyAndHash(input, null, stop);
            if (digest != Convert.ToHexString(header.AsSpan(PreparedFormat.Length + DigestBytes))) return null;

            input.Position = PreparedHeaderBytes;
            using var reader = new IndexReader(input);
            long payloadLength = reader.ReadInt64();
            long descriptionLength = bodyBytes - sizeof(long) - payloadLength;
            if (payloadLength is < 32 or > MaxPayload || descriptionLength is <= 0 or > MaxDescription) return null;
            long payloadStart = input.Position;
            var payloadHeader = ResultPayload.ReadHeader(input, payloadLength);
            if (payloadHeader.BinaryVersion != 2_005_001 || payloadHeader.ResultNames.Length != 1) return null;
            long binaryStart = input.Position - payloadStart;
            input.Position = payloadStart + payloadLength;

            var unitType = (UnitSystemType)reader.ReadInt32();
            if (!Enum.IsDefined(unitType)) return null;
            var units = new UnitSystem(unitType);
            long prefixLength = reader.ReadInt64();
            long historyStart = reader.ReadInt64();
            if (prefixLength is <= 0 || prefixLength > payloadLength - binaryStart ||
                historyStart < binaryStart + prefixLength + 8 || historyStart > payloadLength - sizeof(int)) return null;
            var records = ReadPreparedRecords(reader, binaryStart + prefixLength + 8, historyStart, budget, stop);
            var index = new BinaryResultIndex(null, payloadHeader, units, binaryStart, prefixLength, historyStart, records, input, payloadStart);
            index._topology = ReadPreparedTopology(reader, units, budget - index.MetadataBytes, stop);
            if (input.Position != input.Length) return null;
            stop.ThrowIfCancellationRequested();
            input = null; // The index owns the verified inode across cache replacement.
            return index;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException) { return null; }
        finally { input?.Dispose(); }
    }

    internal void TryStorePrepared(string directory, string identity, CancellationToken stop)
    {
        if (_topology is not { Projection: { } projection } topology || _payload == null ||
            MetadataBytes + topology.EstimatedBytes > MaxDescription ||
            topology.FieldView.IndexedNodeLookup is not { } lookup || topology.Scene.Parts.Length is < 1 or > 512)
            return;
        const string destination = "results.bin";
        string pending = Path.Combine(directory, "results.pending");
        string lockPath = Path.Combine(directory, "writer.lock");
        try
        {
            if (new FileInfo(lockPath).LinkTarget != null) return;
            using var writerLock = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            try
            {
                File.Delete(pending);
                using (var payload = File.OpenRead(_payload))
                using (var output = new FileStream(pending, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, FileBufferBytes))
                using (var writer = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true))
                {
                    writer.Write(PreparedFormat);
                    writer.Write(Convert.FromHexString(identity));
                    writer.Write(new byte[DigestBytes]);
                    writer.Write(payload.Length);
                    Copy(payload, output, 0, payload.Length, stop);
                    long descriptionStart = output.Position;
                    WritePreparedDescription(writer, topology.Scene, projection, lookup, stop);
                    if (output.Position - descriptionStart > MaxDescription) return;
                    output.Position = PreparedHeaderBytes;
                    string digest = ProjectResultSession.CopyAndHash(output, null, stop);
                    output.Position = PreparedHeaderBytes - DigestBytes;
                    writer.Write(Convert.FromHexString(digest));
                }
                stop.ThrowIfCancellationRequested();
                File.Move(pending, Path.Combine(directory, destination), overwrite: true);
            }
            finally { File.Delete(pending); }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            // Result access can continue with the verified session index.
        }
    }

    private void WritePreparedDescription(BinaryWriter writer, SceneTopology scene, SurfaceProjection projection,
                                          IReadOnlyDictionary<int, int> lookup, CancellationToken stop)
    {
        writer.Write((int)_units.UnitSystemType);
        writer.Write(_prefixLength);
        writer.Write(_historyStart);
        writer.Write(_records.Length);
        foreach (var record in _records)
        {
            stop.ThrowIfCancellationRequested();
            writer.Write(record.Offset);
            writer.Write(record.Length);
            writer.Write(record.ValueCount);
            writer.Write(record.CanProject);
            writer.Write(record.Selections.Length);
            foreach (var field in record.Selections)
            {
                writer.Write(field.Name); writer.Write(field.Component);
                writer.Write(field.Step); writer.Write(field.Increment); writer.Write(field.Time);
            }
        }
        writer.Write(scene.Nodes.Count);
        int written = 0;
        foreach (var (id, node) in scene.Nodes)
        {
            if ((written++ & 4095) == 0) stop.ThrowIfCancellationRequested();
            writer.Write(id); writer.Write(lookup[id]); writer.Write(node.X); writer.Write(node.Y); writer.Write(node.Z);
        }
        writer.Write(scene.Parts.Length);
        foreach (var part in scene.Parts)
        {
            writer.Write(part.Name);
            writer.Write(part.Cells.Length);
            if (part.Cells.Length == 0 || part.CellIds.Length != part.Cells.Length)
                throw new InvalidDataException("Invalid prepared result part.");
            for (int i = 0; i < part.Cells.Length; i++)
            {
                if ((i & 4095) == 0) stop.ThrowIfCancellationRequested();
                var cell = part.Cells[i];
                if (cell?.Length is not (3 or 4 or 6 or 8))
                    throw new InvalidDataException("Unsupported prepared result cell.");
                writer.Write(part.CellIds[i]);
                writer.Write((byte)cell.Length);
                foreach (int id in cell) writer.Write(id);
            }
        }
        writer.Write(projection.NodeIds.Length);
        for (int i = 0; i < projection.NodeIds.Length; i++)
        {
            if ((i & 4095) == 0) stop.ThrowIfCancellationRequested();
            writer.Write(projection.NodeIds[i]); writer.Write(projection.Indexes[i]);
        }
    }

    private static Record[] ReadPreparedRecords(IndexReader reader, long nextOffset, long historyStart, long budget,
                                                CancellationToken stop)
    {
        int count = ReadPreparedCount(reader, 100_000, 21);
        long estimated = 4096L + count * 128L;
        RequireBudget(estimated, budget);
        var records = new Record[count];
        for (int i = 0; i < count; i++)
        {
            stop.ThrowIfCancellationRequested();
            long offset = reader.ReadInt64();
            int length = reader.ReadInt32();
            int values = reader.ReadInt32();
            bool projectable = reader.ReadBoolean();
            int components = reader.ReadInt32();
            if (offset != nextOffset || length is <= 4 or > 512 * 1024 * 1024 + 4 ||
                length > historyStart - offset || values is < 0 or > 100_000_000 || components is < 0 or > 1030)
                throw new InvalidDataException("Invalid prepared result field record.");
            var selections = new ResultField[components];
            for (int c = 0; c < components; c++)
            {
                string name = reader.ReadString(), component = reader.ReadString();
                selections[c] = new(name, component, reader.ReadInt32(), reader.ReadInt32(), reader.ReadSingle());
                estimated += 128L + 2L * (name.Length + component.Length);
                RequireBudget(estimated, budget);
            }
            records[i] = new(offset, length, selections, values, projectable);
            nextOffset += length;
        }
        if (nextOffset != historyStart) throw new InvalidDataException("Invalid prepared result offsets.");
        return records;
    }

    private static RetainedTopology ReadPreparedTopology(IndexReader reader, UnitSystem units, long budget, CancellationToken stop)
    {
        int nodeCount = ReadPreparedCount(reader, 10_000_000, 32);
        RequireBudget(4096L + 88L * nodeCount, budget);
        var nodes = new Dictionary<int, FeNode>(nodeCount);
        var lookup = new Dictionary<int, int>(nodeCount);
        long estimated = 4096L + 64L * nodes.EnsureCapacity(0) + 24L * lookup.EnsureCapacity(0) + 64;
        RequireBudget(estimated, budget);
        int requiredValues = 0;
        for (int i = 0; i < nodeCount; i++)
        {
            if ((i & 4095) == 0) stop.ThrowIfCancellationRequested();
            int id = reader.ReadInt32(), offset = reader.ReadInt32();
            var node = new FeNode(id, reader.ReadDouble(), reader.ReadDouble(), reader.ReadDouble());
            if (id <= 0 || offset < 0 || offset >= nodeCount || !nodes.TryAdd(id, node))
                throw new InvalidDataException("Invalid prepared result node.");
            lookup.Add(id, offset);
            requiredValues = Math.Max(requiredValues, offset + 1);
        }
        var parts = new ScenePart[ReadPreparedCount(reader, 512, 5)];
        for (int p = 0; p < parts.Length; p++)
        {
            string name = reader.ReadString();
            int count = ReadPreparedCount(reader, 10_000_000, 17);
            estimated += 192L + name.Length * 2L + count * 56L;
            RequireBudget(estimated, budget);
            var cells = new int[count][];
            var cellIds = new int[count];
            for (int i = 0; i < count; i++)
            {
                if ((i & 4095) == 0) stop.ThrowIfCancellationRequested();
                cellIds[i] = reader.ReadInt32();
                int size = reader.ReadByte();
                if (size is not (3 or 4 or 6 or 8)) throw new InvalidDataException("Invalid prepared result cell.");
                estimated += (size - 3) * 4L;
                RequireBudget(estimated, budget);
                var cell = cells[i] = new int[size];
                for (int n = 0; n < size; n++) cell[n] = reader.ReadInt32();
            }
            parts[p] = new(name, cells, cellIds);
        }
        int surfaceCount = ReadPreparedCount(reader, nodeCount, 8);
        estimated += SurfaceProjection.EstimateBytes(surfaceCount);
        RequireBudget(estimated, budget);
        int[] ids = new int[surfaceCount], indexes = new int[surfaceCount];
        var projection = new SurfaceProjection(ids, indexes, requiredValues);
        int previous = -1;
        for (int i = 0; i < ids.Length; i++)
        {
            if ((i & 4095) == 0) stop.ThrowIfCancellationRequested();
            ids[i] = reader.ReadInt32(); indexes[i] = reader.ReadInt32();
            if (!lookup.TryGetValue(ids[i], out int offset) || indexes[i] != offset || offset < previous)
                throw new InvalidDataException("Invalid prepared result surface mapping.");
            previous = offset;
        }
        var view = FeResults.CreateIndexedFieldView("", units, nodes, lookup);
        return new(view, new SceneTopology(nodes, parts), estimated, projection);
    }

    private static int ReadPreparedCount(IndexReader reader, int maximum, int minimumBytes)
    {
        int count = reader.ReadInt32();
        if (count < 1 || count > maximum || (long)count * minimumBytes > reader.BaseStream.Length - reader.BaseStream.Position)
            throw new InvalidDataException("Invalid prepared result count.");
        return count;
    }

    private static void RequireBudget(long bytes, long budget)
    {
        if (bytes > budget) throw new InvalidDataException("Prepared results exceed the session budget.");
    }
}
