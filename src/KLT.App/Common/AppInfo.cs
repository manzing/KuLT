namespace KLT.App.Common;

using System.Reflection;

/// <summary>
/// Values read from the assembly itself, so the UI follows Directory.Build.props without a
/// second place to update.
/// </summary>
public static class AppInfo
{
    /// <summary>Release number as "1.0.3" (the assembly version is 1.0.3.0).</summary>
    public static string Version { get; } = ReadVersion();

    /// <summary>Same value prefixed for display: "v1.0.3".</summary>
    public static string Display => "v" + Version;

    private static string ReadVersion()
    {
        System.Version? assemblyVersion = Assembly.GetEntryAssembly()?.GetName().Version;
        return assemblyVersion is null ? "0.0.0" : assemblyVersion.ToString(3);
    }
}
