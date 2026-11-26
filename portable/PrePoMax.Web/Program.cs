using System.IO.Compression;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.FileProviders;
using PrePoMax.Application;
using PrePoMax.Persistence;
using PrePoMax.Web;

// Avoid consuming per-user Linux inotify instances for unused appsettings hot-reload watchers.
Environment.SetEnvironmentVariable("DOTNET_HOSTBUILDER__RELOADCONFIGONCHANGE", "false");
var builder = WebApplication.CreateBuilder(args);
string RequiredPath(string name) => Path.GetFullPath(builder.Configuration[name] ?? throw new InvalidOperationException($"Set {name}."));
string rendererAssembly = RequiredPath("PREPOMAX_WEB_RENDER_SERVER");
string clientRoot = RequiredPath("PREPOMAX_WEB_CLIENT_ROOT");
string dotnet = Path.GetFullPath(builder.Configuration["PREPOMAX_WEB_DOTNET"] ?? "/usr/bin/dotnet");
if (!File.Exists(rendererAssembly) || !File.Exists(Path.Combine(clientRoot, "workspace.html")))
    throw new InvalidOperationException("Build the renderer and browser workspace before starting the web host.");
int port = int.Parse(builder.Configuration["PREPOMAX_WEB_PORT"] ?? "5180", System.Globalization.CultureInfo.InvariantCulture);
if (port is < 1024 or > 65535) throw new InvalidOperationException("PREPOMAX_WEB_PORT must be 1024–65535.");

var storageOptions = DurableStorageOptions.FromLookup(key => builder.Configuration[key]);
builder.WebHost.ConfigureKestrel(options =>
{
    options.ListenLocalhost(port);
    options.Limits.MaxRequestBodySize = storageOptions.MaxOrdinaryUploadBytes;
});
builder.Services.AddSingleton<WorkspaceStore>();
builder.Services.AddHostedService(provider => provider.GetRequiredService<WorkspaceStore>());
var app = builder.Build();

CookieOptions SessionCookieOptions(HttpContext context, TimeSpan lifetime) => new()
{
    HttpOnly = true,
    SameSite = SameSiteMode.Strict,
    Secure = context.Request.IsHttps,
    Path = "/",
    MaxAge = lifetime,
    IsEssential = true,
};

app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    context.Response.Headers["Content-Security-Policy"] = "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' blob: data:; worker-src 'self' blob:; frame-ancestors 'none'";
    context.Response.Headers.CacheControl = "no-store";
    // Prevent DNS rebinding of this loopback host.
    if (context.Request.Host.Host is not ("localhost" or "127.0.0.1" or "[::1]"))
    { context.Response.StatusCode = 403; return; }
    try
    {
        if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method))
        {
            string origin = context.Request.Headers.Origin.ToString();
            if (context.Request.Headers["X-Workspace-Request"] != "1" ||
                origin.Length > 0 && origin != $"{context.Request.Scheme}://{context.Request.Host}")
                throw new WorkspaceException(403, "Use this workspace's own browser page to make changes.");
        }
        await next(context);
    }
    catch (Exception error) when (!context.Response.HasStarted)
    {
        if (error is OperationCanceledException && context.RequestAborted.IsCancellationRequested) return;
        int status = error switch
        {
            WorkspaceException known => known.Status,
            DurableAuthException auth => auth.Status,
            DurableQuotaException quota => quota.Status,
            ProjectCommandConflictException => 409,
            OperationCanceledException => 504,
            BadHttpRequestException bad => bad.StatusCode,
            JsonException or ArgumentException or InvalidDataException or EndOfStreamException or NotSupportedException or FormatException => 400,
            _ => 500,
        };
        // Production core diagnostics may contain server paths. Keep the public boundary path-neutral.
        string message = error switch
        {
            WorkspaceException or DurableAuthException or DurableQuotaException or ProjectCommandConflictException => error.Message,
            OperationCanceledException => "The operation timed out and was cancelled. The last committed project revision is preserved.",
            _ when status == 400 => "The operation was rejected. Check the supported format, names, regions and numeric values; the current project is unchanged.",
            _ when status == 413 => "The upload exceeds the size limit for this operation.",
            _ => "The operation failed. The workspace has not accepted a new project revision.",
        };
        context.Response.StatusCode = status;
        await context.Response.WriteAsJsonAsync(new { message });
    }
});

