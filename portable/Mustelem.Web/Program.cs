using System.IO.Compression;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.FileProviders;
using Mustelem.Application;
using Mustelem.Persistence;
using Mustelem.Web;

// Avoid consuming per-user Linux inotify instances for unused appsettings hot-reload watchers.
Environment.SetEnvironmentVariable("DOTNET_HOSTBUILDER__RELOADCONFIGONCHANGE", "false");
var builder = WebApplication.CreateBuilder(args);
string RequiredPath(string name) => Path.GetFullPath(builder.Configuration[name] ?? throw new InvalidOperationException($"Set {name}."));
string rendererAssembly = RequiredPath("MUSTELEM_WEB_RENDER_SERVER");
string clientRoot = RequiredPath("MUSTELEM_WEB_CLIENT_ROOT");
string dotnet = Path.GetFullPath((builder.Configuration["MUSTELEM_WEB_DOTNET"] ?? builder.Configuration["MUSTELEM_WEB_DOTNET"]) ?? "/usr/bin/dotnet");
if (!File.Exists(rendererAssembly) || !File.Exists(Path.Combine(clientRoot, "workspace.html")))
    throw new InvalidOperationException("Build the renderer and browser workspace before starting the web host.");
int port = int.Parse((builder.Configuration["MUSTELEM_WEB_PORT"] ?? builder.Configuration["MUSTELEM_WEB_PORT"]) ?? "5180", System.Globalization.CultureInfo.InvariantCulture);
if (port is < 1024 or > 65535) throw new InvalidOperationException("MUSTELEM_WEB_PORT must be 1024–65535.");

