static class Startup
{
    static readonly string ShortcutPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Nightwave.lnk");
    static readonly string InstalledPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Nightwave", "Nightwave.exe");

    public static bool Enabled => File.Exists(ShortcutPath);

    public static void SetEnabled(bool enable)
    {
        if (!enable)
        {
            File.Delete(ShortcutPath);
            return;
        }

        // Keep startup working even if the original download is moved or deleted.
        string source = Application.ExecutablePath;
        string folder = Path.GetDirectoryName(InstalledPath)!;
        Directory.CreateDirectory(folder);
        if (!source.Equals(InstalledPath, StringComparison.OrdinalIgnoreCase))
            File.Copy(source, InstalledPath, overwrite: true);

        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true)!)!;
        dynamic shortcut = shell.CreateShortcut(ShortcutPath);
        shortcut.TargetPath = InstalledPath;
        shortcut.WorkingDirectory = folder;
        shortcut.Arguments = "--background";
        shortcut.Description = "Share Spotify activity on Discord while Spotify is open";
        shortcut.Save();
    }
}
