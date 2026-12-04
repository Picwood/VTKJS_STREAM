using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Runtime;
using System.Text;
using Mustelem.Persistence;

namespace Mustelem.Application;

public sealed record RendererSceneSummary(string SceneId, int Actors, long Points, long Triangles, long SceneRevision = 0);
public sealed record RendererPublicationTimings(double ExportMilliseconds, double UploadMilliseconds,
                                                double SessionMilliseconds, long SceneBytes, double TotalMilliseconds)
{
    public bool ReusedGeometry { get; init; }
    public bool UsedPreparedSurface { get; init; }
}

/// <summary>Owns a private renderer process and its host/session credentials. Browser transport is supplied by a trusted UI adapter.</summary>
public sealed class RendererHost : IAsyncDisposable
{
    private readonly Process _process;
    private readonly HttpClient _client;
    private readonly Task _stdout, _stderr;
    private readonly bool _benchmark;
    private int _disposed;
    private string? _bootstrap;
    private readonly ProjectResultSession _results;
    private readonly string? _scratchRoot;
    internal bool RequiresIndexedResults { get; }
    internal SceneModelSummary? ModelSummary { get; private set; }
    private PublishedResultGeometry? _resultGeometry;
    private sealed record PublishedResultGeometry(RendererSceneSummary Scene, string SourceHash, double Scale,
        ResultField Field, SceneActorNodes[] Actors)
    {
        internal bool MatchesGeometry(ResultField field, double scale) => Scale == scale &&
            (scale == 0 || (Field.Step == field.Step && Field.Increment == field.Increment && Field.Time == field.Time));
    }
    public ResultSessionAccess? ResultAccess => _results.LastAccess;
    public RendererPublicationTimings? LastPublication { get; private set; }
    public Uri Address => _client.BaseAddress!;
    private RendererHost(Process process, HttpClient client, Task stdout, Task stderr, bool benchmark, bool prepareResults,
                         string? scratchRoot, bool requireIndexedResults, string? resultWorker, string? resultCache)
    {
        (_process, _client, _stdout, _stderr, _benchmark) = (process, client, stdout, stderr, benchmark);
        _scratchRoot = scratchRoot;
        RequiresIndexedResults = requireIndexedResults;
        _results = new(scratchRoot, requireIndexedResults, prepareResults: prepareResults, resultWorker: resultWorker,
            workspaceResultCache: requireIndexedResults ? (resultCache ?? "web-results") : null);
    }

    public static Task<RendererHost> StartAsync(string dotnetPath, string serverAssembly,
                                                CancellationToken cancellationToken = default, bool benchmark = false,
                                                bool prepareResults = false, string? resultWorker = null)
        => StartCoreAsync(dotnetPath, serverAssembly, cancellationToken, benchmark, prepareResults, null, false, resultWorker, null);

    internal static Task<RendererHost> StartWorkspaceAsync(string dotnetPath, string serverAssembly, string scratchRoot,
                                                           bool indexedResults, CancellationToken stop,
                                                           string? resultCacheDirectory = null)
        => StartCoreAsync(dotnetPath, serverAssembly, stop, false, false, scratchRoot, indexedResults, null, resultCacheDirectory);

