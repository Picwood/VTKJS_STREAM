using System.Globalization;

namespace PrePoMax.Application;

/// <summary>
/// Configurable limits and durable storage boundaries for hosted and local web workspaces.
/// Every quota is validated eagerly so misconfiguration fails fast at startup.
/// </summary>
public sealed record DurableStorageOptions
{
    public string StorageRoot { get; init; } = DefaultRoot();
    public bool RequireAuthentication { get; init; }
    public bool IsolateResultCaches { get; init; }
    public TimeSpan SessionLifetime { get; init; } = TimeSpan.FromHours(8);
    public TimeSpan OperationTimeout { get; init; } = TimeSpan.FromSeconds(300);
    public int MaxActiveSessions { get; init; } = 8;
    public int MaxOwners { get; init; } = 128;
    public int MaxProjectsPerOwner { get; init; } = 16;
    public int MaxActiveRenderers { get; init; } = 8;
    public int HistoryLimit { get; init; } = 21;
    public int MaxCompletedCommands { get; init; } = 4096;
    public long MaxOrdinaryUploadBytes { get; init; } = 512L * 1024 * 1024;
    public long MaxArchiveUploadBytes { get; init; } = 1024L * 1024 * 1024;
    public long MaxExpandedArchiveBytes { get; init; } = Persistence.AnalysisArchive.MaxPayloadBytes + 16384;
    public long MaxEditableArchiveBytes { get; init; } = 512L * 1024 * 1024;
    public long MaxEditableExpandedBytes { get; init; } = 1024L * 1024 * 1024;
    public long MaxOwnerDiskBytes { get; init; } = 8L * 1024 * 1024 * 1024;
    public long MaxTotalDiskBytes { get; init; } = 32L * 1024 * 1024 * 1024;

    public static string DefaultRoot()
    {
        string? cache = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
        if (string.IsNullOrEmpty(cache) || !Path.IsPathFullyQualified(cache))
            cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache");
        return Path.GetFullPath(Path.Combine(cache, "prepomax", "web-work"));
    }

