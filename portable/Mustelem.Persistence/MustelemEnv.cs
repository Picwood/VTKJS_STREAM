namespace Mustelem.Persistence;

/// <summary>Reads MUSTELEM_* configuration or environment keys with PREPOMAX_* compatibility fallback.</summary>
public static class MustelemEnv
{
    public static string? Get(string suffix)
        => Environment.GetEnvironmentVariable("MUSTELEM_" + suffix)
           ?? Environment.GetEnvironmentVariable("PREPOMAX_" + suffix);

    public static string? Lookup(Func<string, string?> get, string suffix)
        => get("MUSTELEM_" + suffix) ?? get("PREPOMAX_" + suffix);
}
