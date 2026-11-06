using System.Reflection;

namespace VoiSe.App;

internal static class AppVersionInfo
{
    internal static string Version
    {
        get
        {
            var informational = typeof(AppVersionInfo).Assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
                .InformationalVersion;
            if (!string.IsNullOrWhiteSpace(informational))
            {
                var metadata = informational.IndexOf('+');
                return metadata < 0 ? informational : informational[..metadata];
            }

            return typeof(AppVersionInfo).Assembly.GetName().Version?.ToString(3) ?? "unknown";
        }
    }

    internal static string ProductName => $"VoiSee {Version}";
}
