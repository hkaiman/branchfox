using System.IO;
using System.Text.Json;

namespace BranchFox.Services;

public sealed class AppSettings
{
    public List<string> OpenTabs { get; set; } = new();
    public string? ActiveTab { get; set; }
    public string? CloneParent { get; set; }
    public string? BitbucketWorkspace { get; set; }
    public string HostingProvider { get; set; } = "bitbucket";
    public bool ConfirmDestructiveActions { get; set; } = true;
    public bool RefreshOnFocus { get; set; }
    public bool AutoRefreshOnFileChanges { get; set; } = true;
    public bool SignCommits { get; set; }
    public List<string> RecentCommitMessages { get; set; } = new();
    public List<string> RecentPaletteCommands { get; set; } = new();
}

public static class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static AppSettings? _current;

    public static AppSettings Current
    {
        get
        {
            if (_current == null)
                _current = Load();
            return _current;
        }
    }

    private static AppSettings Load()
    {
        AppSettings? settings = null;
        try
        {
            if (File.Exists(AppPaths.SettingsFile))
                settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(AppPaths.SettingsFile));
        }
        catch
        {
        }

        settings ??= new AppSettings();
        settings.OpenTabs ??= new List<string>();
        settings.RecentCommitMessages ??= new List<string>();
        settings.RecentPaletteCommands ??= new List<string>();

        MigrateLegacy(settings);
        return settings;
    }

    private static void MigrateLegacy(AppSettings settings)
    {
        try
        {
            if (settings.OpenTabs.Count == 0 && File.Exists(AppPaths.TabsFile))
            {
                var lines = File.ReadAllLines(AppPaths.TabsFile)
                    .Select(l => l.Trim())
                    .Where(l => l.Length > 0)
                    .ToList();
                if (lines.Count > 0)
                {
                    settings.ActiveTab = lines[0];
                    settings.OpenTabs = lines;
                }
            }
        }
        catch
        {
        }

        try
        {
            if (string.IsNullOrEmpty(settings.CloneParent) && File.Exists(AppPaths.CloneParentFile))
            {
                var parent = File.ReadAllText(AppPaths.CloneParentFile).Trim();
                if (parent.Length > 0)
                    settings.CloneParent = parent;
            }
        }
        catch
        {
        }

        try
        {
            if (string.IsNullOrEmpty(settings.BitbucketWorkspace) && File.Exists(AppPaths.LegacyBitbucketFile))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(AppPaths.LegacyBitbucketFile));
                if (doc.RootElement.TryGetProperty("Workspace", out var ws) && ws.ValueKind == JsonValueKind.String)
                    settings.BitbucketWorkspace = ws.GetString();
            }
        }
        catch
        {
        }
    }

    public static void Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.SettingsDir);
            File.WriteAllText(AppPaths.SettingsFile, JsonSerializer.Serialize(Current, JsonOptions));
        }
        catch
        {
        }
    }

    public static void AddRecentCommitMessage(string message)
    {
        var trimmed = message.Trim();
        if (trimmed.Length == 0)
            return;

        var list = Current.RecentCommitMessages;
        list.RemoveAll(m => string.Equals(m.Trim(), trimmed, StringComparison.Ordinal));
        list.Insert(0, trimmed);
        if (list.Count > 12)
            list.RemoveRange(12, list.Count - 12);
        Save();
    }
}
