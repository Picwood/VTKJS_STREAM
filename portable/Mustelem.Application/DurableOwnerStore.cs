using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Mustelem.Application;

public sealed record DurableOwnerSummary(Guid Id, string Username, bool IsLocalPilot, DateTimeOffset CreatedUtc);

public sealed record DurableSessionInfo(Guid SessionId, Guid OwnerId, string Username, bool IsLocalPilot,
    Guid? ActiveProjectId, DateTimeOffset CreatedUtc, DateTimeOffset ExpiresUtc);

public sealed record DurableSessionIssued(string Token, DurableSessionInfo Session);

public sealed class DurableAuthException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}

/// <summary>
/// Persisted owner credentials (PBKDF2-SHA256) and hashed session tokens.
/// Raw session tokens are returned only at issuance and are never written to disk.
/// </summary>
public sealed class DurableOwnerStore
{
    private const int Pbkdf2Iterations = 100_000;
    private const int SaltBytes = 16;
    private const int HashBytes = 32;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private sealed record OwnerRecord(Guid Id, string Username, string PasswordSaltBase64, string PasswordHashBase64,
        bool IsLocalPilot, DateTimeOffset CreatedUtc);
    private sealed record OwnerFile(int Version, OwnerRecord[] Owners);

    private sealed record SessionRecord(Guid SessionId, string TokenSha256, Guid OwnerId, Guid? ActiveProjectId,
        DateTimeOffset CreatedUtc, DateTimeOffset ExpiresUtc, bool Revoked);
    private sealed record SessionFile(int Version, SessionRecord[] Sessions);

    private readonly DurableStorageOptions _options;
    private readonly string _ownersPath;
    private readonly string _sessionsPath;
    private readonly object _sync = new();
    private readonly Dictionary<Guid, OwnerRecord> _owners = [];
    private readonly Dictionary<string, Guid> _ownersByName = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, SessionRecord> _sessionsByHash = new(StringComparer.Ordinal);

    public DurableOwnerStore(DurableStorageOptions options)
    {
        _options = (options ?? throw new ArgumentNullException(nameof(options))).Validate();
        string authRoot = Path.Combine(_options.StorageRoot, "auth");
        DurableArtifactStore.EnsurePrivateDirectory(authRoot);
        _ownersPath = Path.Combine(authRoot, "owners.json");
        _sessionsPath = Path.Combine(authRoot, "sessions.json");
        CleanOrphanTemps(authRoot);
        Load();
    }

    public DurableOwnerSummary Register(string username, string password)
    {
        string cleanName = ValidateUsername(username);
        ValidatePassword(password);
        lock (_sync)
        {
            PruneExpiredSessionsLocked();
            if (_ownersByName.ContainsKey(cleanName))
                throw new DurableAuthException(409, "That username is already registered.");
            if (_owners.Count >= _options.MaxOwners)
                throw new DurableAuthException(503, "The owner account limit has been reached.");
            byte[] salt = RandomNumberGenerator.GetBytes(SaltBytes);
            byte[] hash = HashPassword(password, salt);
            var owner = new OwnerRecord(Guid.NewGuid(), cleanName, Convert.ToBase64String(salt),
                Convert.ToBase64String(hash), IsLocalPilot: false, DateTimeOffset.UtcNow);
            _owners[owner.Id] = owner;
            _ownersByName[owner.Username] = owner.Id;
            PersistOwnersLocked();
            return ToSummary(owner);
        }
    }

    public DurableSessionIssued Authenticate(string username, string password, Guid? defaultActiveProjectId = null)
    {
        string trimmed = (username ?? "").Trim();
        if (trimmed.Length == 0 || string.IsNullOrEmpty(password))
            throw new DurableAuthException(401, "Invalid username or password.");
        lock (_sync)
        {
            PruneExpiredSessionsLocked();
            if (!_ownersByName.TryGetValue(trimmed, out var ownerId) || !_owners.TryGetValue(ownerId, out var owner) || owner.IsLocalPilot)
                throw new DurableAuthException(401, "Invalid username or password.");
            byte[] salt = Convert.FromBase64String(owner.PasswordSaltBase64);
            byte[] expected = Convert.FromBase64String(owner.PasswordHashBase64);
            byte[] actual = HashPassword(password, salt);
            if (!CryptographicOperations.FixedTimeEquals(actual, expected))
                throw new DurableAuthException(401, "Invalid username or password.");
            return IssueSessionLocked(owner, defaultActiveProjectId);
        }
    }

    public DurableSessionIssued IssueSessionForOwner(Guid ownerId, Guid? activeProjectId = null)
    {
        lock (_sync)
        {
            PruneExpiredSessionsLocked();
            if (!_owners.TryGetValue(ownerId, out var owner))
                throw new DurableAuthException(401, "Account not found.");
            return IssueSessionLocked(owner, activeProjectId);
        }
    }