app.Use(async (context, next) =>
{
    var path = context.Request.Path;
    if (!path.StartsWithSegments("/api"))
    { await next(context); return; }

    bool isPublicAuth =
        (path == "/api/auth/register" && HttpMethods.IsPost(context.Request.Method)) ||
        (path == "/api/auth/login" && HttpMethods.IsPost(context.Request.Method)) ||
        (path == "/api/auth/logout" && HttpMethods.IsPost(context.Request.Method)) ||
        (path == "/api/workspace" && HttpMethods.IsPost(context.Request.Method));
    if (isPublicAuth) { await next(context); return; }

    var store = context.RequestServices.GetRequiredService<WorkspaceStore>();
    string? rawToken = context.Request.Cookies[WorkspaceStore.Cookie];
    var session = store.ResolveSession(rawToken)
        ?? throw new WorkspaceException(401, "Your session has expired or is not signed in. Sign in or reload to continue.");
    context.Items[typeof(DurableSessionInfo)] = session;
    context.Items["SessionToken"] = rawToken!;

    // Account and project-collection endpoints enforce ownership directly and do not require holding an active project gate.
    if (path.StartsWithSegments("/api/auth") || path.StartsWithSegments("/api/projects"))
    {
        await next(context);
        return;
    }

    var workspace = store.GetOrOpenWorkspace(session, rawToken!, out var activeSession);
    context.Items[typeof(DurableSessionInfo)] = activeSession;
    await workspace.Gate.WaitAsync(context.RequestAborted);
    try
    {
        if (activeSession.ExpiresUtc <= DateTimeOffset.UtcNow)
            throw new WorkspaceException(401, "Your session has expired. Sign in again.");
        context.Items[typeof(Workspace)] = workspace;
        // Typed commands check their source revision after checking for an identical retry.
        // Tree selection persistence does not mutate the engineering model or its revision.
        if (!HttpMethods.IsGet(context.Request.Method) &&
            !path.StartsWithSegments("/api/workspace/commands") &&
            path != "/api/workspace/selection-state" &&
            context.Request.Headers.IfMatch.ToString() != workspace.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture))
            throw new WorkspaceException(409, "The project changed in another tab. Refresh the workspace before editing.");
        if (workspace.IsReadOnly && !AllowsReadOnly(context.Request))
            throw new WorkspaceException(409, "This large project is open for read-only viewing.");
        await next(context);
    }
    finally { workspace.Gate.Release(); }
});

DurableSessionInfo CurrentSession(HttpContext context) => (DurableSessionInfo)context.Items[typeof(DurableSessionInfo)]!;
string CurrentToken(HttpContext context) => (string)context.Items["SessionToken"]!;
Workspace Current(HttpContext context) => (Workspace)context.Items[typeof(Workspace)]!;

// --- Authentication & durable owner sessions ---
app.MapPost("/api/auth/register", (HttpContext context, WorkspaceStore store, AuthCredentialsRequest request) =>
{
    var (token, session) = store.Register(request.Username, request.Password);
    context.Response.Cookies.Append(WorkspaceStore.Cookie, token, SessionCookieOptions(context, store.Options.SessionLifetime));
    return Results.Ok(new
    {
        owner = new { id = session.OwnerId, username = session.Username, isLocalPilot = session.IsLocalPilot },
        expiresUtc = session.ExpiresUtc,
        activeProjectId = session.ActiveProjectId,
        projects = store.ListProjects(session),
        quotas = store.Options.PublicSummary(),
    });
});

app.MapPost("/api/auth/login", (HttpContext context, WorkspaceStore store, AuthCredentialsRequest request) =>
{
    var (token, session) = store.Login(request.Username, request.Password);
    context.Response.Cookies.Append(WorkspaceStore.Cookie, token, SessionCookieOptions(context, store.Options.SessionLifetime));
    return Results.Ok(new
    {
        owner = new { id = session.OwnerId, username = session.Username, isLocalPilot = session.IsLocalPilot },
        expiresUtc = session.ExpiresUtc,
        activeProjectId = session.ActiveProjectId,
        projects = store.ListProjects(session),
        quotas = store.Options.PublicSummary(),
    });
});

app.MapPost("/api/auth/logout", async (HttpContext context, WorkspaceStore store) =>
{
    await store.LogoutAsync(context.Request.Cookies[WorkspaceStore.Cookie]);
    context.Response.Cookies.Delete(WorkspaceStore.Cookie, new CookieOptions { Path = "/" });
    return Results.NoContent();
});

app.MapGet("/api/auth/me", (HttpContext context, WorkspaceStore store) =>
{
    var session = CurrentSession(context);
    return Results.Ok(new
    {
        authenticated = true,
        owner = new { id = session.OwnerId, username = session.Username, isLocalPilot = session.IsLocalPilot },
        expiresUtc = session.ExpiresUtc,
        activeProjectId = session.ActiveProjectId,
        projects = store.ListProjects(session),
        quotas = store.Options.PublicSummary(),
        usage = new
        {
            ownerDiskBytes = store.Durable.OwnerDiskUsageBytes(session.OwnerId),
            maxOwnerDiskBytes = store.Options.MaxOwnerDiskBytes,
            activeRenderers = store.ActiveRendererCount(),
        },
    });
});

