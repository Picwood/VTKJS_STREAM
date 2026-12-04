using Mustelem.Application;

namespace Mustelem.Web;

/// <summary>
/// Durable multi-owner workspace host. Persists owners, hashed sessions, atomic project manifests
/// and content-addressed artifacts across restarts while isolating active project gates and
/// bounded private renderer processes.
/// </summary>
public sealed class WorkspaceStore : BackgroundService
{
    public const string Cookie = "Mustelem.Workspace";

    public DurableProjectStore Durable { get; }
    public DurablePluginStore Plugins { get; }
    public DurableApiTokenStore ApiTokens { get; }
    public DurableAiProviderStore AiProviders { get; }
    public DurableAgentThreadStore Threads { get; }
    public DurableFatigueSnCurveStore FatigueSnCurves { get; }
    public bool EnableTestAiProvider { get; }
    public DurableStorageOptions Options => Durable.Options;
    public AnalysisJobManager Jobs { get; }
    public FatigueJobManager Fatigue { get; }
    public AutomationExecutionManager Automation { get; }

    private readonly object _sync = new();
    private readonly Dictionary<Guid, Workspace> _liveProjects = [];

    public WorkspaceStore(IConfiguration configuration, AnalysisJobManager jobs, FatigueJobManager fatigue, AutomationExecutionManager automation)
    {
        var options = DurableStorageOptions.FromLookup(key => configuration[key]);
        Durable = new DurableProjectStore(options);
        Plugins = new DurablePluginStore(options);
        ApiTokens = new DurableApiTokenStore(options, Durable.Owners);
        AiProviders = new DurableAiProviderStore(options);
        Threads = new DurableAgentThreadStore(options);
        FatigueSnCurves = new DurableFatigueSnCurveStore(options);
        EnableTestAiProvider = (configuration["MUSTELEM_WEB_ENABLE_TEST_AI_PROVIDER"] ?? configuration["PREPOMAX_WEB_ENABLE_TEST_AI_PROVIDER"]) is "1" or "true" or "True";
        Jobs = jobs;
        Fatigue = fatigue;
        Automation = automation;
    }

    public Workspace OpenWorkspaceForOwner(Guid ownerId, Guid? projectId = null)
    {
        var owned = Durable.ListProjects(ownerId);
        Guid targetId = projectId
            ?? (owned.Length > 0 ? owned[0].ProjectId : Durable.CreateProject(ownerId, "Untitled project").ProjectId);
        var manifest = Durable.RequireOwnedProject(ownerId, targetId);
        lock (_sync)
        {
            if (_liveProjects.TryGetValue(targetId, out var existing))
            {
                existing.Touch();
                return existing;
            }
            var created = new Workspace(Durable, this, manifest, isLocalPilot: false);
            _liveProjects[targetId] = created;
            return created;
        }
    }

    public DurableSessionInfo? ResolveSession(string? token) => Durable.Owners.ResolveSession(token);

    public (string Token, DurableSessionInfo Session) Register(string username, string password)
    {
        var owner = Durable.Owners.Register(username, password);
        var initial = Durable.CreateProject(owner.Id, "Untitled project");
        var issued = Durable.Owners.IssueSessionForOwner(owner.Id, initial.ProjectId);
        return (issued.Token, issued.Session);
    }

    public (string Token, DurableSessionInfo Session) Login(string username, string password)
    {
        var issued = Durable.Owners.Authenticate(username, password);
        var active = EnsureActiveProject(issued.Token, issued.Session);
        return (issued.Token, active);
    }

    public (string Token, DurableSessionInfo Session) CreateLocalPilotSession()
    {
        if (Options.RequireAuthentication)
            throw new WorkspaceException(401, "Sign in or register an account to open a workspace.");
        var issued = Durable.Owners.CreateLocalPilotSession();
        var active = EnsureActiveProject(issued.Token, issued.Session);
        return (issued.Token, active);
    }

