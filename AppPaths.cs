using System.IO;
using System.Text.Json;
using BranchFox.Services;

namespace BranchFox;

public static class AppPaths
{
    public static readonly string SettingsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BranchFox");
    public static readonly string SettingsFile = Path.Combine(SettingsDir, "settings.json");
    public static readonly string TabsFile = Path.Combine(SettingsDir, "tabs.txt");
    public static readonly string LegacyLastRepoFile = Path.Combine(SettingsDir, "last-repo.txt");
    public static readonly string CloneParentFile = Path.Combine(SettingsDir, "clone-parent.txt");
    public static readonly string LegacyBitbucketFile = Path.Combine(SettingsDir, "bitbucket.json");

    public static string GetCloneParent()
    {
        var saved = SettingsStore.Current.CloneParent;
        if (!string.IsNullOrWhiteSpace(saved) && Directory.Exists(saved))
            return saved;

        var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return Directory.Exists(docs) ? docs : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    }

    public static void SaveCloneParent(string path)
    {
        SettingsStore.Current.CloneParent = path;
        SettingsStore.Save();
    }
}