// --- Owned project lifecycle & managed artifact access ---
app.MapGet("/api/projects", (HttpContext context, WorkspaceStore store) =>
{
    var session = CurrentSession(context);
    return Results.Ok(new
    {
        activeProjectId = session.ActiveProjectId,
        projects = store.ListProjects(session),
        usage = new
        {
            ownerDiskBytes = store.Durable.OwnerDiskUsageBytes(session.OwnerId),
            maxOwnerDiskBytes = store.Options.MaxOwnerDiskBytes,
        },
    });
});

app.MapPost("/api/projects", async (HttpContext context, WorkspaceStore store, ProjectCreateRequest? request) =>
{
    var session = CurrentSession(context);
    var (project, updated) = await store.CreateProjectAsync(CurrentToken(context), session, request?.Name, request?.Activate ?? true);
    return Results.Ok(new { project, activeProjectId = updated.ActiveProjectId, projects = store.ListProjects(updated) });
});

app.MapPost("/api/projects/{projectId:guid}/select", async (HttpContext context, WorkspaceStore store, Guid projectId) =>
{
    var updated = await store.SelectProjectAsync(CurrentToken(context), CurrentSession(context), projectId);
    return Results.Ok(new { activeProjectId = updated.ActiveProjectId, projects = store.ListProjects(updated) });
});

app.MapPost("/api/projects/{projectId:guid}/rename", (HttpContext context, WorkspaceStore store, Guid projectId, ProjectRenameRequest request) =>
{
    var session = CurrentSession(context);
    var project = store.RenameProject(session, projectId, request.Name);
    return Results.Ok(new { project, projects = store.ListProjects(session) });
});

app.MapDelete("/api/projects/{projectId:guid}", async (HttpContext context, WorkspaceStore store, Guid projectId) =>
{
    var updated = await store.DeleteProjectAsync(CurrentToken(context), CurrentSession(context), projectId);
    return Results.Ok(new { activeProjectId = updated.ActiveProjectId, projects = store.ListProjects(updated) });
});

app.MapGet("/api/projects/{projectId:guid}/artifacts", (HttpContext context, WorkspaceStore store, Guid projectId) =>
{
    var session = CurrentSession(context);
    var artifacts = store.Durable.ListArtifacts(session.OwnerId, projectId).Select(item => new
    {
        id = item.ArtifactId,
        kind = item.Kind,
        fileName = item.FileName,
        sha256 = item.Sha256,
        byteLength = item.ByteLength,
        revision = item.Revision,
        createdUtc = item.CreatedUtc,
    });
    return Results.Ok(new { projectId, artifacts });
});

app.MapGet("/api/projects/{projectId:guid}/artifacts/{artifactId:guid}", async (HttpContext context, WorkspaceStore store, Guid projectId, Guid artifactId) =>
{
    var session = CurrentSession(context);
    var (record, verifiedBlobPath) = store.Durable.OpenOwnedArtifact(session.OwnerId, projectId, artifactId);
    context.Response.ContentType = "application/octet-stream";
    context.Response.Headers.ContentDisposition = $"attachment; filename=\"{record.FileName}\"";
    context.Response.Headers["X-Artifact-Sha256"] = record.Sha256;
    await context.Response.SendFileAsync(verifiedBlobPath, context.RequestAborted);
});

// --- Active workspace endpoints ---
app.MapPost("/api/workspace", (HttpContext context, WorkspaceStore store) =>
{
    string? rawToken = context.Request.Cookies[WorkspaceStore.Cookie];
    var existing = store.ResolveSession(rawToken);
    if (existing != null)
    {
        store.EnsureActiveProject(rawToken!, existing);
        return Results.NoContent();
    }
    var created = store.CreateLocalPilotSession();
    context.Response.Cookies.Append(WorkspaceStore.Cookie, created.Token, SessionCookieOptions(context, store.Options.SessionLifetime));
    return Results.NoContent();
});

app.MapParityEndpoints();
app.MapGet("/api/workspace", (HttpContext context) => Results.Ok(Current(context).Describe(CurrentSession(context))));
app.MapGet("/api/workspace/amplitude", (HttpContext context, string name) => Results.Ok(Current(context).AmplitudeDetail(name)));
app.MapGet("/api/workspace/commands", (HttpContext context) => Results.Ok(Current(context).CommandHistory()));
app.MapPost("/api/workspace/selection-state", (HttpContext context, SelectionStateRequest request) =>
{
    var workspace = Current(context);
    workspace.SaveSelectionState(request.SelectedKey);
    return Results.Ok(new { selectedKey = workspace.SelectedTreeKey });
});

IResult ApplyCommand<TReceipt>(HttpContext context, IProjectCommand command, Func<Workspace, TReceipt> operation)
{
    if (context.Request.Headers.IfMatch.ToString() != command.ExpectedRevision.ToString(System.Globalization.CultureInfo.InvariantCulture))
        throw new WorkspaceException(409, "The command revision must match the request revision.");
    var workspace = Current(context);
    var receipt = operation(workspace);
    return Results.Ok(new { revision = workspace.Revision, receipt });
}
app.MapPost("/api/workspace/commands/material", (HttpContext context, MaterialElasticCommand command) =>
    ApplyCommand(context, command, workspace => workspace.Execute(command)));