    public DurableSessionInfo EnsureActiveProject(string rawToken, DurableSessionInfo session)
    {
        if (session.ActiveProjectId is { } existing && Durable.FindOwnedProject(session.OwnerId, existing) != null)
            return session;
        var owned = Durable.ListProjects(session.OwnerId);
        Guid nextProjectId = owned.Length > 0
            ? owned[0].ProjectId
            : Durable.CreateProject(session.OwnerId, "Untitled project").ProjectId;
        return Durable.Owners.SetActiveProject(rawToken, nextProjectId);
    }

    public async Task LogoutAsync(string? rawToken)
    {
        var session = Durable.Owners.ResolveSession(rawToken);
        Durable.Owners.RevokeSession(rawToken);
        if (session == null) return;
        await RetireOwnerRenderersIfIdleAsync(session.OwnerId);
    }

    public Workspace GetOrOpenWorkspace(DurableSessionInfo session, string rawToken, out DurableSessionInfo updatedSession)
    {
        updatedSession = EnsureActiveProject(rawToken, session);
        Guid projectId = updatedSession.ActiveProjectId!.Value;
        var manifest = Durable.RequireOwnedProject(updatedSession.OwnerId, projectId);
        lock (_sync)
        {
            if (_liveProjects.TryGetValue(projectId, out var existing))
            {
                existing.Touch();
                return existing;
            }
            var created = new Workspace(Durable, this, manifest, updatedSession.IsLocalPilot);
            _liveProjects[projectId] = created;
            return created;
        }
    }

    public DurableProjectSummary[] ListProjects(DurableSessionInfo session)
        => Durable.ListProjects(session.OwnerId, session.ActiveProjectId);

    public async Task<(DurableProjectSummary Project, DurableSessionInfo Session)> CreateProjectAsync(
        string rawToken, DurableSessionInfo session, string? name, bool activate)
    {
        Guid? previousProjectId = session.ActiveProjectId;
        var created = Durable.CreateProject(session.OwnerId, name);
        var nextSession = session;
        if (activate)
        {
            nextSession = Durable.Owners.SetActiveProject(rawToken, created.ProjectId);
            if (previousProjectId is { } prev && prev != created.ProjectId)
                await TryRetireProjectRendererAsync(prev);
        }
        var summary = Durable.ListProjects(session.OwnerId, nextSession.ActiveProjectId)
            .Single(item => item.ProjectId == created.ProjectId);
        return (summary, nextSession);
    }

    public async Task<DurableSessionInfo> SelectProjectAsync(string rawToken, DurableSessionInfo session, Guid projectId)
    {
        Durable.RequireOwnedProject(session.OwnerId, projectId);
        Guid? previous = session.ActiveProjectId;
        var updated = Durable.Owners.SetActiveProject(rawToken, projectId);
        if (previous is { } prev && prev != projectId)
            await TryRetireProjectRendererAsync(prev);
        return updated;
    }

    public DurableProjectSummary RenameProject(DurableSessionInfo session, Guid projectId, string name)
    {
        var updated = Durable.RenameProject(session.OwnerId, projectId, name);
        lock (_sync)
            if (_liveProjects.TryGetValue(projectId, out var live))
                live.SyncProjectName(updated.Name);
        return Durable.ListProjects(session.OwnerId, session.ActiveProjectId)
            .Single(item => item.ProjectId == projectId);
    }

    public async Task<DurableSessionInfo> DeleteProjectAsync(string rawToken, DurableSessionInfo session, Guid projectId)
    {
        Durable.RequireOwnedProject(session.OwnerId, projectId);
        Workspace? live;
        lock (_sync)
        {
            _liveProjects.TryGetValue(projectId, out live);
            _liveProjects.Remove(projectId);
        }
        if (live != null)
        {
            await live.Gate.WaitAsync();
            try { await live.RetireAsync(); }
            finally { live.Gate.Release(); }
        }
        Durable.DeleteProject(session.OwnerId, projectId);
        InvalidateOwnerDescriptions(session.OwnerId);
        if (session.ActiveProjectId == projectId)
        {
            var remaining = Durable.ListProjects(session.OwnerId);
            Guid? fallback = remaining.Length > 0 ? remaining[0].ProjectId : null;
            return Durable.Owners.SetActiveProject(rawToken, fallback);
        }
        return session;
    }