    public DurableSessionIssued CreateLocalPilotSession(Guid? activeProjectId = null)
    {
        lock (_sync)
        {
            PruneExpiredSessionsLocked();
            if (ActiveSessionCountLocked() >= _options.MaxActiveSessions)
            {
                // Recycle the oldest local-pilot session so stale local tabs/test runs
                // never lock out localhost users, while still preserving registered accounts.
                string? oldestLocalKey = _sessionsByHash
                    .Where(pair => !pair.Value.Revoked && _owners.TryGetValue(pair.Value.OwnerId, out var o) && o.IsLocalPilot)
                    .OrderBy(pair => pair.Value.CreatedUtc)
                    .Select(pair => pair.Key)
                    .FirstOrDefault();
                if (oldestLocalKey != null)
                {
                    _sessionsByHash.Remove(oldestLocalKey);
                    PersistSessionsLocked();
                }
            }
            if (ActiveSessionCountLocked() >= _options.MaxActiveSessions)
                throw new DurableAuthException(503, $"All {_options.MaxActiveSessions} workspace session slots are in use. Sign out or retry after a session expires.");
            if (_owners.Count >= _options.MaxOwners)
                ReapAbandonedLocalOwnersLocked();
            if (_owners.Count >= _options.MaxOwners)
                throw new DurableAuthException(503, "The owner account limit has been reached.");
            Guid id = Guid.NewGuid();
            string name = "local-" + id.ToString("N")[..8];
            var owner = new OwnerRecord(id, name, "", "", IsLocalPilot: true, DateTimeOffset.UtcNow);
            _owners[owner.Id] = owner;
            _ownersByName[owner.Username] = owner.Id;
            PersistOwnersLocked();
            return IssueSessionLocked(owner, activeProjectId);
        }
    }

    public DurableSessionInfo? ResolveSession(string? rawToken)
    {
        if (string.IsNullOrWhiteSpace(rawToken)) return null;
        string hash = HashToken(rawToken);
        lock (_sync)
        {
            if (!_sessionsByHash.TryGetValue(hash, out var session)) return null;
            if (session.Revoked || session.ExpiresUtc <= DateTimeOffset.UtcNow)
            {
                _sessionsByHash.Remove(hash);
                PersistSessionsLocked();
                return null;
            }
            if (!_owners.TryGetValue(session.OwnerId, out var owner)) return null;
            return ToSessionInfo(session, owner);
        }
    }

    public DurableSessionInfo SetActiveProject(string rawToken, Guid? projectId)
    {
        string hash = HashToken(rawToken);
        lock (_sync)
        {
            if (!_sessionsByHash.TryGetValue(hash, out var session) || session.Revoked || session.ExpiresUtc <= DateTimeOffset.UtcNow)
                throw new DurableAuthException(401, "Your session has expired. Sign in again.");
            if (!_owners.TryGetValue(session.OwnerId, out var owner))
                throw new DurableAuthException(401, "Account not found.");
            if (session.ActiveProjectId != projectId)
            {
                session = session with { ActiveProjectId = projectId };
                _sessionsByHash[hash] = session;
                PersistSessionsLocked();
            }
            return ToSessionInfo(session, owner);
        }
    }

    public bool RevokeSession(string? rawToken)
    {
        if (string.IsNullOrWhiteSpace(rawToken)) return false;
        string hash = HashToken(rawToken);
        lock (_sync)
        {
            if (!_sessionsByHash.Remove(hash)) return false;
            PersistSessionsLocked();
            return true;
        }
    }

    public int ReapExpiredSessions()
    {
        lock (_sync) return PruneExpiredSessionsLocked();
    }

    public int ActiveSessionCount()
    {
        lock (_sync)
        {
            PruneExpiredSessionsLocked();
            return ActiveSessionCountLocked();
        }
    }

    public DurableOwnerSummary? FindOwner(Guid ownerId)
    {
        lock (_sync) return _owners.TryGetValue(ownerId, out var owner) ? ToSummary(owner) : null;
    }

    public Guid[] AllOwnerIds()
    {
        lock (_sync) return _owners.Keys.ToArray();
    }

    private DurableSessionIssued IssueSessionLocked(OwnerRecord owner, Guid? activeProjectId)
    {
        if (ActiveSessionCountLocked() >= _options.MaxActiveSessions)
            throw new DurableAuthException(503, $"All {_options.MaxActiveSessions} workspace session slots are in use. Sign out or retry after a session expires.");
        string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        string hash = HashToken(token);
        var now = DateTimeOffset.UtcNow;
        var session = new SessionRecord(Guid.NewGuid(), hash, owner.Id, activeProjectId, now, now + _options.SessionLifetime, Revoked: false);
        _sessionsByHash[hash] = session;
        PersistSessionsLocked();
        return new DurableSessionIssued(token, ToSessionInfo(session, owner));
    }

