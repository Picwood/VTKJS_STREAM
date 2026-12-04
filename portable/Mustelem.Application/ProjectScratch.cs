namespace Mustelem.Application;

internal static class ProjectScratch
{
    internal static string Create(string? root, string prefix)
    {
        if (root == null) return Directory.CreateTempSubdirectory(prefix).FullName;
        string directory = Path.Combine(root, prefix + Guid.NewGuid().ToString("N"));
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(directory);
        else Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return directory;
    }
}