    /// <summary>
    /// Ensures starting a renderer for <paramref name="requester"/> stays within <see cref="DurableStorageOptions.MaxActiveRenderers"/>.
    /// Evicts the least-recently-used idle renderer before rejecting with 503.
    /// </summary>
    internal async Task EnsureRendererCapacityAsync(Workspace requester, CancellationToken stop)
    {
        while (true)
        {
            Workspace? victim = null;
            lock (_sync)
            {
                var active = _liveProjects.Values.Where(w => w != requester && w.HasActiveRenderer).ToArray();
                int count = active.Length + (requester.HasActiveRenderer ? 1 : 0);
                if (count < Options.MaxActiveRenderers) return;
                victim = active.OrderBy(w => w.LastAccessedUtc).FirstOrDefault(w => w.Gate.CurrentCount > 0);
            }
            if (victim == null)
                throw new WorkspaceException(503, $"All {Options.MaxActiveRenderers} active renderer slots are busy. Retry in a moment.");
            if (await victim.Gate.WaitAsync(0, stop))
            {
                try { await victim.RetireRendererAsync(); }
                finally { victim.Gate.Release(); }
            }
            else
            {
                throw new WorkspaceException(503, $"All {Options.MaxActiveRenderers} active renderer slots are busy. Retry in a moment.");
            }
        }
    }

    public int ActiveRendererCount()
    {
        lock (_sync) return _liveProjects.Values.Count(w => w.HasActiveRenderer);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
                await MaintenanceSweepAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        Workspace[] all;
        lock (_sync)
        {
            all = _liveProjects.Values.ToArray();
            _liveProjects.Clear();
        }
        foreach (var workspace in all)
        {
            await workspace.Gate.WaitAsync();
            try
            {
                await workspace.RetireAsync();
                Durable.CleanProjectScratch(workspace.ProjectId);
            }
            finally { workspace.Gate.Release(); }
        }
    }

    private async Task MaintenanceSweepAsync(CancellationToken stop)
    {
        Durable.Owners.ReapExpiredSessions();
        Workspace[] idleCandidates;
        lock (_sync)
        {
            var cutoff = DateTimeOffset.UtcNow - TimeSpan.FromMinutes(15);
            idleCandidates = _liveProjects.Values
                .Where(w => w.HasActiveRenderer && w.LastAccessedUtc < cutoff && w.Gate.CurrentCount > 0)
                .ToArray();
        }
        foreach (var workspace in idleCandidates)
        {
            if (stop.IsCancellationRequested) break;
            if (await workspace.Gate.WaitAsync(0, stop))
            {
                try { await workspace.RetireRendererAsync(); }
                finally { workspace.Gate.Release(); }
            }
        }
        Durable.CollectGarbage(cleanStaging: false);
    }

    private void InvalidateOwnerDescriptions(Guid ownerId)
    {
        lock (_sync)
            foreach (var live in _liveProjects.Values.Where(w => w.OwnerId == ownerId))
                live.InvalidateDescriptionCache();
    }

    private async Task TryRetireProjectRendererAsync(Guid projectId)
    {
        Workspace? live;
        lock (_sync) _liveProjects.TryGetValue(projectId, out live);
        if (live == null || !live.HasActiveRenderer) return;
        if (await live.Gate.WaitAsync(0))
        {
            try { await live.RetireRendererAsync(); }
            finally { live.Gate.Release(); }
        }
    }

    private async Task RetireOwnerRenderersIfIdleAsync(Guid ownerId)
    {
        Workspace[] owned;
        lock (_sync) owned = _liveProjects.Values.Where(w => w.OwnerId == ownerId).ToArray();
        foreach (var workspace in owned)
        {
            await workspace.Gate.WaitAsync();
            try { await workspace.RetireRendererAsync(); }
            finally { workspace.Gate.Release(); }
        }
    }
}