    private static async Task<RendererHost> StartCoreAsync(string dotnetPath, string serverAssembly, CancellationToken cancellationToken,
                                                          bool benchmark, bool prepareResults, string? scratchRoot, bool indexedResults,
                                                          string? resultWorker, string? resultCache)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string server = Path.GetFullPath(serverAssembly);
        if (!File.Exists(server)) throw new FileNotFoundException("Renderer assembly not found.", server);
        var info = new ProcessStartInfo(Path.GetFullPath(dotnetPath))
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(server)!, CreateNoWindow = true
        };
        info.ArgumentList.Add(server);
        string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        info.Environment["MUSTELEM_RENDER_HOST_TOKEN"] = token;
        info.Environment["PREPOMAX_RENDER_HOST_TOKEN"] = token;
        info.Environment.Remove("MUSTELEM_RENDER_PORT");
        info.Environment.Remove("PREPOMAX_RENDER_PORT");
        info.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        info.Environment["DOTNET_ENVIRONMENT"] = "Production";
        info.Environment["DOTNET_HOSTBUILDER__RELOADCONFIGONCHANGE"] = "false";
        var ready = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
        var process = new Process { StartInfo = info };
        var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false, UseCookies = false })
            { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = 16 * 1024 * 1024 };
        try { process.Start(); }
        catch { client.Dispose(); process.Dispose(); throw; }
        async Task DrainAsync(StreamReader reader, bool acceptReady)
        {
            // Fixed buffers bound retained log memory, even for a child emitting no newlines.
            char[] buffer = new char[1024];
            var line = new System.Text.StringBuilder();
            bool overflow = false;
            int count;
            while ((count = await reader.ReadAsync(buffer)) != 0)
                for (int i = 0; i < count; i++)
                {
                    char c = buffer[i];
                    if (c == '\n')
                    {
                        const string prefix = "MUSTELEM_RENDER_READY=";
                        string value = line.ToString().TrimEnd('\r');
                        if (acceptReady && !overflow && value.StartsWith(prefix, StringComparison.Ordinal) &&
                            Uri.TryCreate(value[prefix.Length..], UriKind.Absolute, out var uri) &&
                            uri.Scheme == "http" && uri.Host == "127.0.0.1" && uri.Port > 0 &&
                            uri.AbsolutePath == "/" && uri.Query == "" && uri.Fragment == "" && uri.UserInfo == "")
                            ready.TrySetResult(uri);
                        line.Clear(); overflow = false;
                    }
                    else if (line.Length < 2048) line.Append(c);
                    else overflow = true;
                }
            if (acceptReady) ready.TrySetException(new IOException("Renderer exited before readiness."));
        }
        var host = new RendererHost(process, client, DrainAsync(process.StandardOutput, true), DrainAsync(process.StandardError, false),
                                    benchmark, prepareResults, scratchRoot, indexedResults, resultWorker, resultCache);
        try
        {
            client.BaseAddress = await ready.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
            client.DefaultRequestHeaders.Add("X-Mustelem-Host-Token", token);
            return host;
        }
        catch { await host.DisposeAsync(); throw; }
    }

    public ResultField[] ListResultFields(string projectPath, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed != 0, this);
        return _results.List(projectPath, cancellationToken);
    }

    internal void StoreAcceptedResults(CancellationToken stop) => _results.StoreAcceptedResults(stop);

    public void ClearResultSession()
    {
        ObjectDisposedException.ThrowIf(_disposed != 0, this);
        _results.Clear();
        _resultGeometry = null;
    }

    /// <summary>Call serially, including field listing. Returns only non-secret scene metadata; retains the session internally.</summary>
    public async Task<RendererSceneSummary> PublishAsync(string projectPath, CancellationToken cancellationToken = default,
        ResultField? field = null, double deformationScale = 0, int[]? selectedNodes = null,
        ProjectElementFace[]? selectedFaces = null, bool reuseResultGeometry = false, bool prepareSurface = false,
        PostProcessingState? postProcessing = null, ReopenedStaticProject? resultProjectOverride = null)
    {
        ObjectDisposedException.ThrowIf(_disposed != 0, this);
        LastPublication = null;
        var totalWatch = Stopwatch.StartNew();
        ResultValues? preparedResult = null;
        bool customPost = resultProjectOverride != null || (postProcessing is { IsDefault: false });
        if (customPost && field != null)
        {
            var effectiveProj = resultProjectOverride ?? StaticProjectArchive.Open(projectPath);
            preparedResult = ProjectResults.Values(effectiveProj, field, deformationScale != 0, postProcessing);
        }
        else if (reuseResultGeometry && field != null && selectedNodes is not { Length: > 0 } && selectedFaces is not { Length: > 0 } &&
            _resultGeometry is { } publishedGeometry && publishedGeometry.MatchesGeometry(field, deformationScale))
        {
            preparedResult = _results.Values(projectPath, field, false, cancellationToken, surfaceOnly: true);
            if (publishedGeometry.SourceHash == _results.RetainedSourceHash)
            {
                var updated = await TryPublishScalarsAsync(publishedGeometry, field, preparedResult, totalWatch, cancellationToken);
                if (updated != null) return updated;
            }
            if (deformationScale != 0) preparedResult = null;
        }
        string directory = ProjectScratch.Create(_scratchRoot, "mustelem-scene-");
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (field != null) CompactLargeSceneHeap();
            string scene = Path.Combine(directory, "scene.bin");
            var watch = Stopwatch.StartNew();
            PreparedSurface? surface = null;
            if (prepareSurface && field == null && deformationScale == 0 &&
                selectedNodes is not { Length: > 0 } && selectedFaces is not { Length: > 0 })
                surface = await PreparedSurface.OpenAsync(projectPath, scene, cancellationToken);
            var exported = surface == null ? ProjectScene.ExportCore(projectPath, scene, field, deformationScale,
                selectedNodes, selectedFaces, _results, cancellationToken, preparedResult, directory, postProcessing) : null;
            await using var stream = surface?.Stream ?? File.OpenRead(scene);
            double exportMilliseconds = watch.Elapsed.TotalMilliseconds;
            long sceneBytes = stream.Length - stream.Position;
            if (sceneBytes >= 32L * 1024 * 1024 && surface is not { FromCache: true }) CompactLargeSceneHeap();
            cancellationToken.ThrowIfCancellationRequested();
            watch.Restart();
            _bootstrap = null;
            _resultGeometry = null;
            {
                using var metadata = new MemoryStream();
                using (var writer = new BinaryWriter(metadata, Encoding.UTF8, true))
                {
                    writer.Write("PMXFLD1\0"u8);
                    WriteFieldMetadata(writer, field, exported?.Units);
                }
                using var body = new ByteArrayContent(metadata.ToArray());
                body.Headers.ContentType = new("application/vnd.mustelem.field-metadata-v1");
                using var applied = await _client.PostAsync("api/v1/host/field/metadata", body, cancellationToken);
                applied.EnsureSuccessStatusCode();
            }
            using var content = new StreamContent(stream);
            content.Headers.ContentType = new("application/vnd.mustelem.render-scene-v1");
            using var published = await _client.PostAsync("api/v1/host/scene", content, cancellationToken);
            published.EnsureSuccessStatusCode();
            var summary = await published.Content.ReadFromJsonAsync<RendererSceneSummary>(cancellationToken)
                ?? throw new InvalidDataException("Renderer returned no scene.");
            double uploadMilliseconds = watch.Elapsed.TotalMilliseconds;
            watch.Restart();
            using var session = await _client.PostAsync("api/v1/sessions", null, cancellationToken);
            session.EnsureSuccessStatusCode();
            using var credentials = JsonDocument.Parse(await session.Content.ReadAsStringAsync(cancellationToken));
            _client.DefaultRequestHeaders.Remove("X-Mustelem-Session");
            _client.DefaultRequestHeaders.Add("X-Mustelem-Session", credentials.RootElement.GetProperty("accessToken").GetString());
            using var manifest = await _client.GetAsync("api/v1/scenes/" + Uri.EscapeDataString(summary.SceneId) + "/manifest", cancellationToken);
            manifest.EnsureSuccessStatusCode();
            using var document = JsonDocument.Parse(await manifest.Content.ReadAsStringAsync(cancellationToken));
            if (document.RootElement.GetProperty("actors").GetArrayLength() != summary.Actors ||
                document.RootElement.GetProperty("sceneId").GetString() != summary.SceneId)
                throw new InvalidDataException("Published scene does not match authenticated manifest.");
            _bootstrap = JsonSerializer.Serialize(new
            {
                type = "mustelem.session.bootstrap-v1",
                sessionId = credentials.RootElement.GetProperty("sessionId").GetString(),
                accessToken = credentials.RootElement.GetProperty("accessToken").GetString(),
                sceneId = summary.SceneId
            });
            if (field == null)
            {
                ModelSummary = exported?.Model;
                if (!RequiresIndexedResults) _results.Clear();
            }
            else if (reuseResultGeometry && exported?.ResultActors is { Length: > 0 } actors && _results.RetainedSourceHash is { } hash)
                _resultGeometry = new(summary, hash, deformationScale, field, actors);
            double sessionMilliseconds = watch.Elapsed.TotalMilliseconds;
            if (surface != null) await surface.StoreAsync(cancellationToken);
            LastPublication = new(exportMilliseconds, uploadMilliseconds, sessionMilliseconds, sceneBytes, totalWatch.Elapsed.TotalMilliseconds)
                { UsedPreparedSurface = surface is { FromCache: true } };
            return summary;
        }
        finally { Directory.Delete(directory, true); }
    }

    private async Task<RendererSceneSummary?> TryPublishScalarsAsync(PublishedResultGeometry geometry, ResultField field,
        ResultValues values, Stopwatch totalWatch, CancellationToken stop)
    {
        using var buffer = new MemoryStream(checked(4096 + (int)geometry.Scene.Points * sizeof(float)));
        using (var writer = new BinaryWriter(buffer, Encoding.UTF8, true))
        {
            writer.Write("PMXSCL2\0"u8);
            WriteRendererString(writer, geometry.Scene.SceneId);
            WriteFieldMetadata(writer, field, values.Units);
            writer.Write(geometry.Actors.Length);
            foreach (var actor in geometry.Actors)
            {
                WriteRendererString(writer, actor.Name);
                writer.Write(actor.NodeIds.Length);
                for (int i = 0; i < actor.NodeIds.Length; i++)
                {
                    if ((i & 8191) == 0) stop.ThrowIfCancellationRequested();
                    writer.Write(values.Values[actor.NodeIds[i]]);
                }
            }
        }
        double exportMilliseconds = totalWatch.Elapsed.TotalMilliseconds;
        stop.ThrowIfCancellationRequested();
        using var body = new ByteArrayContent(buffer.GetBuffer(), 0, (int)buffer.Length);
        body.Headers.ContentType = new("application/vnd.mustelem.scalar-update-v2");
        // Resolve the renderer mutation after sending, even if the UI cancels its wait.
        _resultGeometry = null;
        using var response = await _client.PostAsync("api/v1/host/scalars", body, CancellationToken.None);
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnsupportedMediaType or
            HttpStatusCode.NotFound or HttpStatusCode.Unauthorized)
            return null;
        response.EnsureSuccessStatusCode();
        using var result = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var summary = geometry.Scene with { SceneRevision = result.RootElement.GetProperty("sceneRevision").GetInt64() };
        _resultGeometry = geometry with { Scene = summary };
        double elapsed = totalWatch.Elapsed.TotalMilliseconds;
        LastPublication = new(exportMilliseconds, elapsed - exportMilliseconds, 0, buffer.Length, elapsed) { ReusedGeometry = true };
        return summary;
    }

    private static void WriteFieldMetadata(BinaryWriter writer, ResultField? field, string? units)
    {
        WriteRendererString(writer, field == null ? "Mesh geometry" : $"{field.Name} (step {field.Step}, increment {field.Increment})");
        WriteRendererString(writer, field?.Component ?? "none");
        WriteRendererString(writer, units ?? "");
    }

    private static void WriteRendererString(BinaryWriter writer, string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        if (bytes.Length > 1024) throw new InvalidDataException("Scene label exceeds renderer limit.");
        writer.Write(bytes.Length);
        writer.Write(bytes);
    }

    private static void CompactLargeSceneHeap()
    {
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
    }

    /// <summary>Handles a top-level ready message from the trusted WebView adapter.
    /// Source must come from the native navigation event, never from message JSON.
    /// The adapter must recheck navigation and target the same frame when posting.
    /// The callback receives credentials: do not log, persist or use a URL transport.
    /// Serialize calls with publication and navigation on the UI adapter.</summary>
    public bool TryBootstrapBrowser(Uri source, bool isTopLevel, string message, Action<string> postJson)
    {
        ObjectDisposedException.ThrowIf(_disposed != 0, this);
        ArgumentNullException.ThrowIfNull(postJson);
        if (_bootstrap == null || !isTopLevel || !source.IsAbsoluteUri ||
            source.Scheme != Address.Scheme || source.Host != Address.Host || source.Port != Address.Port ||
            source.UserInfo.Length != 0 || source.Fragment.Length != 0 ||
            (source.AbsolutePath != "/" && source.AbsolutePath != "/index.html") ||
            source.Query != BrowserAddress.Query || message.Length > 1024) return false;
        try
        {
            using var document = JsonDocument.Parse(message);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != 1 ||
                !root.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String ||
                (type.GetString() != "mustelem.client.ready-v1" && type.GetString() != "prepomax.client.ready-v1")) return false;
        }
        catch (JsonException) { return false; }
        postJson(_bootstrap);
        return true;
    }

    public Uri BrowserAddress => new(Address, _benchmark ? "?embedded=1&surfaceSelection=1&benchmark=1" : "?embedded=1&surfaceSelection=1");

    /// <summary>Read-only server-to-server access for a web workspace gateway. Serialize with publication.
    /// The caller owns the response and must dispose it after streaming. Credentials stay inside this host.</summary>
    public Task<HttpResponseMessage> ReadSceneAsync(string sceneId, string? resourceId = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed != 0, this);
        string path = "api/v1/scenes/" + Uri.EscapeDataString(sceneId) +
            (resourceId == null ? "/manifest" : "/resources/" + Uri.EscapeDataString(resourceId));
        return _client.GetAsync(path, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _results.Dispose();
        _bootstrap = null;
        _resultGeometry = null;
        try
        {
            if (!_process.HasExited && _client.BaseAddress != null)
            {
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                try { using var response = await _client.PostAsync("api/v1/host/shutdown", null, deadline.Token); }
                catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException) { }
                try { await _process.WaitForExitAsync(deadline.Token); } catch (OperationCanceledException) { }
            }
            if (!_process.HasExited) _process.Kill(entireProcessTree: true);
            await _process.WaitForExitAsync();
            await Task.WhenAll(_stdout, _stderr);
        }
        finally { _client.Dispose(); _process.Dispose(); }
    }
}