app.MapPost("/api/workspace/commands/material/rename", (HttpContext context, MaterialRenameCommand command) =>
    ApplyCommand(context, command, workspace => workspace.Rename(command)));
app.MapPost("/api/workspace/commands/material/create", (HttpContext context, MaterialCreateCommand command) =>
    ApplyCommand(context, command, workspace => workspace.Create(command)));
app.MapPost("/api/workspace/commands/material/remove", (HttpContext context, MaterialRemoveCommand command) =>
    ApplyCommand(context, command, workspace => workspace.Remove(command)));
app.MapPost("/api/workspace/commands/material/assign", (HttpContext context, MaterialAssignCommand command) =>
    ApplyCommand(context, command, workspace => workspace.Assign(command)));
app.MapPost("/api/workspace/commands/section/create", (HttpContext context, SectionCreateCommand command) =>
    ApplyCommand(context, command, workspace => workspace.CreateSection(command)));
app.MapPost("/api/workspace/commands/section/rename", (HttpContext context, SectionRenameCommand command) =>
    ApplyCommand(context, command, workspace => workspace.RenameSection(command)));
app.MapPost("/api/workspace/commands/section/remove", (HttpContext context, SectionRemoveCommand command) =>
    ApplyCommand(context, command, workspace => workspace.RemoveSection(command)));
app.MapPost("/api/workspace/commands/section/active", (HttpContext context, SectionActiveCommand command) =>
    ApplyCommand(context, command, workspace => workspace.SetSectionActive(command)));
app.MapPost("/api/workspace/commands/nodeset/create", (HttpContext context, NodeSetCreateCommand command) =>
    ApplyCommand(context, command, workspace => workspace.CreateNodeSet(command)));
app.MapPost("/api/workspace/commands/nodeset/update", (HttpContext context, NodeSetUpdateCommand command) =>
    ApplyCommand(context, command, workspace => workspace.UpdateNodeSet(command)));
app.MapPost("/api/workspace/commands/nodeset/remove", (HttpContext context, NodeSetRemoveCommand command) =>
    ApplyCommand(context, command, workspace => workspace.RemoveNodeSet(command)));
app.MapPost("/api/workspace/commands/elementset/create", (HttpContext context, ElementSetCreateCommand command) =>
    ApplyCommand(context, command, workspace => workspace.CreateElementSet(command)));
app.MapPost("/api/workspace/commands/elementset/update", (HttpContext context, ElementSetUpdateCommand command) =>
    ApplyCommand(context, command, workspace => workspace.UpdateElementSet(command)));
app.MapPost("/api/workspace/commands/elementset/remove", (HttpContext context, ElementSetRemoveCommand command) =>
    ApplyCommand(context, command, workspace => workspace.RemoveElementSet(command)));
app.MapPost("/api/workspace/commands/surface/create", (HttpContext context, SurfaceCreateCommand command) =>
    ApplyCommand(context, command, workspace => workspace.CreateSurface(command)));
app.MapPost("/api/workspace/commands/surface/update", (HttpContext context, SurfaceUpdateCommand command) =>
    ApplyCommand(context, command, workspace => workspace.UpdateSurface(command)));
app.MapPost("/api/workspace/commands/surface/remove", (HttpContext context, SurfaceRemoveCommand command) =>
    ApplyCommand(context, command, workspace => workspace.RemoveSurface(command)));
app.MapGet("/api/workspace/selection", (HttpContext context, string key) =>
    Results.Ok(Current(context).SelectObject(key)));

// Mesh selection resolves against the full native mesh of the current revision and changes nothing.
const string selection = "/api/workspace/mesh-selection/{target:regex(^(nodes|elements|faces)$)}";
object Selected(Workspace workspace, string target, Func<CaeMesh.FeMesh, int[]> nodes, Func<CaeMesh.FeMesh, int[]> elements,
    Func<CaeMesh.FeMesh, int[]> faces) => workspace.Select<object>(mesh => target switch
{
    "nodes" => new { ids = nodes(mesh) },
    "elements" => new { ids = elements(mesh) },
    _ => faces(mesh) is var ids ? new { ids, faceNodes = ProjectMeshNodeSelection.FaceNodes(mesh, ids) } : null!,
});
app.MapPost(selection + "/pick", (HttpContext context, string target, MeshNodePick pick) => Results.Ok(Selected(Current(context), target,
    mesh => ProjectMeshNodeSelection.Pick(mesh, pick), mesh => ProjectMeshNodeSelection.PickElements(mesh, pick),
    mesh => ProjectMeshNodeSelection.PickFaces(mesh, pick))));
