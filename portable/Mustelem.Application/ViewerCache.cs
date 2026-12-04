namespace Mustelem.Application;

internal static class ViewerCache
{
    internal static string? OpenDirectory(string name)
    {
        if (!OperatingSystem.IsLinux()) return null;
        string? root = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
        if (string.IsNullOrEmpty(root) || !Path.IsPathFullyQualified(root))
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (home.Length == 0) return null;
            root = Path.Combine(home, ".cache");
        }
        string directory = Path.Combine(root, "mustelem", name);
        const UnixFileMode privateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        try
        {
            var info = Directory.CreateDirectory(directory, privateMode);
            return info.LinkTarget == null && info.UnixFileMode == privateMode ? directory : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }
}