    public static DurableStorageOptions FromLookup(Func<string, string?> get)
    {
        ArgumentNullException.ThrowIfNull(get);
        string? configuredRoot = get("PREPOMAX_WEB_WORK_ROOT");
        string root = Path.GetFullPath(string.IsNullOrWhiteSpace(configuredRoot) ? DefaultRoot() : configuredRoot);

        static bool Bool(Func<string, string?> read, string key, bool fallback)
            => read(key) is { Length: > 0 } value ? value is "1" or "true" or "TRUE" or "yes" : fallback;
        static int Int(Func<string, string?> read, string key, int fallback, int min, int max)
        {
            string? raw = read(key);
            if (string.IsNullOrWhiteSpace(raw)) return fallback;
            if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) || value < min || value > max)
                throw new InvalidOperationException($"{key} must be an integer between {min} and {max}.");
            return value;
        }
        static long Long(Func<string, string?> read, string key, long fallback, long min, long max)
        {
            string? raw = read(key);
            if (string.IsNullOrWhiteSpace(raw)) return fallback;
            if (!long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out long value) || value < min || value > max)
                throw new InvalidOperationException($"{key} must be an integer between {min} and {max}.");
            return value;
        }

        long maxOrdinary = Long(get, "PREPOMAX_WEB_MAX_UPLOAD_BYTES", 512L * 1024 * 1024, 1024, 2L * 1024 * 1024 * 1024);
        long maxArchive = Long(get, "PREPOMAX_WEB_MAX_ARCHIVE_UPLOAD_BYTES", 1024L * 1024 * 1024, 1024, 4L * 1024 * 1024 * 1024);
        long maxExpanded = Long(get, "PREPOMAX_WEB_MAX_EXPANDED_BYTES", Persistence.AnalysisArchive.MaxPayloadBytes + 16384, 1024, 4L * 1024 * 1024 * 1024);
        long maxOwnerDisk = Long(get, "PREPOMAX_WEB_MAX_OWNER_DISK_BYTES", 8L * 1024 * 1024 * 1024, 4096, 64L * 1024 * 1024 * 1024);
        long maxTotalDisk = Long(get, "PREPOMAX_WEB_MAX_TOTAL_DISK_BYTES", Math.Max(maxOwnerDisk, 32L * 1024 * 1024 * 1024), maxOwnerDisk, 256L * 1024 * 1024 * 1024);
        int maxSessions = Int(get, "PREPOMAX_WEB_MAX_WORKSPACES", Int(get, "PREPOMAX_WEB_MAX_SESSIONS", 8, 1, 1024), 1, 1024);

        var options = new DurableStorageOptions
        {
            StorageRoot = root,
            RequireAuthentication = Bool(get, "PREPOMAX_WEB_REQUIRE_AUTH", false),
            IsolateResultCaches = Bool(get, "PREPOMAX_WEB_ISOLATE_RESULT_CACHE", false),
            SessionLifetime = TimeSpan.FromSeconds(Int(get, "PREPOMAX_WEB_SESSION_TTL_SECONDS", 8 * 3600, 1, 30 * 24 * 3600)),
            OperationTimeout = TimeSpan.FromSeconds(Int(get, "PREPOMAX_WEB_OPERATION_TIMEOUT_SECONDS", 300, 1, 3600)),
            MaxActiveSessions = maxSessions,
            MaxOwners = Int(get, "PREPOMAX_WEB_MAX_OWNERS", Math.Max(128, maxSessions * 4), 1, 100_000),
            MaxProjectsPerOwner = Int(get, "PREPOMAX_WEB_MAX_PROJECTS_PER_OWNER", 16, 1, 1000),
            MaxActiveRenderers = Int(get, "PREPOMAX_WEB_MAX_RENDERERS", maxSessions, 1, 128),
            HistoryLimit = Int(get, "PREPOMAX_WEB_HISTORY_LIMIT", 21, 1, 200),
            MaxCompletedCommands = Int(get, "PREPOMAX_WEB_MAX_COMMANDS", 4096, 1, 100_000),
            MaxOrdinaryUploadBytes = maxOrdinary,
            MaxArchiveUploadBytes = maxArchive,
            MaxExpandedArchiveBytes = maxExpanded,
            MaxEditableArchiveBytes = Math.Min(maxOrdinary, 512L * 1024 * 1024),
            MaxEditableExpandedBytes = Math.Min(maxExpanded, 1024L * 1024 * 1024),
            MaxOwnerDiskBytes = maxOwnerDisk,
            MaxTotalDiskBytes = maxTotalDisk,
        };
        return options.Validate();
    }

    public DurableStorageOptions Validate()
    {
        if (string.IsNullOrWhiteSpace(StorageRoot) || !Path.IsPathFullyQualified(StorageRoot))
            throw new InvalidOperationException("StorageRoot must be an absolute path.");
        if (SessionLifetime <= TimeSpan.Zero) throw new InvalidOperationException("SessionLifetime must be positive.");
        if (OperationTimeout <= TimeSpan.Zero) throw new InvalidOperationException("OperationTimeout must be positive.");
        if (MaxActiveSessions < 1) throw new InvalidOperationException("MaxActiveSessions must be at least 1.");
        if (MaxOwners < 1) throw new InvalidOperationException("MaxOwners must be at least 1.");
        if (MaxProjectsPerOwner < 1) throw new InvalidOperationException("MaxProjectsPerOwner must be at least 1.");
        if (MaxActiveRenderers < 1) throw new InvalidOperationException("MaxActiveRenderers must be at least 1.");
        if (HistoryLimit < 1) throw new InvalidOperationException("HistoryLimit must be at least 1 so the active revision is never discarded.");
        if (MaxCompletedCommands < 1) throw new InvalidOperationException("MaxCompletedCommands must be at least 1.");
        if (MaxOrdinaryUploadBytes < 1024 || MaxArchiveUploadBytes < 1024 || MaxExpandedArchiveBytes < 1024)
            throw new InvalidOperationException("Upload and expanded archive limits must be at least 1024 bytes.");
        if (MaxOwnerDiskBytes < 4096 || MaxTotalDiskBytes < MaxOwnerDiskBytes)
            throw new InvalidOperationException("Disk quotas must be positive and total disk quota must be at least per-owner quota.");
        return this;
    }

    public object PublicSummary() => new
    {
        requireAuthentication = RequireAuthentication,
        sessionLifetimeSeconds = (long)SessionLifetime.TotalSeconds,
        operationTimeoutSeconds = (long)OperationTimeout.TotalSeconds,
        maxActiveSessions = MaxActiveSessions,
        maxProjectsPerOwner = MaxProjectsPerOwner,
        maxActiveRenderers = MaxActiveRenderers,
        historyLimit = HistoryLimit,
        maxOrdinaryUploadBytes = MaxOrdinaryUploadBytes,
        maxArchiveUploadBytes = MaxArchiveUploadBytes,
        maxExpandedArchiveBytes = MaxExpandedArchiveBytes,
        maxOwnerDiskBytes = MaxOwnerDiskBytes,
    };
}