app.MapPost(selection + "/rectangle", (HttpContext context, string target, MeshNodeFrustum frustum) => Results.Ok(Selected(Current(context), target,
    mesh => ProjectMeshNodeFrustum.Select(mesh, frustum), mesh => ProjectMeshNodeFrustum.SelectElements(mesh, frustum),
    mesh => ProjectMeshNodeFrustum.SelectFaces(mesh, frustum))));
app.MapPost(selection + "/ids", (HttpContext context, string target, SelectionIdsRequest request) => Results.Ok(Selected(Current(context), target,
    mesh => ProjectMeshNodeSelection.Ids(mesh, request.Expression ?? ""), mesh => ProjectMeshNodeSelection.ElementIds(mesh, request.Expression ?? ""),
    _ => throw new ArgumentException("Faces are selected in the viewport, not by ID."))));
app.MapGet(selection + "/universe", (HttpContext context, string target) => Results.Ok(Selected(Current(context), target,
    ProjectMeshNodeSelection.Universe, ProjectMeshNodeSelection.UniverseElements, ProjectMeshNodeSelection.UniverseFaces)));
app.MapGet(selection + "/set", (HttpContext context, string target, string name) => Results.Ok(Selected(Current(context), target,
    mesh => ProjectMeshNodeSelection.Initial(mesh, name), mesh => ProjectMeshNodeSelection.InitialElements(mesh, name),
    mesh => ProjectMeshNodeSelection.InitialFaces(mesh, name))));

