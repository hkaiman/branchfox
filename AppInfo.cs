namespace BranchFox;

public static class AppInfo
{
    public static string Version { get; } = typeof(AppInfo).Assembly.GetName().Version?.ToString(3) ?? "1.5.3";

#if FRAMEWORK_DEPENDENT
    public const bool IsLite = true;
    public const string Distribution = "Lite (framework-dependent + ReadyToRun)";
#else
    public const bool IsLite = false;
    public const string Distribution = "Standalone (self-contained)";
#endif
}
