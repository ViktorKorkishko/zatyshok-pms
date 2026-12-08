using System.Reflection;

namespace Zatyshok.Infrastructure;

/// <summary>The version of the release the API and the Worker were built as (Directory.Build.props, CHANGELOG.md).</summary>
public static class ReleaseInfo
{
    /// <summary>The version without the build metadata, e.g. «1.0.0» of «1.0.0+5d9defb…».</summary>
    public static string Version { get; } = Read(typeof(ReleaseInfo).Assembly);

    private static string Read(Assembly assembly)
    {
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString(3)
            ?? "0.0.0";

        var metadata = informational.IndexOf('+', StringComparison.Ordinal);
        return metadata < 0 ? informational : informational[..metadata];
    }
}