app.MapPost("/api/workspace/import", async (HttpContext context, WorkspaceStore store) =>
{
    var workspace = Current(context);
    string extension = context.Request.Headers["X-File-Extension"].ToString().ToLowerInvariant();
    if (extension is not (".pma" or ".inp" or ".mesh" or ".msh" or ".frd"))
        throw new WorkspaceException(400, "Open a portable PMA project, standalone FRD results, or import an INP, Medit MESH or ASCII Gmsh MSH 2.2 file.");
    bool pma = extension == ".pma";
    bool standaloneFrd = extension == ".frd";
    long maximum = pma ? workspace.ArchiveUploadLimit() : workspace.OrdinaryUploadLimit();
    if (maximum == 0) throw new WorkspaceException(413, "Your account storage quota is full. Delete unused projects to free space.");
    if (pma && context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
        limit.MaxRequestBodySize = maximum;
    string rawFileName = DecodeHeaderFileName(context.Request.Headers["X-File-Name"].ToString());
    string sourceFileName = DurableArtifactStore.SanitizeFileName(rawFileName, "import" + extension);
    string upload = workspace.NewPath(pma ? ".upload" : extension), candidate = workspace.NewPath();
    string[] importWarnings = [];
    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
    timeoutCts.CancelAfter(store.Options.OperationTimeout);
    var stop = timeoutCts.Token;
    try
    {
        long received = await ReceiveAsync(context, upload, maximum, stop);
        if (pma)
        {
            long expanded = 0;
            using (var zip = ZipFile.OpenRead(upload))
            {
                if (zip.Entries.Count > 16) throw new WorkspaceException(400, "The archive contains too many entries.");
                foreach (var entry in zip.Entries)
                {
                    if (entry.Length < 0 || entry.Length > store.Options.MaxExpandedArchiveBytes - expanded)
                        throw new WorkspaceException(400, "The PMA exceeds the configured expanded archive size limit.");
                    expanded += entry.Length;
                }
            }
            File.Move(upload, candidate);
            if (received > store.Options.MaxEditableArchiveBytes || expanded > store.Options.MaxEditableExpandedBytes)
            {
                var resultAccess = await workspace.CommitReadOnlyAsync(candidate, dotnet, rendererAssembly, stop, sourceFileName);
                return Results.Ok(new { revision = workspace.Revision, importWarnings, readOnly = true, resultAccess });
            }
            stop.ThrowIfCancellationRequested();
            workspace.Commit(candidate, DurableArtifactStore.KindSourceImport, candidate, sourceFileName);
            return Results.Ok(new { revision = workspace.Revision, importWarnings });
        }
        else if (standaloneFrd)
        {
            ProjectExternalResults.OpenStandaloneFrdCopy(candidate, upload, modelName: Path.GetFileNameWithoutExtension(sourceFileName));
            stop.ThrowIfCancellationRequested();
            workspace.Commit(candidate, DurableArtifactStore.KindResultFrd, upload, sourceFileName);
            return Results.Ok(new { revision = workspace.Revision, importWarnings, standaloneResults = true });
        }
        else
        {
            var culture = System.Globalization.CultureInfo.InvariantCulture;
            if (!double.TryParse(context.Request.Headers["X-Youngs-Modulus"], culture, out double e) ||
                !double.TryParse(context.Request.Headers["X-Poissons-Ratio"], culture, out double nu))
                throw new WorkspaceException(400, "Supply an elastic modulus and Poisson ratio for the imported mesh.");
            string dialectName = context.Request.Headers["X-Inp-History-Dialect"].ToString();
            InpHistoryDialect dialect = dialectName.ToUpperInvariant() switch
            {
                "" or "CALCULIX" => InpHistoryDialect.Calculix,
                "ABAQUS" => InpHistoryDialect.Abaqus,
                _ => throw new WorkspaceException(400, "Choose Calculix or Abaqus INP history semantics.")
            };
            importWarnings = ProjectMeshImport.ImportWithReport(upload, candidate, e, nu, dialect);
            stop.ThrowIfCancellationRequested();
            workspace.Commit(candidate, DurableArtifactStore.KindSourceImport, upload, sourceFileName);
            return Results.Ok(new { revision = workspace.Revision, importWarnings });
        }
    }
    catch (Exception error) when (extension == ".inp" && error is InvalidDataException or NotSupportedException &&
        new[] { "INP ", "Combined INP ", "Mesh exceeds ", "Incomplete INP ", "Invalid INP ", "Unknown INP ", "Duplicate INP ", "Degenerate INP ", "Unclosed INP " }
            .Any(prefix => error.Message.StartsWith(prefix, StringComparison.Ordinal)))
    {
        throw new WorkspaceException(400, error.Message + " The current project is unchanged.");
    }
    finally
    {
        if (File.Exists(upload)) File.Delete(upload);
        if (candidate != workspace.ProjectPath && File.Exists(candidate)) File.Delete(candidate);
    }
});

app.MapPost("/api/workspace/edit", (HttpContext context, EditRequest edit) =>
{
    var workspace = Current(context);
    if (edit.Action is "surface-add" or "surface-save")
    {
        workspace.RequireProject();
        if (edit.Faces is not { Length: > 0 and <= 100000 }) throw new ArgumentException("Select 1–100000 element faces.");
        string ids = string.Join(',', edit.Faces);
        if (edit.Action == "surface-add")
        {
            var receipt = workspace.CreateSurface(new(Guid.NewGuid(), workspace.Revision, edit.Name!, ids));
            return Results.Ok(new { revision = workspace.Revision, receipt });
        }
        var updated = workspace.UpdateSurface(new(Guid.NewGuid(), workspace.Revision, workspace.SurfaceId(edit.Name),
            string.IsNullOrWhiteSpace(edit.NewName) ? null : edit.NewName, ids));
        return Results.Ok(new { revision = workspace.Revision, receipt = updated });
    }
    if (edit.Action is "elementset-add" or "elementset-save")
    {
        workspace.RequireProject();
        if (edit.Elements is not { Length: > 0 and <= 100000 }) throw new ArgumentException("Select 1–100000 elements.");
        string ids = string.Join(',', edit.Elements);
        if (edit.Action == "elementset-add")
        {
            var receipt = workspace.CreateElementSet(new(Guid.NewGuid(), workspace.Revision, edit.Name!, ids));
            return Results.Ok(new { revision = workspace.Revision, receipt });
        }
        var updated = workspace.UpdateElementSet(new(Guid.NewGuid(), workspace.Revision, workspace.ElementSetId(edit.Name),
            string.IsNullOrWhiteSpace(edit.NewName) ? null : edit.NewName, ids));
        return Results.Ok(new { revision = workspace.Revision, receipt = updated });
    }
    if (edit.Action is "nodeset-add" or "nodeset-save")
    {
        workspace.RequireProject();
        if (edit.Nodes is not { Length: > 0 and <= 100000 }) throw new ArgumentException("Select 1–100000 nodes.");
        string nodes = string.Join(',', edit.Nodes);
        if (edit.Action == "nodeset-add")
        {
            var receipt = workspace.CreateNodeSet(new(Guid.NewGuid(), workspace.Revision, edit.Name!, nodes));
            return Results.Ok(new { revision = workspace.Revision, receipt });
        }
        var updated = workspace.UpdateNodeSet(new(Guid.NewGuid(), workspace.Revision, workspace.NodeSetId(edit.Name),
            string.IsNullOrWhiteSpace(edit.NewName) ? null : edit.NewName, nodes));
        return Results.Ok(new { revision = workspace.Revision, receipt = updated });
    }
    if (edit.Action == "material-save")
    {
        var receipt = workspace.Execute(new MaterialElasticCommand(Guid.NewGuid(), workspace.Revision, edit.Name!, edit.E, edit.Nu));
        return Results.Ok(new { revision = workspace.Revision, receipt });
    }
    if (edit.Action == "material-add")
    {
        var receipt = workspace.Create(new MaterialCreateCommand(Guid.NewGuid(), workspace.Revision, edit.Name!,
            edit.E ?? throw new ArgumentException("Supply E."), edit.Nu ?? throw new ArgumentException("Supply nu.")));
        return Results.Ok(new { revision = workspace.Revision, receipt });
    }
    if (edit.Action == "section-assign")
    {
        var receipt = workspace.Assign(new MaterialAssignCommand(Guid.NewGuid(), workspace.Revision, edit.Name!, workspace.MaterialId(edit.Region)));
        return Results.Ok(new { revision = workspace.Revision, receipt });
    }
    string candidate = workspace.NewPath();
    try { workspace.Edit(edit, candidate); workspace.Commit(candidate); }
    finally { if (candidate != workspace.ProjectPath && File.Exists(candidate)) File.Delete(candidate); }
    return Results.Ok(new { revision = workspace.Revision });
});

app.MapPost("/api/workspace/{operation:regex(^(undo|redo)$)}", (HttpContext context, string operation) =>
{
    var workspace = Current(context);
    workspace.MoveHistory(operation == "redo");
    return Results.Ok(new { revision = workspace.Revision });
});

app.MapPost("/api/workspace/results", async (HttpContext context, WorkspaceStore store) =>
{
    var workspace = Current(context);
    string source = workspace.RequireProject(), upload = workspace.NewPath(".frd"), candidate = workspace.NewPath();
    long limit = workspace.OrdinaryUploadLimit();
    if (limit == 0) throw new WorkspaceException(413, "Your account storage quota is full. Delete unused projects to free space.");
    string resultFileName = DurableArtifactStore.SanitizeFileName(DecodeHeaderFileName(context.Request.Headers["X-File-Name"].ToString()), "results.frd");
    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
    timeoutCts.CancelAfter(store.Options.OperationTimeout);
    var stop = timeoutCts.Token;
    try
    {
        await ReceiveAsync(context, upload, limit, stop);
        ProjectExternalResults.AttachCopy(source, candidate, upload);
        stop.ThrowIfCancellationRequested();
        workspace.Commit(candidate, DurableArtifactStore.KindResultFrd, upload, resultFileName);
        return Results.Ok(new { revision = workspace.Revision });
    }
    finally
    {
        if (File.Exists(upload)) File.Delete(upload);
        if (candidate != workspace.ProjectPath && File.Exists(candidate)) File.Delete(candidate);
    }
});

app.MapPost("/api/workspace/results/dat", async (HttpContext context, WorkspaceStore store) =>
{
    var workspace = Current(context);
    string source = workspace.RequireProject(), upload = workspace.NewPath(".dat"), candidate = workspace.NewPath();
    long limit = workspace.OrdinaryUploadLimit();
    if (limit == 0) throw new WorkspaceException(413, "Your account storage quota is full. Delete unused projects to free space.");
    string datFileName = DurableArtifactStore.SanitizeFileName(DecodeHeaderFileName(context.Request.Headers["X-File-Name"].ToString()), "results.dat");
    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
    timeoutCts.CancelAfter(store.Options.OperationTimeout);
    var stop = timeoutCts.Token;
    try
    {
        await ReceiveAsync(context, upload, limit, stop);
        ProjectExternalResults.AttachDatCopy(source, candidate, upload);
        stop.ThrowIfCancellationRequested();
        workspace.Commit(candidate, DurableArtifactStore.KindResultDat, upload, datFileName);
        return Results.Ok(new { revision = workspace.Revision });
    }
    finally
    {
        if (File.Exists(upload)) File.Delete(upload);
        if (candidate != workspace.ProjectPath && File.Exists(candidate)) File.Delete(candidate);
    }
});

app.MapGet("/api/workspace/results/summary", (HttpContext context, int field) =>
    Results.Ok(Current(context).SummarizeField(field)));

app.MapGet("/api/workspace/results/probe", (HttpContext context, int field, int nodeId, double? scale) =>
    Results.Ok(Current(context).ProbeField(field, nodeId, scale ?? 0)));

app.MapGet("/api/workspace/results/histories", (HttpContext context) =>
    Results.Ok(Current(context).ListHistories()));

app.MapGet("/api/workspace/results/history", (HttpContext context, string set, string field, string component) =>
    Results.Ok(Current(context).ReadHistory(set, field, component)));

app.MapGet("/api/workspace/results/history/export", async (HttpContext context, string? set, string? delimiter) =>
{
    var workspace = Current(context);
    string sep = (delimiter ?? "comma").ToLowerInvariant() switch
    {
        "comma" or "," => ",",
        "semicolon" or ";" => ";",
        "tab" or "\t" => "\t",
        _ => throw new WorkspaceException(400, "Delimiter must be comma, semicolon or tab.")
    };
    string ext = sep == "\t" ? "tsv" : "csv";
    string[]? sets = string.IsNullOrWhiteSpace(set) ? null : [set];
    string temporary = workspace.NewPath("." + ext);
    try
    {
        workspace.ExportHistory(temporary, sets, sep);
        context.Response.ContentType = sep == "\t" ? "text/tab-separated-values; charset=utf-8" : "text/csv; charset=utf-8";
        context.Response.Headers.ContentDisposition = $"attachment; filename=history-r{workspace.Revision}.{ext}";
        await context.Response.SendFileAsync(temporary, context.RequestAborted);
    }
    finally { if (File.Exists(temporary)) File.Delete(temporary); }
});

app.MapGet("/api/workspace/handoff/manifest", (HttpContext context) =>
    Results.Ok(Current(context).CreateHandoff().Manifest));

app.MapGet("/api/workspace/download/{kind:regex(^(project|input|handoff)$)}", async (HttpContext context, string kind) =>
{
    var workspace = Current(context);
    string source = workspace.RequireProject();
    context.Response.ContentType = "application/octet-stream";
    if (kind == "project")
    {
        context.Response.Headers.ContentDisposition = $"attachment; filename=analysis-r{workspace.Revision}.pma";
        await context.Response.SendFileAsync(source, context.RequestAborted);
        return;
    }
    if (kind == "handoff")
    {
        var bundle = workspace.CreateHandoff();
        string temporaryZip = workspace.NewPath(".zip");
        try
        {
            ProjectHandoff.WriteBundleZip(bundle, temporaryZip);
            context.Response.ContentType = "application/zip";
            context.Response.Headers.ContentDisposition = $"attachment; filename=analysis-r{workspace.Revision}-handoff.zip";
            context.Response.Headers["X-Input-Sha256"] = bundle.Manifest.InputSha256;
            await context.Response.SendFileAsync(temporaryZip, context.RequestAborted);
        }
        finally { if (File.Exists(temporaryZip)) File.Delete(temporaryZip); }
        return;
    }
    var exported = workspace.CreateHandoff();
    context.Response.Headers.ContentDisposition = $"attachment; filename=analysis-r{workspace.Revision}.inp";
    context.Response.Headers["X-Input-Sha256"] = exported.Manifest.InputSha256;
    await context.Response.Body.WriteAsync(exported.InputBytes, context.RequestAborted);
});

app.MapPost("/api/workspace/scene", async (HttpContext context, WorkspaceStore store, SceneRequest request) =>
{
    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
    timeoutCts.CancelAfter(store.Options.OperationTimeout);
    return Results.Ok(await Current(context).PublishAsync(dotnet, rendererAssembly, request, timeoutCts.Token));
});

async Task StreamScene(HttpContext context, string sceneId, string? resourceId)
{
    var workspace = Current(context);
    if (workspace.Renderer == null || workspace.Scene?.SceneId != sceneId)
        throw new WorkspaceException(404, "This scene is no longer current in this workspace.");
    using var response = await workspace.Renderer.ReadSceneAsync(sceneId, resourceId, context.RequestAborted);
    context.Response.StatusCode = (int)response.StatusCode;
    context.Response.ContentType = response.Content.Headers.ContentType?.ToString() ?? "application/octet-stream";
    context.Response.ContentLength = response.Content.Headers.ContentLength;
    await response.Content.CopyToAsync(context.Response.Body, context.RequestAborted);
}
app.MapGet("/api/v1/scenes/{sceneId}/manifest", (HttpContext context, string sceneId) => StreamScene(context, sceneId, null));
app.MapGet("/api/v1/scenes/{sceneId}/resources/{resourceId}", (HttpContext context, string sceneId, string resourceId) => StreamScene(context, sceneId, resourceId));
// Deliberately no catch-all renderer proxy: host control, session creation and commands stay private.
app.MapGet("/", () => Results.Redirect("/workspace.html"));
app.UseStaticFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(clientRoot) });
app.Run();

