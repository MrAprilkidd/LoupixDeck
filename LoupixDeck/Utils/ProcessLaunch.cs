namespace LoupixDeck.Utils;

/// <summary>
/// Chooses a background process start when the target is a real executable on disk.
/// URI schemes, Store activations and shortcuts still need the shell.
/// </summary>
public static class ProcessLaunch
{
    public static bool CanStartWithoutShell(string target)
    {
        if (string.IsNullOrWhiteSpace(target))
            return false;

        string path = target.Trim().Trim('"');
        if (!path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            return false;

        try
        {
            return Path.IsPathRooted(path) && File.Exists(path);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
