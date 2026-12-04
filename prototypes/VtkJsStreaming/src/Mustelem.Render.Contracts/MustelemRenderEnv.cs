namespace Mustelem.Render.Contracts;

/// <summary>Reads MUSTELEM_* environment keys with PREPOMAX_* compatibility fallback.</summary>
public static class MustelemRenderEnv
{
    public static string? Get(string suffix)
        => Environment.GetEnvironmentVariable("MUSTELEM_" + suffix)
           ?? Environment.GetEnvironmentVariable("PREPOMAX_" + suffix);
}