static async Task<long> ReceiveAsync(HttpContext context, string destination, long maximum, CancellationToken stop)
{
    string tooLarge = maximum >= 1024 * 1024
        ? $"The upload exceeds this workspace's current limit of {maximum / (1024 * 1024)} MiB."
        : $"The upload exceeds this workspace's current limit of {maximum} bytes.";
    if (context.Request.ContentLength > maximum) throw new WorkspaceException(413, tooLarge);
    await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                                            64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
    byte[] buffer = new byte[64 * 1024];
    long total = 0;
    int count;
    while ((count = await context.Request.Body.ReadAsync(buffer, stop)) != 0)
    {
        total += count;
        if (total > maximum) throw new WorkspaceException(413, tooLarge);
        await output.WriteAsync(buffer.AsMemory(0, count), stop);
    }
    if (total == 0) throw new WorkspaceException(400, "Select a nonempty file.");
    return total;
}

static string DecodeHeaderFileName(string value)
{
    if (string.IsNullOrWhiteSpace(value)) return "";
    try { return Uri.UnescapeDataString(value); }
    catch (UriFormatException) { return value; }
}

static bool AllowsReadOnly(HttpRequest request)
{
    if (HttpMethods.IsGet(request.Method))
        return request.Path is { Value: "/api/workspace" or "/api/workspace/commands" or "/api/workspace/download/project" } ||
            request.Path.StartsWithSegments("/api/v1/scenes");
    return HttpMethods.IsPost(request.Method) &&
        request.Path is { Value: "/api/workspace/import" or "/api/workspace/undo" or "/api/workspace/redo" or "/api/workspace/scene" or "/api/workspace/selection-state" };
}