var storageOptions = DurableStorageOptions.FromLookup(key => builder.Configuration[key]);
builder.WebHost.ConfigureKestrel(options =>
{
    options.ListenLocalhost(port);
    options.Limits.MaxRequestBodySize = storageOptions.MaxOrdinaryUploadBytes;
});
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals;
});
builder.Services.AddSingleton<AnalysisJobManager>();
builder.Services.AddHostedService(provider => provider.GetRequiredService<AnalysisJobManager>());
builder.Services.AddSingleton<OptimizationJobManager>();
builder.Services.AddHostedService(provider => provider.GetRequiredService<OptimizationJobManager>());
builder.Services.AddSingleton<FatigueJobManager>();
builder.Services.AddHostedService(provider => provider.GetRequiredService<FatigueJobManager>());
builder.Services.AddSingleton<AutomationExecutionManager>();
builder.Services.AddHostedService(provider => provider.GetRequiredService<AutomationExecutionManager>());
builder.Services.AddSingleton<AiAssistantHarness>();
builder.Services.AddSingleton<LocalAgentCliRunner>();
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
            // External MCP clients (Antigravity, Claude Code, Codex, VS Code) authenticate explicitly via Bearer PATs.
            bool isBearerMcp = context.Request.Path == "/api/mcp" &&
                context.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase);
            if (!isBearerMcp)
            {
                string origin = context.Request.Headers.Origin.ToString();
                if (context.Request.Headers["X-Workspace-Request"] != "1" ||
                    origin.Length > 0 && origin != $"{context.Request.Scheme}://{context.Request.Host}")
                    throw new WorkspaceException(403, "Use this workspace's own browser page to make changes.");
            }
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
            OperationCanceledException or TimeoutException => 504,
            BadHttpRequestException bad => bad.StatusCode,
            JsonException or ArgumentException or InvalidDataException or EndOfStreamException or NotSupportedException or FormatException => 400,
            _ => 500,
        };
        // Production core diagnostics may contain server paths. Keep the public boundary path-neutral.
        string message = error switch
        {
            WorkspaceException or DurableAuthException or DurableQuotaException or ProjectCommandConflictException => error.Message,
            OperationCanceledException or TimeoutException => "The operation timed out and was cancelled. The last committed project revision is preserved.",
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

    // Streamable HTTP MCP endpoint (/api/mcp) & Hosted Automation RPC (/api/automation/rpc):
    // accepts scoped Bearer PATs or an active owner session cookie.
    if (path == "/api/mcp" || path == "/api/automation/rpc")
    {
        string authHeader = context.Request.Headers.Authorization.ToString();
        if (authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            string bearer = authHeader["Bearer ".Length..].Trim();
            var resolved = store.ApiTokens.Resolve(bearer)
                ?? throw new WorkspaceException(401, "Invalid, expired, or revoked Mustelem API token.");
            context.Items[typeof(ResolvedApiToken)] = resolved;
        }
        else
        {
            string? cookieTok = context.Request.Cookies[WorkspaceStore.Cookie];
            var mcpSession = store.ResolveSession(cookieTok)
                ?? throw new WorkspaceException(401, "Provide an 'Authorization: Bearer mst_...' token or an active Mustelem session.");
            context.Items[typeof(DurableSessionInfo)] = mcpSession;
            context.Items["SessionToken"] = cookieTok!;
        }
        await next(context);
        return;
    }

    string? rawToken = context.Request.Cookies[WorkspaceStore.Cookie];
    var session = store.ResolveSession(rawToken)
        ?? throw new WorkspaceException(401, "Your session has expired or is not signed in. Sign in or reload to continue.");
    context.Items[typeof(DurableSessionInfo)] = session;
    context.Items["SessionToken"] = rawToken!;

    // Account, project-collection, plugin library, AI harness, integration, CalculiX, fatigue, and automation endpoints
    // enforce ownership directly and acquire per-project workspace gates inside their own executors (preventing deadlocks during concurrent status/cancel).
    if (path.StartsWithSegments("/api/auth") ||
        path.StartsWithSegments("/api/projects") ||
        path.StartsWithSegments("/api/plugins") ||
        path.StartsWithSegments("/api/integrations") ||
        path.StartsWithSegments("/api/ai") ||
        path.StartsWithSegments("/api/calculix") ||
        path.StartsWithSegments("/api/fatigue") ||
        path.StartsWithSegments("/api/automation") ||
        path.StartsWithSegments("/api/workspace/automation") ||
        path.StartsWithSegments("/api/workspace/journal"))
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
        // Tree selection persistence and solver job cancellation do not mutate the engineering model or its revision.
        bool isJobCancel = path.Value != null &&
            ((path.Value.StartsWith("/api/workspace/jobs/", StringComparison.OrdinalIgnoreCase) ||
              path.Value.StartsWith("/api/workspace/optimize/jobs/", StringComparison.OrdinalIgnoreCase) ||
              path.Value.StartsWith("/api/workspace/fatigue/jobs/", StringComparison.OrdinalIgnoreCase)) &&
             (path.Value.EndsWith("/cancel", StringComparison.OrdinalIgnoreCase) ||
              path.Value.EndsWith("/verify", StringComparison.OrdinalIgnoreCase)));
        bool isOptimPreview = path == "/api/workspace/optimize/preview" || path == "/api/workspace/fatigue/loads/preview";
        if (!HttpMethods.IsGet(context.Request.Method) &&
            !path.StartsWithSegments("/api/workspace/commands") &&
            path != "/api/workspace/selection-state" &&
            !isJobCancel &&
            !isOptimPreview &&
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
    Results.Ok(Current(context).SelectHighlight(key)));

app.MapGet("/api/workspace/mesh/quality", (HttpContext context) =>
    Results.Ok(Current(context).InspectQuality()));

app.MapGet("/api/workspace/geometry", (HttpContext context) =>
    Results.Ok(Current(context).InspectGeometry()));

static ProjectGmshAlgorithm ParseGmshAlgorithm(string? raw) => (raw ?? "").Trim().ToLowerInvariant() switch
{
    "" or "automatic" => ProjectGmshAlgorithm.Automatic,
    "delaunay" or "del3d" => ProjectGmshAlgorithm.Delaunay,
    "frontal" or "front3d" => ProjectGmshAlgorithm.Frontal,
    "hxt" => ProjectGmshAlgorithm.Hxt,
    _ => throw new WorkspaceException(400, "Choose Automatic, Delaunay, Frontal or Hxt for the 3D Gmsh algorithm.")
};

app.MapPost("/api/workspace/geometry/remesh", async (HttpContext context, WorkspaceStore store, GeometryRemeshRequest request) =>
{
    var workspace = Current(context);
    string source = workspace.RequireProject();
    string candidate = workspace.NewPath();
    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
    timeoutCts.CancelAfter(store.Options.OperationTimeout);
    var stop = timeoutCts.Token;
    try
    {
        var options = new ProjectGmshOptions(
            request.MaxSize, request.MinSize, ParseGmshAlgorithm(request.Algorithm),
            request.Optimize, request.SecondOrder, request.SizeBox, request.FaceSize);
        ProjectGmshStructuredOptions? structured = request.TransfiniteRecombine
            ? new(true, request.TransfiniteDivisions) : null;
        var report = await ProjectGeometry.RemeshAsync(source, candidate, options, structured, request.Mesher, cancellationToken: stop);
        stop.ThrowIfCancellationRequested();
        workspace.Commit(candidate);
        return Results.Ok(new { revision = workspace.Revision, report });
    }
    catch (Exception error) when (error is ArgumentException or NotSupportedException or InvalidDataException)
    {
        throw new WorkspaceException(400, error.Message);
    }
    finally { if (candidate != workspace.ProjectPath && File.Exists(candidate)) File.Delete(candidate); }
});

app.MapPost("/api/workspace/geometry/transform", async (HttpContext context, WorkspaceStore store, GeometryTransformRequest request) =>
{
    var workspace = Current(context);
    string source = workspace.RequireProject();
    string candidate = workspace.NewPath();
    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
    timeoutCts.CancelAfter(store.Options.OperationTimeout);
    var stop = timeoutCts.Token;
    try
    {
        var settings = new CadTransformSettings(
            request.Operation, request.VolumeTags, request.Copy,
            request.Dx, request.Dy, request.Dz,
            request.OriginX, request.OriginY, request.OriginZ,
            request.AxisX, request.AxisY, request.AxisZ, request.AngleDeg,
            request.ScaleX, request.ScaleY, request.ScaleZ);
        ProjectGmshOptions? optionsOverride = request.MaxSize is { } maxSize
            ? new(maxSize, request.MinSize, ParseGmshAlgorithm(request.Algorithm), request.Optimize ?? false, request.SecondOrder ?? false)
            : null;
        ProjectGmshStructuredOptions? structured = request.TransfiniteRecombine
            ? new(true, request.TransfiniteDivisions) : null;
        var report = await ProjectGeometry.TransformAsync(source, candidate, settings, optionsOverride, structured, cancellationToken: stop);
        stop.ThrowIfCancellationRequested();
        workspace.Commit(candidate);
        return Results.Ok(new { revision = workspace.Revision, report });
    }
    catch (Exception error) when (error is ArgumentException or NotSupportedException or InvalidDataException)
    {
        throw new WorkspaceException(400, error.Message);
    }
    finally { if (candidate != workspace.ProjectPath && File.Exists(candidate)) File.Delete(candidate); }
});

app.MapPost("/api/workspace/geometry/edit", async (HttpContext context, WorkspaceStore store, GeometryEditRequest request) =>
{
    var workspace = Current(context);
    string source = workspace.RequireProject();
    string candidate = workspace.NewPath();
    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
    timeoutCts.CancelAfter(store.Options.OperationTimeout);
    var stop = timeoutCts.Token;
    try
    {
        var settings = new CadEditSettings(
            request.Operation, request.VolumeTags, request.ToolVolumeTags,
            request.OriginX, request.OriginY, request.OriginZ,
            request.NormalX, request.NormalY, request.NormalZ,
            request.Tolerance, request.FaceTag,
            request.Dx, request.Dy, request.Dz,
            request.AxisX, request.AxisY, request.AxisZ, request.AngleDeg,
            request.Layers, request.Recombine);
        ProjectGmshOptions? optionsOverride = request.MaxSize is { } maxSize
            ? new(maxSize, request.MinSize, ParseGmshAlgorithm(request.Algorithm), request.Optimize ?? false, request.SecondOrder ?? false)
            : null;
        ProjectGmshStructuredOptions? structured = request.TransfiniteRecombine
            ? new(true, request.TransfiniteDivisions) : null;
        var report = await ProjectGeometry.EditAsync(source, candidate, settings, optionsOverride, structured, cancellationToken: stop);
        stop.ThrowIfCancellationRequested();
        workspace.Commit(candidate);
        return Results.Ok(new { revision = workspace.Revision, report });
    }
    catch (Exception error) when (error is ArgumentException or NotSupportedException or InvalidDataException)
    {
        throw new WorkspaceException(400, error.Message);
    }
    finally { if (candidate != workspace.ProjectPath && File.Exists(candidate)) File.Delete(candidate); }
});

app.MapGet("/api/workspace/geometry/export", async (HttpContext context, WorkspaceStore store, string? format, int? volumeTag, double? stlSize) =>
{
    var workspace = Current(context);
    string source = workspace.RequireProject();
    string fmt = (format ?? "step").Trim().ToLowerInvariant();
    if (fmt is not ("source" or "step" or "brep" or "iges" or "stl"))
        throw new WorkspaceException(400, "Choose source, step, brep, iges or stl for CAD export.");
    string outExt = fmt switch { "step" => ".step", "brep" => ".brep", "iges" => ".iges", "stl" => ".stl", _ => ".cad" };
    string temporary = workspace.NewPath(outExt);
    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
    timeoutCts.CancelAfter(store.Options.OperationTimeout);
    try
    {
        await ProjectGeometry.ExportCadAsync(source, temporary, fmt, volumeTag, stlSize, cancellationToken: timeoutCts.Token);
        string downloadName = volumeTag is { } tag
            ? $"geometry-vol{tag}-r{workspace.Revision}{(fmt == "source" ? "" : outExt)}"
            : $"geometry-r{workspace.Revision}{(fmt == "source" ? "" : outExt)}";
        if (fmt == "source")
        {
            var info = workspace.InspectGeometry();
            if (!string.IsNullOrWhiteSpace(info.FileName)) downloadName = info.FileName;
        }
        context.Response.ContentType = "application/octet-stream";
        context.Response.Headers.ContentDisposition = $"attachment; filename=\"{downloadName}\"";
        await context.Response.SendFileAsync(temporary, context.RequestAborted);
    }
    catch (Exception error) when (error is ArgumentException or NotSupportedException or InvalidDataException)
    {
        throw new WorkspaceException(400, error.Message);
    }
    finally { if (File.Exists(temporary)) File.Delete(temporary); }
});

app.MapPost("/api/workspace/mesh/append", async (HttpContext context, WorkspaceStore store) =>
{
    var workspace = Current(context);
    string source = workspace.RequireProject();
    string extension = context.Request.Headers["X-File-Extension"].ToString().ToLowerInvariant();
    if (extension is not (".inp" or ".mesh" or ".msh"))
        throw new WorkspaceException(400, "Append an INP, Medit MESH or ASCII Gmsh MSH 2.2 volume mesh file.");
    long maximum = workspace.OrdinaryUploadLimit();
    if (maximum == 0) throw new WorkspaceException(413, "Your account storage quota is full. Delete unused projects to free space.");
    string rawFileName = DecodeHeaderFileName(context.Request.Headers["X-File-Name"].ToString());
    string sourceFileName = DurableArtifactStore.SanitizeFileName(rawFileName, "append" + extension);
    string dialectName = context.Request.Headers["X-Inp-History-Dialect"].ToString();
    InpHistoryDialect dialect = dialectName.ToUpperInvariant() switch
    {
        "" or "CALCULIX" => InpHistoryDialect.Calculix,
        "ABAQUS" => InpHistoryDialect.Abaqus,
        _ => throw new WorkspaceException(400, "Choose Calculix or Abaqus INP history semantics.")
    };
    string upload = workspace.NewPath(extension), candidate = workspace.NewPath();
    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
    timeoutCts.CancelAfter(store.Options.OperationTimeout);
    var stop = timeoutCts.Token;
    try
    {
        await ReceiveAsync(context, upload, maximum, stop);
        var report = ProjectMeshAppend.AppendCopy(source, upload, candidate, dialect);
        stop.ThrowIfCancellationRequested();
        workspace.Commit(candidate, DurableArtifactStore.KindSourceImport, upload, sourceFileName);
        return Results.Ok(new { revision = workspace.Revision, report });
    }
    catch (Exception error) when (error is InvalidDataException or NotSupportedException or ArgumentException)
    {
        throw new WorkspaceException(400, error.Message + " The current project is unchanged.");
    }
    finally
    {
        if (File.Exists(upload)) File.Delete(upload);
        if (candidate != workspace.ProjectPath && File.Exists(candidate)) File.Delete(candidate);
    }
});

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
app.MapPost("/api/workspace/selection/faces-by-angle", (HttpContext context, FacesByAngleRequest request) =>
    Results.Ok(Current(context).Select(mesh => ProjectSurfaceSelection.FloodFacesByAngle(
        mesh, request.ElementId, request.Nodes, request.Angle))));
app.MapGet("/api/workspace/model/glyphs", (HttpContext context, string? step) =>
    Results.Ok(new { glyphs = Current(context).InspectModelGlyphs(step) }));
app.MapGet("/api/workspace/materials/library", (HttpContext context) =>
{
    var ws = Current(context);
    return Results.Ok(new { templates = ws.ListMaterialLibrary() });
});
app.MapPost("/api/workspace/materials/library", (HttpContext context, MaterialLibraryApplyRequest request) =>
{
    var ws = Current(context);
    RequireMatchingRevision(context, request.ExpectedRevision);
    ws.ApplyLibraryMaterial(request.TemplateId, request.Name, request.IncludePlastic, request.IncludeThermal);
    return Results.Ok(new { revision = ws.Revision });
});
app.MapPost("/api/workspace/unit-system", (HttpContext context, UnitSystemUpdateRequest request) =>
{
    var ws = Current(context);
    RequireMatchingRevision(context, request.ExpectedRevision);
    string updated = ws.SetUnitSystem(request.UnitSystem);
    return Results.Ok(new { revision = ws.Revision, unitSystem = updated });
});
app.MapGet("/api/workspace/keywords", (HttpContext context) =>
    Results.Ok(Current(context).ReadCalculixKeywords()));
app.MapPost("/api/workspace/keywords", (HttpContext context, CalculixKeywordsUpdateRequest request) =>
{
    var ws = Current(context);
    RequireMatchingRevision(context, request.ExpectedRevision);
    var result = ws.SaveCalculixKeywords(request.Entries ?? []);
    return Results.Ok(new { revision = ws.Revision, keywords = result });
});
app.MapGet("/api/workspace/jobs/preflight", (HttpContext context, AnalysisJobManager jobs) =>
    Results.Ok(new { report = jobs.PreFlightLint(Current(context)) }));

app.MapPost("/api/workspace/import", async (HttpContext context, WorkspaceStore store) =>
{
    var workspace = Current(context);
    string extension = context.Request.Headers["X-File-Extension"].ToString().ToLowerInvariant();
    bool isGeometry = ProjectGeometry.IsSupportedGeometryExtension(extension);
    if (extension is not (".pma" or ".inp" or ".mesh" or ".msh" or ".frd") && !isGeometry)
        throw new WorkspaceException(400, "Open a portable PMA project, standalone FRD results, CAD/STL geometry (STEP/IGES/BREP/GEO/STL), or import an INP, Medit MESH or ASCII Gmsh MSH 2.2 file.");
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
            workspace.SyncPostProcessingFromArchiveIfPresent();
            return Results.Ok(new { revision = workspace.Revision, importWarnings });
        }
        else if (standaloneFrd)
        {
            ProjectExternalResults.OpenStandaloneFrdCopy(candidate, upload, modelName: Path.GetFileNameWithoutExtension(sourceFileName));
            stop.ThrowIfCancellationRequested();
            workspace.Commit(candidate, DurableArtifactStore.KindResultFrd, upload, sourceFileName);
            workspace.RegisterResultSet(Path.GetFileNameWithoutExtension(sourceFileName), upload, null, "standalone-frd", activate: true);
            return Results.Ok(new { revision = workspace.Revision, importWarnings, standaloneResults = true });
        }
        else if (isGeometry)
        {
            var culture = System.Globalization.CultureInfo.InvariantCulture;
            string mesherHeader = context.Request.Headers["X-Mesh-Tool"].ToString();
            ProjectGeometry.ValidateRequestedMesher(string.IsNullOrWhiteSpace(mesherHeader) ? null : mesherHeader);
            string rawE = context.Request.Headers["X-Youngs-Modulus"].ToString();
            string rawNu = context.Request.Headers["X-Poissons-Ratio"].ToString();
            double e = 210000, nu = 0.3;
            if (!string.IsNullOrWhiteSpace(rawE) && !double.TryParse(rawE, culture, out e))
                throw new WorkspaceException(400, "Supply a finite elastic modulus for the imported geometry.");
            if (!string.IsNullOrWhiteSpace(rawNu) && !double.TryParse(rawNu, culture, out nu))
                throw new WorkspaceException(400, "Supply a finite Poisson ratio for the imported geometry.");
            string rawMax = context.Request.Headers["X-Mesh-Max-Size"].ToString().Trim();
            double maxSize;
            if (rawMax.Length == 0 || rawMax.Equals("auto", StringComparison.OrdinalIgnoreCase))
                maxSize = await ProjectGeometry.EstimateDefaultElementSizeAsync(upload, cancellationToken: stop);
            else if (!double.TryParse(rawMax, culture, out maxSize) || !double.IsFinite(maxSize) || maxSize <= 0)
                throw new WorkspaceException(400, "Maximum element size must be a positive finite number or auto.");
            string rawMin = context.Request.Headers["X-Mesh-Min-Size"].ToString().Trim();
            double? minSize = null;
            if (rawMin.Length > 0)
            {
                if (!double.TryParse(rawMin, culture, out double parsedMin) || !double.IsFinite(parsedMin) || parsedMin <= 0)
                    throw new WorkspaceException(400, "Minimum element size must be a positive finite number.");
                minSize = parsedMin;
            }
            var algo = ParseGmshAlgorithm(context.Request.Headers["X-Mesh-Algorithm"].ToString());
            bool secondOrder = context.Request.Headers["X-Mesh-Order"].ToString().Trim() is "2" or "quadratic" or "true";
            bool optimize = context.Request.Headers["X-Mesh-Optimize"].ToString().Trim().Equals("true", StringComparison.OrdinalIgnoreCase);
            bool structuredFlag = context.Request.Headers["X-Mesh-Structured"].ToString().Trim().Equals("true", StringComparison.OrdinalIgnoreCase);
            int? divisions = null;
            string rawDivs = context.Request.Headers["X-Mesh-Divisions"].ToString().Trim();
            if (rawDivs.Length > 0)
            {
                if (!int.TryParse(rawDivs, culture, out int parsedDivs))
                    throw new WorkspaceException(400, "Transfinite divisions must be an integer between 2 and 50.");
                divisions = parsedDivs;
            }
            var options = new ProjectGmshOptions(maxSize, minSize, algo, optimize, secondOrder);
            ProjectGmshStructuredOptions? structured = structuredFlag ? new(true, divisions) : null;
            var gmshJob = ProjectGmshImport.Prepare(upload, candidate, e, nu, options, structured, displayFileName: sourceFileName);
            var gmshResult = await gmshJob.RunAsync(stop);
            if (gmshResult.Status == ProjectGmshStatus.Cancelled) throw new OperationCanceledException("Geometry meshing was cancelled.");
            if (gmshResult.Status == ProjectGmshStatus.TimedOut) throw new TimeoutException("Geometry meshing timed out.");
            if (gmshResult.Status != ProjectGmshStatus.Succeeded)
            {
                string detail = gmshResult.Error is ArgumentException or NotSupportedException or InvalidDataException
                    ? gmshResult.Error.Message
                    : (extension == ".stl"
                        ? "STL volume meshing failed. Ensure the STL forms a closed, watertight solid."
                        : "Gmsh could not generate a valid 3D solid mesh for this CAD file.");
                throw new WorkspaceException(400, detail + " The current project is unchanged.");
            }
            stop.ThrowIfCancellationRequested();
            workspace.Commit(candidate, DurableArtifactStore.KindSourceImport, upload, sourceFileName);
            return Results.Ok(new { revision = workspace.Revision, importWarnings, geometryImport = true, maxElementSize = maxSize });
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
    catch (Exception error) when (isGeometry && error is ArgumentException or NotSupportedException or InvalidDataException)
    {
        throw new WorkspaceException(400, error.Message + " The current project is unchanged.");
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
        int revBeforeMat = workspace.Revision;
        var receipt = workspace.Create(new MaterialCreateCommand(Guid.NewGuid(), workspace.Revision, edit.Name!,
            edit.E ?? throw new ArgumentException("Supply E."), edit.Nu ?? throw new ArgumentException("Supply nu.")));
        workspace.RecordEditToJournal(edit, revBeforeMat, workspace.Revision);
        return Results.Ok(new { revision = workspace.Revision, receipt });
    }
    if (edit.Action == "section-assign")
    {
        int revBeforeSec = workspace.Revision;
        var receipt = workspace.Assign(new MaterialAssignCommand(Guid.NewGuid(), workspace.Revision, edit.Name!, workspace.MaterialId(edit.Region)));
        workspace.RecordEditToJournal(edit, revBeforeSec, workspace.Revision);
        return Results.Ok(new { revision = workspace.Revision, receipt });
    }
    int revBeforeEdit = workspace.Revision;
    string candidate = workspace.NewPath();
    try { workspace.Edit(edit, candidate); workspace.Commit(candidate); workspace.RecordEditToJournal(edit, revBeforeEdit, workspace.Revision); }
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
        workspace.RegisterResultSet(Path.GetFileNameWithoutExtension(resultFileName), upload, null, "external-frd", activate: true);
        return Results.Ok(new { revision = workspace.Revision, resultSets = workspace.ListResultSets() });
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
        workspace.AttachDatToActiveResultSet(upload, datFileName);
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

// -----------------------------------------------------------------------------
// M09 Advanced Post-Processing Endpoints (M09-T01, M09-T02, M09-T03)
// -----------------------------------------------------------------------------

app.MapGet("/api/workspace/results/postprocess", (HttpContext context) =>
    Results.Ok(Current(context).GetPostProcessingOverview()));

app.MapGet("/api/workspace/results/sets", (HttpContext context) =>
    Results.Ok(new { resultSets = Current(context).ListResultSets() }));

app.MapPost("/api/workspace/results/sets", async (HttpContext context, WorkspaceStore store) =>
{
    var workspace = Current(context);
    workspace.RequireProject();
    string upload = workspace.NewPath(".frd");
    long limit = workspace.OrdinaryUploadLimit();
    if (limit == 0) throw new WorkspaceException(413, "Your account storage quota is full. Delete unused projects to free space.");
    string resultFileName = DurableArtifactStore.SanitizeFileName(DecodeHeaderFileName(context.Request.Headers["X-File-Name"].ToString()), "results.frd");
    string setName = DecodeHeaderFileName(context.Request.Headers["X-Result-Set-Name"].ToString());
    if (string.IsNullOrWhiteSpace(setName)) setName = Path.GetFileNameWithoutExtension(resultFileName);
    bool activate = !string.Equals(context.Request.Headers["X-Activate"].ToString(), "false", StringComparison.OrdinalIgnoreCase);
    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
    timeoutCts.CancelAfter(store.Options.OperationTimeout);
    var stop = timeoutCts.Token;
    try
    {
        await ReceiveAsync(context, upload, limit, stop);
        var record = workspace.RegisterResultSet(setName, upload, null, "result-set-upload", activate);
        return Results.Ok(new { revision = workspace.Revision, resultSetId = record.ResultSetId, name = record.Name, resultSets = workspace.ListResultSets() });
    }
    finally { if (File.Exists(upload)) File.Delete(upload); }
});

app.MapPost("/api/workspace/results/sets/{resultSetId:guid}/activate", (HttpContext context, Guid resultSetId) =>
{
    var workspace = Current(context);
    workspace.ActivateResultSet(resultSetId);
    return Results.Ok(new { revision = workspace.Revision, activeResultSetId = resultSetId, resultSets = workspace.ListResultSets() });
});

app.MapPost("/api/workspace/results/sets/{resultSetId:guid}/rename", (HttpContext context, Guid resultSetId, ResultSetRenameRequest request) =>
{
    var workspace = Current(context);
    workspace.RenameResultSet(resultSetId, request.Name);
    return Results.Ok(new { resultSets = workspace.ListResultSets() });
});

app.MapDelete("/api/workspace/results/sets/{resultSetId:guid}", (HttpContext context, Guid resultSetId) =>
{
    var workspace = Current(context);
    workspace.DeleteResultSet(resultSetId);
    return Results.Ok(new { resultSets = workspace.ListResultSets() });
});

app.MapPost("/api/workspace/results/complex", (HttpContext context, ComplexSettingsRequest request) =>
    Results.Ok(Current(context).SetComplexSettings(request.Type, request.AngleDeg)));

app.MapPost("/api/workspace/results/derived-fields/add", (HttpContext context, DerivedFieldDefinition request) =>
    Results.Ok(Current(context).MutateDerivedField((p, s) => ProjectAdvancedPostProcessing.AddDerivedField(p, s, request))));

app.MapPost("/api/workspace/results/derived-fields/replace", (HttpContext context, DerivedFieldReplaceRequest request) =>
    Results.Ok(Current(context).MutateDerivedField((p, s) => ProjectAdvancedPostProcessing.ReplaceDerivedField(p, s, request.ExistingName, request.Definition))));

app.MapPost("/api/workspace/results/derived-fields/rename", (HttpContext context, DerivedRenameRequest request) =>
    Results.Ok(Current(context).MutateDerivedField((p, s) => ProjectAdvancedPostProcessing.RenameDerivedField(p, s, request.OldName, request.NewName))));

app.MapPost("/api/workspace/results/derived-fields/duplicate", (HttpContext context, DerivedDuplicateRequest request) =>
    Results.Ok(Current(context).MutateDerivedField((p, s) => ProjectAdvancedPostProcessing.DuplicateDerivedField(p, s, request.SourceName, request.CopyName))));

app.MapPost("/api/workspace/results/derived-fields/remove-components", (HttpContext context, DerivedRemoveComponentsRequest request) =>
    Results.Ok(Current(context).MutateDerivedField((p, s) => ProjectAdvancedPostProcessing.RemoveDerivedFieldComponents(p, s, request.FieldName, request.Components))));

app.MapPost("/api/workspace/results/derived-fields/delete", (HttpContext context, DerivedDeleteRequest request) =>
    Results.Ok(Current(context).MutateDerivedField((_, s) => ProjectAdvancedPostProcessing.DeleteDerivedField(s, request.Name))));

app.MapGet("/api/workspace/results/field-export", async (HttpContext context, string field, int step, int increment, string? delimiter) =>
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
    byte[] bytes = workspace.ExportFieldCsv(field, step, increment, sep);
    context.Response.ContentType = sep == "\t" ? "text/tab-separated-values; charset=utf-8" : "text/csv; charset=utf-8";
    string safeField = DurableArtifactStore.SanitizeFileName(field, "field");
    context.Response.Headers.ContentDisposition = $"attachment; filename=\"{safeField}-s{step}-i{increment}.{ext}\"";
    await context.Response.Body.WriteAsync(bytes, context.RequestAborted);
});

app.MapPost("/api/workspace/results/derived-histories/add", (HttpContext context, DerivedHistoryDefinition request) =>
    Results.Ok(Current(context).MutateDerivedHistory((p, s, rs) => ProjectAdvancedPostProcessing.AddDerivedHistory(p, s, request, rs))));

app.MapPost("/api/workspace/results/derived-histories/replace", (HttpContext context, DerivedHistoryReplaceRequest request) =>
    Results.Ok(Current(context).MutateDerivedHistory((p, s, rs) => ProjectAdvancedPostProcessing.ReplaceDerivedHistory(p, s, request.ExistingName, request.Definition, rs))));

app.MapPost("/api/workspace/results/derived-histories/rename", (HttpContext context, DerivedRenameRequest request) =>
    Results.Ok(Current(context).MutateDerivedHistory((p, s, rs) => ProjectAdvancedPostProcessing.RenameDerivedHistory(p, s, request.OldName, request.NewName, rs))));

app.MapPost("/api/workspace/results/derived-histories/duplicate", (HttpContext context, DerivedDuplicateRequest request) =>
    Results.Ok(Current(context).MutateDerivedHistory((p, s, rs) => ProjectAdvancedPostProcessing.DuplicateDerivedHistory(p, s, request.SourceName, request.CopyName, rs))));

app.MapPost("/api/workspace/results/derived-histories/delete", (HttpContext context, DerivedDeleteRequest request) =>
    Results.Ok(Current(context).MutateDerivedHistory((_, s, rs) => ProjectAdvancedPostProcessing.DeleteDerivedHistory(s, request.Name, rs))));

app.MapGet("/api/workspace/results/history-journal", (HttpContext context) =>
    Results.Ok(new { journal = Current(context).PostProcessing.HistoryJournal }));

app.MapPost("/api/workspace/results/history-journal/replay", (HttpContext context, HistoryJournalReplayRequest? request) =>
{
    var (overview, report) = Current(context).ReplayHistoryJournal(request?.Journal);
    return Results.Ok(new { postProcessing = overview, report });
});

app.MapPost("/api/workspace/results/history-journal/clear", (HttpContext context) =>
    Results.Ok(Current(context).ClearHistoryJournal()));

app.MapGet("/api/workspace/results/annotations", (HttpContext context, int field, double? scale) =>
    Results.Ok(new { annotations = Current(context).ResolveAnnotations(field, scale ?? 0) }));

app.MapPost("/api/workspace/results/annotations", (HttpContext context, ResultAnnotationDefinition request) =>
    Results.Ok(Current(context).UpsertAnnotation(request)));

app.MapDelete("/api/workspace/results/annotations/{id}", (HttpContext context, string id) =>
    Results.Ok(Current(context).DeleteAnnotation(id)));

app.MapPost("/api/workspace/results/transformations", (HttpContext context, ResultTransformationDefinition request) =>
    Results.Ok(Current(context).UpsertTransformation(request)));

app.MapDelete("/api/workspace/results/transformations/{name}", (HttpContext context, string name) =>
    Results.Ok(Current(context).DeleteTransformation(name)));

app.MapPost("/api/workspace/results/view-settings", (HttpContext context, ResultViewSettings request) =>
    Results.Ok(Current(context).UpdateViewSettings(request)));

app.MapPost("/api/workspace/results/exploded-view", (HttpContext context, ExplodedViewRequest request) =>
    Results.Ok(Current(context).ComputeExplodedView(request)));

// =========================================================================
// M10: Composites, Material Orientations, Parameters, Discrete XML & Ply Layers
// =========================================================================

static CaeGlobals.RegionTypeEnum ParseShellRegionType(string? raw)
{
    if (string.IsNullOrWhiteSpace(raw))
        throw new WorkspaceException(400, "Argument 'regionType' is required (PartName or ElementSetName).");
    if (!Enum.TryParse<CaeGlobals.RegionTypeEnum>(raw.Trim(), ignoreCase: true, out var value) ||
        value is not (CaeGlobals.RegionTypeEnum.PartName or CaeGlobals.RegionTypeEnum.ElementSetName))
        throw new WorkspaceException(400, $"Invalid regionType '{raw}'. Expected PartName or ElementSetName.");
    return value;
}

static CaeGlobals.RegionTypeEnum? ParseOptionalShellRegionType(string? raw)
    => string.IsNullOrWhiteSpace(raw) ? null : ParseShellRegionType(raw);

object CompositeMutationResult(HttpContext context, object? extra = null)
{
    var workspace = Current(context);
    var session = CurrentSession(context);
    return new
    {
        workspace = workspace.Describe(session),
        composites = workspace.CompositeOverview(),
        glyphs = workspace.OrientationGlyphs(),
        extra
    };
}

app.MapGet("/api/workspace/composites", (HttpContext context) =>
{
    var workspace = Current(context);
    return Results.Ok(new
    {
        composites = workspace.CompositeOverview(),
        glyphs = workspace.OrientationGlyphs()
    });
});

app.MapGet("/api/workspace/composites/orientation-glyphs", (HttpContext context, string? orientation) =>
    Results.Ok(new { glyphs = Current(context).OrientationGlyphs(orientation) }));

app.MapGet("/api/workspace/results/composite-layers", (HttpContext context) =>
    Results.Ok(Current(context).CompositeLayers()));

app.MapPost("/api/workspace/composites/lamina", (HttpContext context, LaminaSaveRequest req) =>
{
    Current(context).RunCompositeEdit((src, dst) =>
        ProjectComposites.SaveElasticLaminaCopy(src, dst, req.Name, req.E1, req.E2, req.Nu12, req.G12, req.G13, req.G23, req.Density));
    return Results.Ok(CompositeMutationResult(context));
});

app.MapPost("/api/workspace/composites/strength", (HttpContext context, CompositeStrengthRequest req) =>
{
    Current(context).RunCompositeEdit((src, dst) =>
        ProjectComposites.SaveCompositeStrengthCopy(src, dst, req.MaterialName, req.Xt, req.Xc, req.Yt, req.Yc, req.S12, req.S23, req.F12));
    return Results.Ok(CompositeMutationResult(context));
});

app.MapPost("/api/workspace/composites/strength/delete", (HttpContext context, CompositeStrengthDeleteRequest req) =>
{
    Current(context).RunCompositeEdit((src, dst) =>
        ProjectComposites.RemoveCompositeStrengthCopy(src, dst, req.MaterialName));
    return Results.Ok(CompositeMutationResult(context));
});

app.MapPost("/api/workspace/composites/parameter/add", (HttpContext context, ParameterSaveRequest req) =>
{
    Current(context).RunCompositeEdit((src, dst) =>
        ProjectComposites.AddParameterCopy(src, dst, req.Name, req.Value));
    return Results.Ok(CompositeMutationResult(context));
});

app.MapPost("/api/workspace/composites/parameter/replace", (HttpContext context, ParameterSaveRequest req) =>
{
    Current(context).RunCompositeEdit((src, dst) =>
        ProjectComposites.ReplaceParameterCopy(src, dst, req.Name, req.Value));
    return Results.Ok(CompositeMutationResult(context));
});

app.MapPost("/api/workspace/composites/parameter/delete", (HttpContext context, ParameterDeleteRequest req) =>
{
    Current(context).RunCompositeEdit((src, dst) =>
        ProjectComposites.RemoveParameterCopy(src, dst, req.Name));
    return Results.Ok(CompositeMutationResult(context));
});

app.MapPost("/api/workspace/composites/parameters/regenerate", (HttpContext context, ParameterRegenerateRequest req) =>
{
    int updated = Current(context).RunCompositeEdit((src, dst) =>
        ProjectComposites.RegenerateParametersCopy(src, dst, req.Overrides));
    return Results.Ok(CompositeMutationResult(context, new { updatedCount = updated }));
});

app.MapPost("/api/workspace/composites/element-type", (HttpContext context, ShellElementTypeRequest req) =>
{
    Current(context).RunCompositeEdit((src, dst) =>
        ProjectComposites.SetPartShellElementTypeCopy(src, dst, req.Parts, req.TopologyKind, req.ElementType));
    return Results.Ok(CompositeMutationResult(context));
});

app.MapPost("/api/workspace/composites/shell-section/add", (HttpContext context, ShellSectionAddRequest req) =>
{
    var rt = ParseShellRegionType(req.RegionType);
    Current(context).RunCompositeEdit((src, dst) =>
        ProjectComposites.AddShellSectionCopy(src, dst, req.Name, req.MaterialName, rt, req.RegionName, req.Thickness, req.Offset, req.Angle));
    return Results.Ok(CompositeMutationResult(context));
});

app.MapPost("/api/workspace/composites/shell-section/replace", (HttpContext context, ShellSectionReplaceRequest req) =>
{
    var rt = ParseOptionalShellRegionType(req.RegionType);
    Current(context).RunCompositeEdit((src, dst) =>
        ProjectComposites.ReplaceShellSectionCopy(src, dst, req.ExistingName, req.NewName, req.MaterialName, rt, req.RegionName, req.Thickness, req.Offset, req.Angle));
    return Results.Ok(CompositeMutationResult(context));
});

app.MapPost("/api/workspace/composites/composite-section/add", (HttpContext context, CompositeSectionAddRequest req) =>
{
    var rt = ParseShellRegionType(req.RegionType);
    Current(context).RunCompositeEdit((src, dst) =>
        ProjectComposites.AddCompositeShellSectionCopy(src, dst, req.Name, rt, req.RegionName, req.Layers, req.Symmetric, req.Offset));
    return Results.Ok(CompositeMutationResult(context));
});

app.MapPost("/api/workspace/composites/composite-section/replace", (HttpContext context, CompositeSectionReplaceRequest req) =>
{
    var rt = ParseOptionalShellRegionType(req.RegionType);
    Current(context).RunCompositeEdit((src, dst) =>
        ProjectComposites.ReplaceCompositeShellSectionCopy(src, dst, req.ExistingName, req.NewName, rt, req.RegionName, req.Layers, req.Symmetric, req.Offset));
    return Results.Ok(CompositeMutationResult(context));
});

app.MapPost("/api/workspace/composites/section/active", (HttpContext context, CompositeSectionActiveRequest req) =>
{
    Current(context).RunCompositeEdit((src, dst) =>
        ProjectComposites.SetSectionActiveCopy(src, dst, req.Name, req.Active));
    return Results.Ok(CompositeMutationResult(context));
});

app.MapPost("/api/workspace/composites/section/delete", (HttpContext context, CompositeSectionDeleteRequest req) =>
{
    Current(context).RunCompositeEdit((src, dst) =>
        ProjectComposites.RemoveSectionCopy(src, dst, req.Name));
    return Results.Ok(CompositeMutationResult(context));
});

app.MapPost("/api/workspace/composites/orientation/add", (HttpContext context, OrientationAddRequest req) =>
{
    var rt = ParseShellRegionType(req.RegionType);
    Current(context).RunCompositeEdit((src, dst) =>
        ProjectComposites.AddOrientationCopy(src, dst, req.Name, rt, req.RegionName, req.CoordinateSystemName, req.ReferenceAxis, req.RotationAngleDeg, req.SymbolDensity));
    return Results.Ok(CompositeMutationResult(context));
});

app.MapPost("/api/workspace/composites/orientation/replace", (HttpContext context, OrientationReplaceRequest req) =>
{
    var rt = ParseOptionalShellRegionType(req.RegionType);
    Current(context).RunCompositeEdit((src, dst) =>
        ProjectComposites.ReplaceOrientationCopy(src, dst, req.ExistingName, rt, req.RegionName, req.CoordinateSystemName, req.ReferenceAxis, req.RotationAngleDeg, req.SymbolDensity));
    return Results.Ok(CompositeMutationResult(context));
});

app.MapPost("/api/workspace/composites/orientation/rename", (HttpContext context, OrientationRenameRequest req) =>
{
    Current(context).RunCompositeEdit((src, dst) =>
        ProjectComposites.RenameOrientationCopy(src, dst, req.OldName, req.NewName));
    return Results.Ok(CompositeMutationResult(context));
});

app.MapPost("/api/workspace/composites/orientation/duplicate", (HttpContext context, OrientationDuplicateRequest req) =>
{
    Current(context).RunCompositeEdit((src, dst) =>
        ProjectComposites.DuplicateOrientationCopy(src, dst, req.SourceName, req.CopyName));
    return Results.Ok(CompositeMutationResult(context));
});

app.MapPost("/api/workspace/composites/orientation/active", (HttpContext context, OrientationActiveRequest req) =>
{
    Current(context).RunCompositeEdit((src, dst) =>
        ProjectComposites.SetOrientationActiveCopy(src, dst, req.Name, req.Active));
    return Results.Ok(CompositeMutationResult(context));
});

app.MapPost("/api/workspace/composites/orientation/delete", (HttpContext context, OrientationDeleteRequest req) =>
{
    Current(context).RunCompositeEdit((src, dst) =>
        ProjectComposites.RemoveOrientationCopy(src, dst, req.Name));
    return Results.Ok(CompositeMutationResult(context));
});

app.MapPost("/api/workspace/composites/discrete-orientations-xml", (HttpContext context, DiscreteOrientationsXmlRequest req) =>
{
    var rt = ParseShellRegionType(req.RegionType);
    var report = Current(context).RunCompositeEdit((src, dst) =>
        ProjectComposites.ImportDiscreteOrientationsXmlCopy(src, dst, req.XmlContent, rt, req.RegionName, req.MaterialName, req.Prefix ?? "DiscreteZone", req.Symmetric));
    return Results.Ok(CompositeMutationResult(context, new { report }));
});

app.MapGet("/api/workspace/solvers", (AnalysisJobManager jobs) => Results.Ok(jobs.Capabilities()));

app.MapGet("/api/workspace/jobs", (HttpContext context, AnalysisJobManager jobs) =>
{
    var workspace = Current(context);
    var session = CurrentSession(context);
    return Results.Ok(new
    {
        solvers = jobs.Capabilities(),
        jobs = jobs.List(session.OwnerId, workspace.ProjectId, workspace.JobsDirectory)
    });
});

app.MapPost("/api/workspace/jobs", (HttpContext context, AnalysisJobManager jobs, AnalysisJobStartRequest? request) =>
{
    var workspace = Current(context);
    var started = jobs.Start(workspace, request ?? new());
    return Results.Ok(new { job = started });
});

app.MapGet("/api/workspace/jobs/{jobId:guid}", (HttpContext context, AnalysisJobManager jobs, Guid jobId) =>
{
    var workspace = Current(context);
    var session = CurrentSession(context);
    return Results.Ok(new { job = jobs.Get(session.OwnerId, workspace.ProjectId, workspace.JobsDirectory, jobId) });
});

app.MapPost("/api/workspace/jobs/{jobId:guid}/cancel", (HttpContext context, AnalysisJobManager jobs, Guid jobId) =>
{
    var workspace = Current(context);
    var session = CurrentSession(context);
    return Results.Ok(new { job = jobs.Cancel(session.OwnerId, workspace.ProjectId, workspace.JobsDirectory, jobId) });
});

app.MapPost("/api/workspace/jobs/{jobId:guid}/open-results", (HttpContext context, AnalysisJobManager jobs, Guid jobId) =>
{
    var workspace = Current(context);
    var (revision, job) = jobs.OpenResults(workspace, jobId);
    return Results.Ok(new { revision, job });
});

// --- Vertex-morphing thickness optimization (single-step v1, PARDISO + PaStiX) ---
app.MapPost("/api/workspace/optimize/upload-inp", async (HttpContext context, WorkspaceStore store, OptimizationJobManager optim) =>
{
    var workspace = Current(context);
    long maximum = workspace.OrdinaryUploadLimit();
    if (maximum == 0) throw new WorkspaceException(413, "Your account storage quota is full. Delete unused projects to free space.");
    string rawFileName = DecodeHeaderFileName(context.Request.Headers["X-File-Name"].ToString());
    string sourceFileName = DurableArtifactStore.SanitizeFileName(rawFileName, "model.inp");
    if (!sourceFileName.EndsWith(".inp", StringComparison.OrdinalIgnoreCase))
        sourceFileName = Path.ChangeExtension(sourceFileName, ".inp");
    string upload = workspace.NewPath(".inp"), candidate = workspace.NewPath();
    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
    timeoutCts.CancelAfter(store.Options.OperationTimeout);
    var stop = timeoutCts.Token;
    try
    {
        await ReceiveAsync(context, upload, maximum, stop);
        // Validate verbatim INP deck first
        _ = InpOptimizationScanner.Scan(upload, sourceFileName);
        long uploadBytes = new FileInfo(upload).Length;
        string[] importWarnings;
        if (uploadBytes > 32L * 1024 * 1024)
        {
            // Large .inp (> 32 MiB): avoid double-parsing solver cards since 03 Optimize preserves the verbatim .inp for CalculiX.
            importWarnings = ProjectMeshImport.ImportMeshOnlyWithReport(upload, candidate, 210000, 0.3);
        }
        else
        {
            try
            {
                importWarnings = ProjectMeshImport.ImportWithReport(upload, candidate, 210000, 0.3, InpHistoryDialect.Calculix);
            }
            catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or ArgumentException)
            {
                // Fall back to solid-mesh-only viewport visualization while keeping the verbatim .inp intact for CalculiX.
                if (File.Exists(candidate)) File.Delete(candidate);
                importWarnings = ProjectMeshImport.ImportMeshOnlyWithReport(upload, candidate, 210000, 0.3);
            }
        }
        stop.ThrowIfCancellationRequested();
        workspace.Commit(candidate, DurableArtifactStore.KindSourceImport, upload, sourceFileName);
        return Results.Ok(new
        {
            revision = workspace.Revision,
            importWarnings,
            inspection = optim.Inspect(workspace)
        });
    }
    catch (Exception error) when (error is InvalidDataException or NotSupportedException or ArgumentException)
    {
        throw new WorkspaceException(400, error.Message + " The current project is unchanged.");
    }
    finally
    {
        if (File.Exists(upload)) File.Delete(upload);
        if (candidate != workspace.ProjectPath && File.Exists(candidate)) File.Delete(candidate);
    }
});

app.MapGet("/api/workspace/optimize/inspect", (HttpContext context, OptimizationJobManager optim) =>
    Results.Ok(optim.Inspect(Current(context))));
app.MapPost("/api/workspace/optimize/bind-active", (HttpContext context, OptimizationJobManager optim) =>
{
    var workspace = Current(context);
    var inspection = optim.BindActiveProject(workspace);
    return Results.Ok(new { revision = workspace.Revision, inspection });
});
app.MapPost("/api/workspace/contacts/auto-detect", (HttpContext context, ContactAutoDetectRequest request) =>
{
    var ws = Current(context);
    if (!request.CreateInModel)
    {
        var preview = ws.ReadModel(model => ProjectContactSearch.Detect(model, request.Tolerance, request.AngleDeg, request.GroupByParts));
        return Results.Ok(new { revision = ws.Revision, report = preview });
    }
    RequireMatchingRevision(context, request.ExpectedRevision);
    var report = ws.RunCompositeEdit((src, dst) =>
        ProjectContactSearch.AutoDetectAndCreateCopy(src, dst, request.Tolerance, request.AngleDeg, request.GroupByParts, request.FrictionCoefficient));
    return Results.Ok(new { revision = ws.Revision, report });
});

app.MapPost("/api/workspace/optimize/preview", (HttpContext context, OptimizationJobManager optim, OptimizationPreviewRequest request) =>
    Results.Ok(optim.PreviewMorph(Current(context), request)));

app.MapGet("/api/workspace/optimize/jobs", (HttpContext context, OptimizationJobManager optim) =>
{
    var workspace = Current(context);
    var session = CurrentSession(context);
    return Results.Ok(new { jobs = optim.List(session.OwnerId, workspace.ProjectId, workspace.JobsDirectory) });
});

app.MapPost("/api/workspace/optimize/jobs", (HttpContext context, OptimizationJobManager optim, OptimizationJobStartRequest request) =>
{
    var workspace = Current(context);
    var started = optim.Start(workspace, request);
    return Results.Ok(new { job = started });
});

app.MapGet("/api/workspace/optimize/jobs/{jobId:guid}", (HttpContext context, OptimizationJobManager optim, Guid jobId) =>
{
    var workspace = Current(context);
    var session = CurrentSession(context);
    return Results.Ok(new { job = optim.Get(session.OwnerId, workspace.ProjectId, workspace.JobsDirectory, jobId) });
});

app.MapPost("/api/workspace/optimize/jobs/{jobId:guid}/cancel", (HttpContext context, OptimizationJobManager optim, Guid jobId) =>
{
    var workspace = Current(context);
    var session = CurrentSession(context);
    return Results.Ok(new { job = optim.Cancel(session.OwnerId, workspace.ProjectId, workspace.JobsDirectory, jobId) });
});

app.MapPost("/api/workspace/optimize/jobs/{jobId:guid}/verify", (HttpContext context, OptimizationJobManager optim, Guid jobId) =>
{
    var workspace = Current(context);
    return Results.Ok(new { job = optim.StartVerification(workspace, jobId) });
});

app.MapPost("/api/workspace/optimize/jobs/{jobId:guid}/open-iteration/{iteration:int}", (HttpContext context, OptimizationJobManager optim, Guid jobId, int iteration) =>
{
    var workspace = Current(context);
    var (revision, job) = optim.OpenIterationFrd(workspace, jobId, iteration);
    return Results.Ok(new { revision, job, iteration });
});
app.MapPost("/api/workspace/optimize/jobs/{jobId:guid}/promote-to-model", (HttpContext context, OptimizationJobManager optim, Guid jobId, PromoteIterationRequest? request) =>
{
    var workspace = Current(context);
    var (revision, iteration, job) = optim.PromoteIterationToModel(workspace, jobId, request?.Iteration);
    return Results.Ok(new { revision, iteration, job });
});

app.MapGet("/api/workspace/optimize/jobs/{jobId:guid}/export-inp", async (HttpContext context, OptimizationJobManager optim, Guid jobId, int? iteration) =>
{
    var workspace = Current(context);
    var session = CurrentSession(context);
    var (tempPath, fileName) = optim.ExportPatchedInpToTempFile(session.OwnerId, workspace.ProjectId, workspace.JobsDirectory, jobId, iteration);
    try
    {
        context.Response.ContentType = "application/octet-stream";
        context.Response.Headers.ContentDisposition = $"attachment; filename=\"{fileName}\"";
        await context.Response.SendFileAsync(tempPath, context.RequestAborted);
    }
    finally
    {
        if (File.Exists(tempPath)) File.Delete(tempPath);
    }
});

app.MapGet("/api/workspace/download/code-aster", async (HttpContext context) =>
{
    var workspace = Current(context);
    byte[] zipBytes = workspace.BuildCodeAsterHandoffZip();
    context.Response.ContentType = "application/zip";
    context.Response.Headers.ContentDisposition = $"attachment; filename=analysis-r{workspace.Revision}-code-aster.zip";
    await context.Response.Body.WriteAsync(zipBytes, context.RequestAborted);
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
        string temporaryPma = workspace.NewPath(".pma");
        try
        {
            string downloadPath = workspace.ExportDownloadWithPostProcessing(temporaryPma);
            await context.Response.SendFileAsync(downloadPath, context.RequestAborted);
        }
        finally { if (File.Exists(temporaryPma)) File.Delete(temporaryPma); }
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

// --- M11: User Plugin Library, CalculiX Domain Harness, AI BYOK Assistant, Coding-Agent Bundles, & MCP Server ---

string OriginBaseUrl(HttpContext context) => $"{context.Request.Scheme}://{context.Request.Host}";

app.MapGet("/api/plugins/templates", () => Results.Ok(new { templates = DurablePluginStore.StarterTemplates }));

app.MapGet("/api/plugins", (HttpContext context, WorkspaceStore store) =>
{
    var session = CurrentSession(context);
    return Results.Ok(new
    {
        activeProjectId = session.ActiveProjectId,
        plugins = store.Plugins.List(session.OwnerId, session.ActiveProjectId),
        templates = DurablePluginStore.StarterTemplates,
        tools = WorkspaceToolExecutor.Tools.Select(t => new { t.Name, t.Description, t.RequiredPermission, t.MutatesState }),
    });
});

app.MapGet("/api/plugins/{slug}", (HttpContext context, WorkspaceStore store, string slug) =>
{
    var session = CurrentSession(context);
    var plugin = store.Plugins.Find(session.OwnerId, slug)
        ?? throw new WorkspaceException(404, $"Plugin '{slug}' was not found.");
    return Results.Ok(new { plugin });
});

app.MapPost("/api/plugins", (HttpContext context, WorkspaceStore store, PluginSaveRequest req) =>
{
    var session = CurrentSession(context);
    Guid? pinId = req.PinToActiveProject ? session.ActiveProjectId : null;
    var saved = store.Plugins.Save(session.OwnerId, req.Plugin, pinId);
    return Results.Ok(new { plugin = saved, plugins = store.Plugins.List(session.OwnerId, session.ActiveProjectId) });
});

app.MapPost("/api/plugins/from-template", (HttpContext context, WorkspaceStore store, PluginFromTemplateRequest req) =>
{
    var session = CurrentSession(context);
    Guid? pinId = req.PinToActiveProject ? session.ActiveProjectId : null;
    var saved = store.Plugins.InstantiateTemplate(session.OwnerId, req.TemplateId, req.CustomSlug, pinId);
    return Results.Ok(new { plugin = saved, plugins = store.Plugins.List(session.OwnerId, session.ActiveProjectId) });
});

app.MapPost("/api/plugins/{slug}/duplicate", (HttpContext context, WorkspaceStore store, string slug, PluginDuplicateRequest? req) =>
{
    var session = CurrentSession(context);
    try
    {
        var copy = store.Plugins.Duplicate(session.OwnerId, slug, req?.NewSlug, req?.NewName);
        return Results.Ok(new { plugin = copy, plugins = store.Plugins.List(session.OwnerId, session.ActiveProjectId) });
    }
    catch (KeyNotFoundException ex) { throw new WorkspaceException(404, ex.Message); }
});

app.MapPost("/api/plugins/{slug}/enabled", (HttpContext context, WorkspaceStore store, string slug, PluginEnabledRequest req) =>
{
    var session = CurrentSession(context);
    try
    {
        var updated = store.Plugins.SetEnabled(session.OwnerId, slug, req.Enabled);
        return Results.Ok(new { plugin = updated, plugins = store.Plugins.List(session.OwnerId, session.ActiveProjectId) });
    }
    catch (KeyNotFoundException ex) { throw new WorkspaceException(404, ex.Message); }
});

app.MapPost("/api/plugins/{slug}/pin", (HttpContext context, WorkspaceStore store, string slug, PluginPinRequest req) =>
{
    var session = CurrentSession(context);
    Guid projectId = req.ProjectId ?? session.ActiveProjectId
        ?? throw new WorkspaceException(409, "Open or select a project before pinning a plugin.");
    store.Durable.RequireOwnedProject(session.OwnerId, projectId);
    try
    {
        var updated = store.Plugins.SetProjectPin(session.OwnerId, slug, projectId, req.Pinned);
        return Results.Ok(new { plugin = updated, plugins = store.Plugins.List(session.OwnerId, session.ActiveProjectId) });
    }
    catch (KeyNotFoundException ex) { throw new WorkspaceException(404, ex.Message); }
});

app.MapDelete("/api/plugins/{slug}", (HttpContext context, WorkspaceStore store, string slug) =>
{
    var session = CurrentSession(context);
    try
    {
        store.Plugins.Delete(session.OwnerId, slug);
        return Results.Ok(new { plugins = store.Plugins.List(session.OwnerId, session.ActiveProjectId) });
    }
    catch (KeyNotFoundException ex) { throw new WorkspaceException(404, ex.Message); }
});

app.MapGet("/api/plugins/{slug}/export", async (HttpContext context, WorkspaceStore store, string slug) =>
{
    var session = CurrentSession(context);
    byte[] bytes;
    try { bytes = store.Plugins.ExportZip(session.OwnerId, slug); }
    catch (KeyNotFoundException ex) { throw new WorkspaceException(404, ex.Message); }
    context.Response.ContentType = "application/zip";
    context.Response.Headers.ContentDisposition = $"attachment; filename=\"{slug}.pmplugin.zip\"";
    await context.Response.Body.WriteAsync(bytes, context.RequestAborted);
});

app.MapPost("/api/plugins/import", async (HttpContext context, WorkspaceStore store) =>
{
    var session = CurrentSession(context);
    using var ms = new MemoryStream();
    byte[] buf = new byte[32 * 1024];
    int n;
    while ((n = await context.Request.Body.ReadAsync(buf, context.RequestAborted)) > 0)
    {
        if (ms.Length + n > DurablePluginStore.MaxZipBytes)
            throw new WorkspaceException(413, $"Plugin archive exceeds {DurablePluginStore.MaxZipBytes / 1024} KiB limit.");
        ms.Write(buf, 0, n);
    }
    var imported = store.Plugins.ImportZip(session.OwnerId, ms.ToArray(), session.ActiveProjectId);
    return Results.Ok(new { plugin = imported, plugins = store.Plugins.List(session.OwnerId, session.ActiveProjectId) });
});

app.MapPost("/api/plugins/{slug}/run", async (HttpContext context, WorkspaceStore store, string slug, PluginRunRequest? req) =>
{
    var session = CurrentSession(context);
    var plugin = store.Plugins.Find(session.OwnerId, slug)
        ?? throw new WorkspaceException(404, $"Plugin '{slug}' was not found.");
    var executor = new WorkspaceToolExecutor(store, session.OwnerId, session.ActiveProjectId);
    int timeout = req?.TimeoutSeconds ?? PluginExecutionEngine.DefaultTimeoutSeconds;
    try
    {
        var run = await PluginExecutionEngine.RunAsync(plugin, req?.Parameters, executor, timeout, context.RequestAborted);
        store.Plugins.RecordRun(session.OwnerId, plugin.Slug);
        return Results.Ok(new { run, plugins = store.Plugins.List(session.OwnerId, session.ActiveProjectId) });
    }
    catch (InvalidOperationException ex) { throw new WorkspaceException(409, ex.Message); }
});

// Scoped Personal Access Tokens & Coding-Agent Integration Bundles (Antigravity, Claude Code, Codex, VS Code)
app.MapGet("/api/integrations/providers", (HttpContext context, WorkspaceStore store) =>
{
    var session = CurrentSession(context);
    string origin = OriginBaseUrl(context);
    return Results.Ok(new
    {
        mcpUrl = origin + "/api/mcp",
        protocolVersion = WorkspaceMcpServer.ProtocolVersion,
        serverName = WorkspaceMcpServer.ServerName,
        toolCount = WorkspaceToolExecutor.Tools.Count,
        connectors = AgentIntegrationBundles.GetConnectors(origin),
        tokens = store.ApiTokens.List(session.OwnerId),
    });
});

app.MapGet("/api/integrations/tokens", (HttpContext context, WorkspaceStore store) =>
    Results.Ok(new { tokens = store.ApiTokens.List(CurrentSession(context).OwnerId) }));

app.MapPost("/api/integrations/tokens", (HttpContext context, WorkspaceStore store, ApiTokenCreateRequest req) =>
{
    var session = CurrentSession(context);
    Guid? projectId = req.PinToActiveProject ? session.ActiveProjectId : null;
    if (projectId.HasValue) store.Durable.RequireOwnedProject(session.OwnerId, projectId.Value);
    var issued = store.ApiTokens.Issue(session.OwnerId, req.Name, req.Scopes, projectId, req.ExpiresInDays);
    return Results.Ok(new { issued, tokens = store.ApiTokens.List(session.OwnerId) });
});

app.MapDelete("/api/integrations/tokens/{tokenId:guid}", (HttpContext context, WorkspaceStore store, Guid tokenId) =>
{
    var session = CurrentSession(context);
    try
    {
        store.ApiTokens.Revoke(session.OwnerId, tokenId);
        return Results.Ok(new { tokens = store.ApiTokens.List(session.OwnerId) });
    }
    catch (KeyNotFoundException ex) { throw new WorkspaceException(404, ex.Message); }
});

app.MapGet("/api/integrations/bundles/{clientId}", async (HttpContext context, string clientId) =>
{
    var (zipBytes, fileName) = AgentIntegrationBundles.BuildBundleZip(clientId, OriginBaseUrl(context));
    context.Response.ContentType = "application/zip";
    context.Response.Headers.ContentDisposition = $"attachment; filename=\"{fileName}\"";
    await context.Response.Body.WriteAsync(zipBytes, context.RequestAborted);
});

// BYOK AI Provider Connections & Tool-Calling Assistant Harness
app.MapGet("/api/ai/connections", (HttpContext context, WorkspaceStore store) =>
{
    var session = CurrentSession(context);
    return Results.Ok(new
    {
        connections = store.AiProviders.List(session.OwnerId),
        testProviderEnabled = store.EnableTestAiProvider,
        supportedProviders = store.EnableTestAiProvider
            ? DurableAiProviderStore.ValidProviders
            : DurableAiProviderStore.ValidProviders.Where(p => p != "mock_test").ToArray(),
    });
});

app.MapPost("/api/ai/connections", (HttpContext context, WorkspaceStore store, AiProviderConnectionSaveRequest req) =>
{
    var session = CurrentSession(context);
    var saved = store.AiProviders.Save(session.OwnerId, req, store.EnableTestAiProvider);
    return Results.Ok(new { connection = saved, connections = store.AiProviders.List(session.OwnerId) });
});

app.MapDelete("/api/ai/connections/{connectionId:guid}", (HttpContext context, WorkspaceStore store, Guid connectionId) =>
{
    var session = CurrentSession(context);
    try
    {
        store.AiProviders.Delete(session.OwnerId, connectionId);
        return Results.Ok(new { connections = store.AiProviders.List(session.OwnerId) });
    }
    catch (KeyNotFoundException ex) { throw new WorkspaceException(404, ex.Message); }
});

app.MapPost("/api/ai/connections/{connectionId:guid}/test", async (HttpContext context, WorkspaceStore store, AiAssistantHarness ai, LocalAgentCliRunner cliRunner, Guid connectionId) =>
{
    var session = CurrentSession(context);
    var conn = store.AiProviders.Resolve(session.OwnerId, connectionId)
        ?? throw new WorkspaceException(404, "AI provider connection not found.");
    if (conn.Provider is "codex_cli" or "claude_code_cli" or "gemini_cli")
    {
        var probe = cliRunner.ProbeAgents(store).FirstOrDefault(a => a.ProviderId == conn.Provider);
        return Results.Ok(new AiConnectionTestResult(
            Ok: probe?.CanRunInWorkspace == true,
            Provider: conn.Provider,
            Model: conn.Model,
            Message: probe?.CanRunInWorkspace == true
                ? $"{probe.Name} CLI ready ({probe.Version ?? "detected"})."
                : $"{probe?.Name ?? conn.Provider} CLI status: {probe?.Status ?? "unavailable"}. {probe?.InstallHint ?? ""}".Trim(),
            LatencyMs: 0));
    }
    var result = await ai.TestConnectionAsync(conn, context.RequestAborted);
    return Results.Ok(result);
});

AiChatResponse RecordThreadTurn(
    WorkspaceStore store,
    DurableSessionInfo session,
    Guid? threadId,
    string? userPrompt,
    AiChatResponse response)
{
    if (!threadId.HasValue) return response;
    if (store.Threads.Find(session.OwnerId, threadId.Value) == null) return response;

    var traces = response.ToolTraces
        .Select(t => new AgentThreadToolTrace(t.ToolName, t.Status, t.Arguments, t.Result, t.Error))
        .ToArray();
    var updatedThread = store.Threads.AppendTurn(session.OwnerId, threadId.Value, userPrompt, response.Reply, traces);

    if (response.PluginsMutated || traces.Any(t => t.ToolName.Equals("plugin_save", StringComparison.OrdinalIgnoreCase) && t.Status.Equals("executed", StringComparison.OrdinalIgnoreCase)))
    {
        foreach (string slug in updatedThread.GeneratedPluginSlugs)
            store.Plugins.AttachThreadProvenance(session.OwnerId, slug, updatedThread.ThreadId.ToString(), updatedThread.Title, updatedThread.Goal);
    }

    return response with { Thread = updatedThread };
}

// Durable Agent Threads & Thread-to-Plugin Promotion
app.MapGet("/api/ai/threads", (HttpContext context, WorkspaceStore store, string? agentTab) =>
{
    var session = CurrentSession(context);
    return Results.Ok(new { threads = store.Threads.List(session.OwnerId, agentTab) });
});

app.MapPost("/api/ai/threads", (HttpContext context, WorkspaceStore store, AgentThreadCreateRequest? req) =>
{
    var session = CurrentSession(context);
    var created = store.Threads.Create(session.OwnerId, session.ActiveProjectId, req?.AgentTab ?? "api", req?.Title, req?.Goal);
    return Results.Ok(new { thread = created, threads = store.Threads.List(session.OwnerId) });
});

app.MapGet("/api/ai/threads/{threadId:guid}", (HttpContext context, WorkspaceStore store, Guid threadId) =>
{
    var session = CurrentSession(context);
    var thread = store.Threads.Find(session.OwnerId, threadId)
        ?? throw new WorkspaceException(404, "Agent thread not found.");
    return Results.Ok(new { thread });
});

app.MapPatch("/api/ai/threads/{threadId:guid}", (HttpContext context, WorkspaceStore store, Guid threadId, AgentThreadUpdateRequest req) =>
{
    var session = CurrentSession(context);
    try
    {
        var updated = store.Threads.Update(session.OwnerId, threadId, req.Title, req.Goal);
        return Results.Ok(new { thread = updated, threads = store.Threads.List(session.OwnerId) });
    }
    catch (KeyNotFoundException ex) { throw new WorkspaceException(404, ex.Message); }
});

app.MapDelete("/api/ai/threads/{threadId:guid}", (HttpContext context, WorkspaceStore store, Guid threadId) =>
{
    var session = CurrentSession(context);
    try
    {
        store.Threads.Delete(session.OwnerId, threadId);
        return Results.Ok(new { threads = store.Threads.List(session.OwnerId) });
    }
    catch (KeyNotFoundException ex) { throw new WorkspaceException(404, ex.Message); }
});

app.MapPost("/api/ai/threads/{threadId:guid}/promote-plugin", (HttpContext context, WorkspaceStore store, Guid threadId, AgentThreadPromotePluginRequest? req) =>
{
    var session = CurrentSession(context);
    var thread = store.Threads.Find(session.OwnerId, threadId)
        ?? throw new WorkspaceException(404, "Agent thread not found.");
    var def = DurableAgentThreadStore.BuildPluginFromThread(
        thread,
        customName: req?.Name,
        customSlug: req?.Slug,
        customDescription: req?.Description,
        author: session.Username);

    // Avoid silently overwriting an unrelated plugin if the user didn't pass an explicit slug
    if (string.IsNullOrWhiteSpace(req?.Slug))
    {
        var existing = store.Plugins.Find(session.OwnerId, def.Slug);
        if (existing != null && !string.Equals(existing.SourceThreadId, thread.ThreadId.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            int suffix = 2;
            string candidate = $"{def.Slug}-{suffix}";
            while (store.Plugins.Find(session.OwnerId, candidate) != null)
                candidate = $"{def.Slug}-{++suffix}";
            def = def with { Slug = candidate };
        }
    }

    Guid? pinId = (req?.PinToActiveProject ?? true) ? session.ActiveProjectId : null;
    var saved = store.Plugins.Save(session.OwnerId, def, pinId);
    var updatedThread = store.Threads.LinkPlugin(session.OwnerId, threadId, saved.Slug);
    return Results.Ok(new
    {
        plugin = saved,
        thread = updatedThread,
        plugins = store.Plugins.List(session.OwnerId, session.ActiveProjectId),
        threads = store.Threads.List(session.OwnerId),
    });
});

app.MapGet("/api/ai/local-agents", (WorkspaceStore store, LocalAgentCliRunner cliRunner) =>
    Results.Ok(new
    {
        enabled = cliRunner.IsEnabledForHost(store),
        agents = cliRunner.ProbeAgents(store),
    }));

app.MapPost("/api/ai/local-agents/run", async (HttpContext context, WorkspaceStore store, LocalAgentCliRunner cliRunner, LocalAgentRunRequest req) =>
{
    var session = CurrentSession(context);
    string mcpUrl = OriginBaseUrl(context) + "/api/mcp";
    var reply = await cliRunner.RunAsync(store, session, mcpUrl, req, null, context.RequestAborted);
    reply = RecordThreadTurn(store, session, req.ThreadId, req.Prompt, reply);
    return Results.Ok(reply);
});

app.MapPost("/api/ai/local-agents/stream", async (HttpContext context, WorkspaceStore store, LocalAgentCliRunner cliRunner, LocalAgentRunRequest req) =>
{
    var session = CurrentSession(context);
    string mcpUrl = OriginBaseUrl(context) + "/api/mcp";
    context.Response.StatusCode = 200;
    context.Response.ContentType = "text/event-stream; charset=utf-8";
    context.Response.Headers.CacheControl = "no-cache, no-store";
    context.Response.Headers["X-Accel-Buffering"] = "no";

    async Task WriteSseAsync(LocalAgentStreamEvent ev)
    {
        if (ev.Kind == "done" && ev.FinalResponse != null && req.ThreadId.HasValue)
        {
            ev = ev with { FinalResponse = RecordThreadTurn(store, session, req.ThreadId, req.Prompt, ev.FinalResponse) };
        }
        string json = JsonSerializer.Serialize(ev, WorkspaceToolExecutor.JsonOptions);
        await context.Response.WriteAsync($"event: {ev.Kind}\ndata: {json}\n\n", context.RequestAborted);
        await context.Response.Body.FlushAsync(context.RequestAborted);
    }

    try
    {
        await cliRunner.RunAsync(store, session, mcpUrl, req, WriteSseAsync, context.RequestAborted);
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
        await WriteSseAsync(new LocalAgentStreamEvent("error", ex.Message));
    }
});

app.MapPost("/api/ai/chat", async (HttpContext context, WorkspaceStore store, AiAssistantHarness ai, LocalAgentCliRunner cliRunner, AiChatRequest req) =>
{
    var session = CurrentSession(context);
    var conn = store.AiProviders.Resolve(session.OwnerId, req.ConnectionId)
        ?? throw new WorkspaceException(400, "Add an AI provider connection (Codex CLI, Claude Code CLI, OpenAI, Anthropic, Gemini, or OpenAI-compatible endpoint) before starting a chat.");
    if (conn.Provider is "codex_cli" or "claude_code_cli" or "gemini_cli")
    {
        bool allowMutations = !(req.RequireApprovalForMutations ?? conn.RequireApprovalForMutations);
        var cliReq = new LocalAgentRunRequest(
            ProviderId: conn.Provider,
            Prompt: req.Prompt,
            Model: conn.Model == "default" ? null : conn.Model,
            AllowMutations: allowMutations,
            AllowSolver: allowMutations,
            History: req.History,
            ThreadId: req.ThreadId);
        var cliReply = await cliRunner.RunAsync(store, session, OriginBaseUrl(context) + "/api/mcp", cliReq, null, context.RequestAborted);
        cliReply = RecordThreadTurn(store, session, req.ThreadId, req.Prompt, cliReply);
        return Results.Ok(cliReply);
    }
    var executor = new WorkspaceToolExecutor(store, session.OwnerId, session.ActiveProjectId);
    var reply = await ai.ChatAsync(conn, req, executor, context.RequestAborted);
    reply = RecordThreadTurn(store, session, req.ThreadId, req.Prompt, reply);
    return Results.Ok(reply);
});

app.MapPost("/api/ai/chat/approve", async (HttpContext context, WorkspaceStore store, AiAssistantHarness ai, AiApproveToolsRequest req) =>
{
    var session = CurrentSession(context);
    var conn = store.AiProviders.Resolve(session.OwnerId, req.ConnectionId)
        ?? throw new WorkspaceException(400, "AI provider connection not found.");
    var executor = new WorkspaceToolExecutor(store, session.OwnerId, session.ActiveProjectId);
    var reply = await ai.ExecuteApprovedCallsAsync(conn, req, executor, context.RequestAborted);
    reply = RecordThreadTurn(store, session, req.ThreadId, null, reply);
    return Results.Ok(reply);
});

// Specialized CalculiX Domain Utilities (Deck Linter, Card Reference, Log Diagnostics)
app.MapPost("/api/calculix/lint", async (HttpContext context, WorkspaceStore store, CalculixLintRequest? req) =>
{
    var session = CurrentSession(context);
    var executor = new WorkspaceToolExecutor(store, session.OwnerId, session.ActiveProjectId);
    var args = JsonSerializer.SerializeToElement(new
    {
        useActiveModel = req?.UseActiveModel ?? string.IsNullOrWhiteSpace(req?.InpText),
        inpText = req?.InpText
    }, WorkspaceToolExecutor.JsonOptions);
    var report = await executor.ExecuteToolAsync("calculix_lint_deck", args, WorkspaceToolExecutor.FullOwnerPermissions, context.RequestAborted);
    return Results.Ok(new { report });
});

app.MapGet("/api/calculix/reference", (string? query) =>
    Results.Ok(new { cards = CalculixDomainHarness.ListReferenceCards(query) }));

app.MapPost("/api/calculix/diagnose", async (HttpContext context, WorkspaceStore store, CalculixDiagnoseRequest? req) =>
{
    var session = CurrentSession(context);
    var executor = new WorkspaceToolExecutor(store, session.OwnerId, session.ActiveProjectId);
    var args = JsonSerializer.SerializeToElement(new
    {
        logText = req?.LogText,
        staText = req?.StaText,
        cvgText = req?.CvgText
    }, WorkspaceToolExecutor.JsonOptions);
    var diagnosis = await executor.ExecuteToolAsync("calculix_diagnose_log", args, WorkspaceToolExecutor.FullOwnerPermissions, context.RequestAborted);
    return Results.Ok(new { diagnosis });
});

// Streamable HTTP Model Context Protocol (MCP) Endpoint
app.MapPost("/api/mcp", async (HttpContext context, WorkspaceStore store) =>
{
    Guid ownerId;
    Guid? activeProjectId;
    Guid? pinnedProjectId;
    IReadOnlySet<string> perms;

    if (context.Items.TryGetValue(typeof(ResolvedApiToken), out var tokObj) && tokObj is ResolvedApiToken pat)
    {
        ownerId = pat.OwnerId;
        pinnedProjectId = pat.ProjectId;
        activeProjectId = pat.ProjectId;
        perms = WorkspaceToolExecutor.PermissionsFromTokenScopes(pat.Scopes);
    }
    else
    {
        var session = CurrentSession(context);
        ownerId = session.OwnerId;
        activeProjectId = session.ActiveProjectId;
        pinnedProjectId = null;
        perms = WorkspaceToolExecutor.FullOwnerPermissions;
    }

    using var doc = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted);
    var executor = new WorkspaceToolExecutor(store, ownerId, activeProjectId, pinnedProjectId);
    var response = await WorkspaceMcpServer.HandleJsonRpcAsync(doc.RootElement, executor, perms, context.RequestAborted);
    if (response == null) return Results.StatusCode(202);
    return Results.Json(response, WorkspaceToolExecutor.JsonOptions);
});

// --- M12: Fatigue Analysis Setup, Load Histories, Portable Packages & Controlled Execution ---

app.MapGet("/api/fatigue/capabilities", (FatigueJobManager fatigue) =>
    Results.Ok(fatigue.Capabilities()));

app.MapGet("/api/fatigue/sn-curves", (HttpContext context, WorkspaceStore store) =>
    Results.Ok(new { curves = store.FatigueSnCurves.List(CurrentSession(context).OwnerId) }));

app.MapPost("/api/fatigue/sn-curves", (HttpContext context, WorkspaceStore store, FatigueSnCurveSetup curve) =>
{
    var session = CurrentSession(context);
    var curves = store.FatigueSnCurves.Upsert(session.OwnerId, curve);
    return Results.Ok(new { curves });
});

app.MapDelete("/api/fatigue/sn-curves/{name}", (HttpContext context, WorkspaceStore store, string name) =>
{
    var session = CurrentSession(context);
    try
    {
        var curves = store.FatigueSnCurves.Delete(session.OwnerId, Uri.UnescapeDataString(name));
        return Results.Ok(new { curves });
    }
    catch (KeyNotFoundException ex) { throw new WorkspaceException(404, ex.Message); }
});

app.MapGet("/api/workspace/fatigue", (HttpContext context, WorkspaceStore store, FatigueJobManager fatigue) =>
    Results.Ok(fatigue.BuildOverview(Current(context), store, CurrentSession(context).OwnerId)));

app.MapPut("/api/workspace/fatigue/setup", (HttpContext context, WorkspaceStore store, FatigueJobManager fatigue, FatigueSetup setup) =>
{
    var saved = fatigue.SaveSetup(Current(context), setup);
    return Results.Ok(new
    {
        setup = saved,
        overview = fatigue.BuildOverview(Current(context), store, CurrentSession(context).OwnerId)
    });
});

app.MapPost("/api/workspace/fatigue/loads/upload", async (HttpContext context, WorkspaceStore store, FatigueJobManager fatigue) =>
{
    var workspace = Current(context);
    string fileName = DecodeHeaderFileName(context.Request.Headers["X-File-Name"].ToString());
    if (string.IsNullOrWhiteSpace(fileName)) fileName = "loads.csv";
    using var ms = new MemoryStream();
    byte[] buf = new byte[32 * 1024];
    int n;
    while ((n = await context.Request.Body.ReadAsync(buf, context.RequestAborted)) > 0)
    {
        if (ms.Length + n > FatigueJobManager.MaxLoadFileBytes)
            throw new WorkspaceException(413, $"Fatigue load file exceeds {FatigueJobManager.MaxLoadFileBytes / (1024 * 1024)} MiB limit.");
        ms.Write(buf, 0, n);
    }
    var uploaded = fatigue.SaveUploadedLoad(workspace.JobsDirectory, fileName, ms.ToArray());
    return Results.Ok(new
    {
        uploaded,
        uploadedLoads = fatigue.ListUploadedLoads(workspace.JobsDirectory),
    });
});

app.MapPost("/api/workspace/fatigue/loads/preview", (HttpContext context, FatigueJobManager fatigue, FatigueLoadPreviewRequest? req) =>
    Results.Ok(fatigue.PreviewLoads(Current(context), req?.Setup, req?.ComponentIndex ?? 0)));

app.MapGet("/api/workspace/fatigue/package", async (HttpContext context, WorkspaceStore store, FatigueJobManager fatigue) =>
{
    var (zipBytes, fileName) = fatigue.ExportPackageZip(Current(context), store, CurrentSession(context).OwnerId);
    context.Response.ContentType = "application/zip";
    context.Response.Headers.ContentDisposition = $"attachment; filename=\"{fileName}\"";
    await context.Response.Body.WriteAsync(zipBytes, context.RequestAborted);
});

app.MapPost("/api/workspace/fatigue/package", async (HttpContext context, WorkspaceStore store, FatigueJobManager fatigue, FatigueSetup? setupOverride) =>
{
    var (zipBytes, fileName) = fatigue.ExportPackageZip(Current(context), store, CurrentSession(context).OwnerId, setupOverride);
    context.Response.ContentType = "application/zip";
    context.Response.Headers.ContentDisposition = $"attachment; filename=\"{fileName}\"";
    await context.Response.Body.WriteAsync(zipBytes, context.RequestAborted);
});

app.MapGet("/api/workspace/fatigue/jobs", (HttpContext context, FatigueJobManager fatigue) =>
{
    var workspace = Current(context);
    var session = CurrentSession(context);
    return Results.Ok(new
    {
        capabilities = fatigue.Capabilities(),
        jobs = fatigue.List(session.OwnerId, workspace.ProjectId, workspace.JobsDirectory),
    });
});

app.MapPost("/api/workspace/fatigue/jobs", (HttpContext context, WorkspaceStore store, FatigueJobManager fatigue, FatigueJobStartRequest? req) =>
{
    var started = fatigue.Start(Current(context), store, req ?? new());
    return Results.Ok(new { job = started });
});

app.MapGet("/api/workspace/fatigue/jobs/{jobId:guid}", (HttpContext context, FatigueJobManager fatigue, Guid jobId) =>
{
    var workspace = Current(context);
    var session = CurrentSession(context);
    return Results.Ok(new { job = fatigue.Get(session.OwnerId, workspace.ProjectId, workspace.JobsDirectory, jobId) });
});

app.MapPost("/api/workspace/fatigue/jobs/{jobId:guid}/cancel", (HttpContext context, FatigueJobManager fatigue, Guid jobId) =>
{
    var workspace = Current(context);
    var session = CurrentSession(context);
    return Results.Ok(new { job = fatigue.Cancel(session.OwnerId, workspace.ProjectId, workspace.JobsDirectory, jobId) });
});

app.MapPost("/api/workspace/fatigue/jobs/{jobId:guid}/open-results", (HttpContext context, FatigueJobManager fatigue, Guid jobId) =>
{
    var workspace = Current(context);
    var (revision, resultSet, job) = fatigue.OpenResults(workspace, jobId);
    return Results.Ok(new
    {
        revision,
        resultSetId = resultSet.ResultSetId,
        resultSetName = resultSet.Name,
        resultSets = workspace.ListResultSets(),
        job,
    });
});

app.MapGet("/api/workspace/fatigue/jobs/{jobId:guid}/package", async (HttpContext context, FatigueJobManager fatigue, Guid jobId) =>
{
    var workspace = Current(context);
    var session = CurrentSession(context);
    byte[] zipBytes = fatigue.DownloadJobPackageZip(session.OwnerId, workspace.ProjectId, workspace.JobsDirectory, jobId);
    context.Response.ContentType = "application/zip";
    context.Response.Headers.ContentDisposition = $"attachment; filename=\"fatigue-job-{jobId:N}.zip\"";
    await context.Response.Body.WriteAsync(zipBytes, context.RequestAborted);
});

// --- M13: Public Python/API (`pmx`), Command Journals, Replay/Regeneration & Hosted JSON-RPC Automation ---

Workspace ResolveAutomationWorkspace(HttpContext context, WorkspaceStore store, out bool forceReadOnly)
{
    if (context.Items.TryGetValue(typeof(ResolvedApiToken), out var tokObj) && tokObj is ResolvedApiToken pat)
    {
        var perms = WorkspaceToolExecutor.PermissionsFromTokenScopes(pat.Scopes);
        forceReadOnly = !perms.Contains("mutate_model");
        return store.OpenWorkspaceForOwner(pat.OwnerId, pat.ProjectId);
    }
    var session = CurrentSession(context);
    forceReadOnly = false;
    return store.GetOrOpenWorkspace(session, CurrentToken(context), out _);
}

app.MapGet("/api/automation/vocabulary", () =>
    Results.Ok(PythonEnumVocabularyRegistry.Describe()));

app.MapGet("/api/automation/sdk/mustelem_pmx_sdk.py", async (HttpContext context, AutomationExecutionManager automation) =>
{
    if (automation.SdkPath == null || !File.Exists(automation.SdkPath))
        throw new WorkspaceException(404, "Bundled mustelem_pmx_sdk.py was not found.");
    context.Response.ContentType = "text/x-python; charset=utf-8";
    context.Response.Headers.ContentDisposition = "attachment; filename=\"mustelem_pmx_sdk.py\"";
    await context.Response.WriteAsync(File.ReadAllText(automation.SdkPath), context.RequestAborted);
});

app.MapGet("/api/automation/sdk/prepomax_pmx_sdk.py", async (HttpContext context, AutomationExecutionManager automation) =>
{
    if (automation.SdkPath == null || !File.Exists(automation.SdkPath))
        throw new WorkspaceException(404, "Bundled mustelem_pmx_sdk.py was not found.");
    context.Response.ContentType = "text/x-python; charset=utf-8";
    context.Response.Headers.ContentDisposition = "attachment; filename=\"prepomax_pmx_sdk.py\"";
    await context.Response.WriteAsync(File.ReadAllText(automation.SdkPath), context.RequestAborted);
});

app.MapPost("/api/automation/rpc", async (HttpContext context, WorkspaceStore store, FatigueJobManager fatigue, AutomationExecutionManager automation) =>
{
    var workspace = ResolveAutomationWorkspace(context, store, out bool forceReadOnly);
    using var doc = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted);
    var response = await automation.HandleRpcAsync(workspace, store, fatigue, doc.RootElement, forceReadOnly, context.RequestAborted);
    return Results.Json(response, WorkspaceToolExecutor.JsonOptions);
});

app.MapGet("/api/workspace/journal", (HttpContext context, WorkspaceStore store) =>
{
    var workspace = ResolveAutomationWorkspace(context, store, out _);
    return Results.Ok(workspace.Journal.Snapshot(workspace.Revision, workspace.ProjectName));
});

app.MapGet("/api/workspace/journal/script", async (HttpContext context, WorkspaceStore store) =>
{
    var workspace = ResolveAutomationWorkspace(context, store, out _);
    var snap = workspace.Journal.Snapshot(workspace.Revision, workspace.ProjectName);
    context.Response.ContentType = "text/x-python; charset=utf-8";
    context.Response.Headers.ContentDisposition = "attachment; filename=\"mustelem-journal.py\"";
    await context.Response.WriteAsync(snap.PythonScript, context.RequestAborted);
});

app.MapPost("/api/workspace/journal/replay", async (HttpContext context, WorkspaceStore store, FatigueJobManager fatigue, AutomationExecutionManager automation, AutomationReplayRequest? req) =>
{
    var workspace = ResolveAutomationWorkspace(context, store, out bool forceReadOnly);
    var report = await automation.ReplayJournalAsync(workspace, store, fatigue, req ?? new(), isRegenerate: false, forceReadOnly);
    return Results.Ok(new { report, journal = workspace.Journal.Snapshot(workspace.Revision, workspace.ProjectName) });
});

app.MapPost("/api/workspace/journal/regenerate", async (HttpContext context, WorkspaceStore store, FatigueJobManager fatigue, AutomationExecutionManager automation, AutomationReplayRequest? req) =>
{
    var workspace = ResolveAutomationWorkspace(context, store, out bool forceReadOnly);
    var report = await automation.ReplayJournalAsync(workspace, store, fatigue, req ?? new(ResetModelFromInitialImport: true), isRegenerate: true, forceReadOnly);
    return Results.Ok(new { report, journal = workspace.Journal.Snapshot(workspace.Revision, workspace.ProjectName) });
});

app.MapGet("/api/workspace/automation/runs", (HttpContext context, WorkspaceStore store, AutomationExecutionManager automation) =>
{
    var workspace = ResolveAutomationWorkspace(context, store, out bool forceReadOnly);
    return Results.Ok(new
    {
        status = automation.GetStatus(workspace, forceReadOnly),
        runs = automation.ListRuns(workspace.OwnerId, workspace.ProjectId, workspace.JobsDirectory),
        journal = workspace.Journal.Snapshot(workspace.Revision, workspace.ProjectName),
    });
});

app.MapPost("/api/workspace/automation/run", async (HttpContext context, WorkspaceStore store, FatigueJobManager fatigue, AutomationExecutionManager automation, AutomationExecRequest req) =>
{
    var workspace = ResolveAutomationWorkspace(context, store, out bool forceReadOnly);
    var launched = await automation.StartExecAsync(workspace, store, fatigue, req, forceReadOnly);
    return Results.Ok(new
    {
        running = launched.Running,
        runId = launched.RunId,
        status = launched.Status,
        report = launched.Report,
        journal = workspace.Journal.Snapshot(workspace.Revision, workspace.ProjectName),
    });
});

app.MapGet("/api/workspace/automation/runs/{runId:guid}", (HttpContext context, WorkspaceStore store, AutomationExecutionManager automation, Guid runId) =>
{
    var workspace = ResolveAutomationWorkspace(context, store, out _);
    return Results.Ok(new { report = automation.GetRun(workspace.OwnerId, workspace.ProjectId, workspace.JobsDirectory, runId) });
});

app.MapPost("/api/workspace/automation/runs/{runId:guid}/cancel", async (HttpContext context, WorkspaceStore store, AutomationExecutionManager automation, Guid runId) =>
{
    var workspace = ResolveAutomationWorkspace(context, store, out _);
    var report = await automation.CancelRunAsync(workspace.OwnerId, workspace.ProjectId, workspace.JobsDirectory, runId);
    return Results.Ok(new { report });
});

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
        return request.Path is { Value: "/api/workspace" or "/api/workspace/commands" or "/api/workspace/geometry" or "/api/workspace/download/project" or "/api/workspace/solvers" or "/api/workspace/jobs" } ||
            request.Path.StartsWithSegments("/api/workspace/optimize") ||
            request.Path.StartsWithSegments("/api/v1/scenes");
    return HttpMethods.IsPost(request.Method) &&
        request.Path is { Value: "/api/workspace/import" or "/api/workspace/optimize/upload-inp" or "/api/workspace/undo" or "/api/workspace/redo" or "/api/workspace/scene" or "/api/workspace/selection-state" };
}

public sealed record FacesByAngleRequest(int ElementId, int[] Nodes, double Angle = 30);
public sealed record MaterialLibraryApplyRequest(int ExpectedRevision, string TemplateId, string? Name = null, bool IncludePlastic = true, bool IncludeThermal = true);
public sealed record UnitSystemUpdateRequest(int ExpectedRevision, string UnitSystem);
public sealed record CalculixKeywordsUpdateRequest(int ExpectedRevision, CalculixKeywordEntryInput[]? Entries);
public sealed record ContactAutoDetectRequest(int ExpectedRevision, double Tolerance = 0.25, double AngleDeg = 35, bool GroupByParts = true, double? FrictionCoefficient = null, bool CreateInModel = true);
public sealed record PromoteIterationRequest(int? Iteration = null);

partial class Program
{
    private static void RequireMatchingRevision(HttpContext context, int expectedRevision)
    {
        if (context.Request.Headers.IfMatch.ToString() != expectedRevision.ToString(System.Globalization.CultureInfo.InvariantCulture))
            throw new WorkspaceException(409, "The command revision must match the request revision.");
    }
}
