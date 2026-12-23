using System.IO;

namespace BranchFox;

public static class AppPaths
{
    public static readonly string SettingsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BranchFox");
    public static readonly string TabsFile = Path.Combine(SettingsDir, "tabs.txt");
    public static readonly string LegacyLastRepoFile = Path.Combine(SettingsDir, "last-repo.txt");
    public static readonly string CloneParentFile = Path.Combine(SettingsDir, "clone-parent.txt");

    public static string GetCloneParent()
    {
        try
        {
            if (File.Exists(CloneParentFile))
            {
                var saved = File.ReadAllText(CloneParentFile).Trim();
                if (saved.Length > 0 && Directory.Exists(saved))
                    return saved;
            }
        }
        catch
        {
        }

        var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return Directory.Exists(docs) ? docs : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    }

    public static void SaveCloneParent(string path)
    {
        try
        {
            Directory.CreateDirectory(SettingsDir);
            File.WriteAllText(CloneParentFile, path);
        }
        catch
        {
        }
    }
}