    private int ActiveSessionCountLocked()
    {
        var now = DateTimeOffset.UtcNow;
        return _sessionsByHash.Values.Count(s => !s.Revoked && s.ExpiresUtc > now);
    }

    private int PruneExpiredSessionsLocked()
    {
        var now = DateTimeOffset.UtcNow;
        var expired = _sessionsByHash.Where(pair => pair.Value.Revoked || pair.Value.ExpiresUtc <= now).Select(pair => pair.Key).ToArray();
        if (expired.Length == 0) return 0;
        foreach (string key in expired) _sessionsByHash.Remove(key);
        PersistSessionsLocked();
        return expired.Length;
    }

    private void ReapAbandonedLocalOwnersLocked()
    {
        var activeOwners = _sessionsByHash.Values.Select(s => s.OwnerId).ToHashSet();
        var removable = _owners.Values.Where(o => o.IsLocalPilot && !activeOwners.Contains(o.Id))
            .OrderBy(o => o.CreatedUtc).Take(Math.Max(1, _owners.Count - _options.MaxOwners + 1)).ToArray();
        if (removable.Length == 0) return;
        foreach (var owner in removable)
        {
            _owners.Remove(owner.Id);
            _ownersByName.Remove(owner.Username);
        }
        PersistOwnersLocked();
    }

    private void Load()
    {
        if (File.Exists(_ownersPath))
        {
            var file = JsonSerializer.Deserialize<OwnerFile>(File.ReadAllText(_ownersPath), JsonOptions)
                ?? throw new InvalidDataException("Invalid durable owner registry.");
            if (file.Version != 1) throw new InvalidDataException($"Unsupported durable owner registry version {file.Version}.");
            foreach (var owner in file.Owners ?? [])
            {
                _owners[owner.Id] = owner;
                _ownersByName[owner.Username] = owner.Id;
            }
        }
        if (File.Exists(_sessionsPath))
        {
            var file = JsonSerializer.Deserialize<SessionFile>(File.ReadAllText(_sessionsPath), JsonOptions)
                ?? throw new InvalidDataException("Invalid durable session registry.");
            if (file.Version != 1) throw new InvalidDataException($"Unsupported durable session registry version {file.Version}.");
            var now = DateTimeOffset.UtcNow;
            bool pruned = false;
            foreach (var session in file.Sessions ?? [])
            {
                if (session.Revoked || session.ExpiresUtc <= now || !_owners.ContainsKey(session.OwnerId))
                {
                    pruned = true;
                    continue;
                }
                _sessionsByHash[session.TokenSha256] = session;
            }
            if (pruned) PersistSessionsLocked();
        }
    }

    private void PersistOwnersLocked()
        => DurableArtifactStore.WriteJsonAtomically(_ownersPath, new OwnerFile(1, _owners.Values.OrderBy(o => o.CreatedUtc).ToArray()), JsonOptions);

    private void PersistSessionsLocked()
        => DurableArtifactStore.WriteJsonAtomically(_sessionsPath, new SessionFile(1, _sessionsByHash.Values.OrderBy(s => s.CreatedUtc).ToArray()), JsonOptions);

    private static void CleanOrphanTemps(string directory)
    {
        if (!Directory.Exists(directory)) return;
        foreach (string file in Directory.EnumerateFiles(directory, "*.tmp"))
            DurableArtifactStore.TryDelete(file);
    }

    private static string ValidateUsername(string? username)
    {
        string trimmed = (username ?? "").Trim();
        if (trimmed.Length is < 3 or > 48)
            throw new DurableAuthException(400, "Username must be 3 to 48 characters.");
        foreach (char c in trimmed)
            if (!(char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-'))
                throw new DurableAuthException(400, "Username may contain only letters, digits, '.', '_' and '-'.");
        if (trimmed.StartsWith("local-", StringComparison.OrdinalIgnoreCase))
            throw new DurableAuthException(400, "Usernames starting with 'local-' are reserved.");
        return trimmed;
    }

    private static void ValidatePassword(string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < 8 || password.Length > 256)
            throw new DurableAuthException(400, "Password must be 8 to 256 characters.");
    }

    private static byte[] HashPassword(string password, byte[] salt)
        => Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, Pbkdf2Iterations, HashAlgorithmName.SHA256, HashBytes);

    internal static string HashToken(string token)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    private static DurableOwnerSummary ToSummary(OwnerRecord owner)
        => new(owner.Id, owner.Username, owner.IsLocalPilot, owner.CreatedUtc);

    private static DurableSessionInfo ToSessionInfo(SessionRecord session, OwnerRecord owner)
        => new(session.SessionId, owner.Id, owner.Username, owner.IsLocalPilot, session.ActiveProjectId, session.CreatedUtc, session.ExpiresUtc);
}
