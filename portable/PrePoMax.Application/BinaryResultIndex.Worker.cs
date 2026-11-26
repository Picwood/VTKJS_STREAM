using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Numerics;
using CaeResults;

namespace PrePoMax.Application;

internal sealed partial class BinaryResultIndex
{
    private ResultValues? TryWorkerValues(string executable, ResultField selected, Record stress, Record? vector,
                                          RetainedTopology topology, SurfaceProjection projection, CancellationToken stop)
    {
        var watch = Stopwatch.StartNew();
        long requestBytes = 0, responseBytes = 0;
        bool used = false;
        string? directory = null;
        try
        {
            stop.ThrowIfCancellationRequested();
            // C# owns the authoritative field metadata, including any explicit unit override.
            using var input = File.OpenRead(_payload!);
            FieldData ReadMetadata(Record record)
            {
                input.Position = record.Offset + sizeof(int);
                using var segment = new ReadLimitStream(input, record.Length - sizeof(int), false, stop);
                using var inflater = new DeflateStream(segment, CompressionMode.Decompress);
                using var reader = new IndexReader(inflater);
                return FieldData.ReadFromBinaryReader(reader, _header.BinaryVersion)
                    ?? throw new InvalidDataException("Missing indexed field metadata.");
            }
            var data = ReadMetadata(stress);
            if (!data.Valid || (vector != null && !ReadMetadata(vector).Valid)) return null;
            data.Component = selected.Component;
            string units = topology.FieldView.GetFieldUnitAbbreviation(data);

            directory = ProjectScratch.Create(_directory, "worker-");
            string map = Path.Combine(directory, "surface.bin"), output = Path.Combine(directory, "values.bin");
            WriteSurfaceMap(map, selected, projection, stop);
            requestBytes = new FileInfo(map).Length;
            var start = new ProcessStartInfo(executable)
            {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
                CreateNoWindow = true, WorkingDirectory = directory
            };
            foreach (string argument in new[] { "--project", _payload!, map, output, stress.Offset.ToString(CultureInfo.InvariantCulture),
                                                (vector?.Offset ?? 0).ToString(CultureInfo.InvariantCulture) })
                start.ArgumentList.Add(argument);
            if (!RunWorker(start, stop)) return null;

            using var response = new BinaryReader(new FileStream(output, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024));
            int nodes = projection.NodeIds.Length;
            responseBytes = response.BaseStream.Length;
            if (responseBytes != 12L + nodes * (vector == null ? 8L : 20L) ||
                !response.ReadBytes(8).AsSpan().SequenceEqual("PMXVAL1\0"u8) || response.ReadInt32() != nodes)
                return null;
            var values = new Dictionary<int, float>(nodes);
            var vectors = vector == null ? null : new Dictionary<int, Vector3>(nodes);
            for (int i = 0; i < nodes; i++)
            {
                if ((i & 4095) == 0) stop.ThrowIfCancellationRequested();
                int id = response.ReadInt32();
                float mises = response.ReadSingle();
                if (id != projection.NodeIds[i] || !float.IsFinite(mises)) return null;
                values.Add(id, mises);
                if (vectors != null)
                {
                    var delta = new Vector3(response.ReadSingle(), response.ReadSingle(), response.ReadSingle());
                    if (!float.IsFinite(delta.X) || !float.IsFinite(delta.Y) || !float.IsFinite(delta.Z)) return null;
                    vectors.Add(id, delta);
                }
            }
            stop.ThrowIfCancellationRequested();
            used = true;
            return new(values, units, vectors, topology.Scene);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or Win32Exception)
        {
            stop.ThrowIfCancellationRequested();
            return null;
        }
        finally
        {
            if (directory != null) Directory.Delete(directory, recursive: true);
            LastWorkerAccess = new(used, requestBytes, responseBytes, watch.Elapsed.TotalMilliseconds);
        }
    }

    private static bool RunWorker(ProcessStartInfo start, CancellationToken stop)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        using var process = Process.Start(start) ?? throw new IOException("The result worker could not start.");
        var output = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null, deadline.Token);
        var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null, deadline.Token);
        try
        {
            process.WaitForExitAsync(deadline.Token).GetAwaiter().GetResult();
            Task.WhenAll(output, errors).GetAwaiter().GetResult();
            return process.ExitCode == 0;
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested) { return false; }
        finally
        {
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
                process.WaitForExit();
            }
            try { Task.WhenAll(output, errors).GetAwaiter().GetResult(); }
            catch (OperationCanceledException) { }
        }
    }

    private static void WriteSurfaceMap(string path, ResultField field, SurfaceProjection projection, CancellationToken stop)
    {
        using var writer = new BinaryWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024));
        writer.Write("PMXPIL1\0"u8);
        writer.Write(field.Step);
        writer.Write(field.Increment);
        writer.Write(BitConverter.SingleToUInt32Bits(field.Time));
        writer.Write(projection.RequiredValueCount);
        writer.Write(projection.NodeIds.Length);
        for (int i = 0; i < projection.NodeIds.Length; i++)
        {
            if ((i & 4095) == 0) stop.ThrowIfCancellationRequested();
            writer.Write(projection.NodeIds[i]);
            writer.Write(projection.Indexes[i]);
        }
    }
}
