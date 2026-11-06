namespace VoiSe.App;

/// <summary>
/// Pure profile rules for Media Bridge. Window enumeration, process launching
/// and WinUI presentation stay outside this component.
/// </summary>
internal static class MediaBridgeProfileCatalog
{
    internal static MediaBridgeProfile? MigrateLegacy(
        IList<MediaBridgeProfile> profiles,
        string? processName,
        string? windowTitle,
        DateTime utcNow)
    {
        if (profiles.Count != 0 || string.IsNullOrWhiteSpace(processName)) return null;

        var normalizedTitle = string.IsNullOrWhiteSpace(windowTitle) ? processName : windowTitle;
        var profile = new MediaBridgeProfile
        {
            DisplayName = GetDisplayName(processName, normalizedTitle),
            ProcessName = processName,
            WindowTitleHint = normalizedTitle,
            BrowserFallbackUrl = GetDefaultFallbackUrl(processName, normalizedTitle),
            UpdatedAtUtc = utcNow
        };
        profiles.Add(profile);
        return profile;
    }

    internal static MediaBridgeProfile Upsert(
        IList<MediaBridgeProfile> profiles,
        CapturableWindowInfo window,
        DateTime utcNow)
    {
        var fallback = GetDefaultFallbackUrl(window.ProcessName, window.WindowTitle);
        var existing = profiles.FirstOrDefault(profile =>
            string.Equals(profile.ProcessName, window.ProcessName, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(profile.BrowserFallbackUrl ?? string.Empty, fallback ?? string.Empty, StringComparison.OrdinalIgnoreCase));

        if (existing is null)
        {
            existing = new MediaBridgeProfile();
            profiles.Add(existing);
        }

        existing.DisplayName = GetDisplayName(window.ProcessName, window.WindowTitle);
        existing.ProcessName = window.ProcessName;
        existing.ExecutablePath = window.ExecutablePath;
        existing.WindowTitleHint = window.WindowTitle;
        existing.BrowserFallbackUrl = fallback;
        existing.UpdatedAtUtc = utcNow;
        return existing;
    }

    internal static CapturableWindowInfo? Resolve(
        MediaBridgeProfile profile,
        IEnumerable<CapturableWindowInfo> windows)
    {
        var processMatches = windows.Where(window =>
            string.Equals(window.ProcessName, profile.ProcessName, StringComparison.OrdinalIgnoreCase)).ToList();
        if (processMatches.Count == 0) return null;

        var serviceToken = GetServiceToken(profile);
        if (!string.IsNullOrWhiteSpace(serviceToken))
        {
            var serviceMatch = processMatches.FirstOrDefault(window =>
                window.WindowTitle.Contains(serviceToken, StringComparison.CurrentCultureIgnoreCase));
            if (serviceMatch is not null) return serviceMatch;
        }

        return processMatches.FirstOrDefault(window =>
                   string.Equals(window.WindowTitle, profile.WindowTitleHint, StringComparison.CurrentCultureIgnoreCase))
               ?? processMatches.First();
    }

    internal static bool IsBrowserProcess(string processName) =>
        processName.Equals("chrome", StringComparison.OrdinalIgnoreCase) ||
        processName.Equals("msedge", StringComparison.OrdinalIgnoreCase) ||
        processName.Equals("firefox", StringComparison.OrdinalIgnoreCase) ||
        processName.Equals("opera", StringComparison.OrdinalIgnoreCase) ||
        processName.Equals("brave", StringComparison.OrdinalIgnoreCase);

    private static string GetDisplayName(string processName, string windowTitle)
    {
        var combined = $"{processName} {windowTitle}";
        if (combined.Contains("yandex", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("яндекс", StringComparison.CurrentCultureIgnoreCase)) return "Yandex Music";
        if (combined.Contains("spotify", StringComparison.OrdinalIgnoreCase)) return "Spotify";
        if (combined.Contains("youtube", StringComparison.OrdinalIgnoreCase)) return "YouTube";
        return string.IsNullOrWhiteSpace(windowTitle) ? processName : windowTitle;
    }

    private static string? GetDefaultFallbackUrl(string processName, string windowTitle)
    {
        var combined = $"{processName} {windowTitle}";
        if (combined.Contains("yandex", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("яндекс", StringComparison.CurrentCultureIgnoreCase)) return "https://music.yandex.ru/";
        if (combined.Contains("spotify", StringComparison.OrdinalIgnoreCase)) return "https://open.spotify.com/";
        if (combined.Contains("youtube", StringComparison.OrdinalIgnoreCase)) return "https://www.youtube.com/";
        return null;
    }

    private static string? GetServiceToken(MediaBridgeProfile profile)
    {
        if (string.Equals(profile.DisplayName, "Yandex Music", StringComparison.OrdinalIgnoreCase)) return "Yandex";
        if (string.Equals(profile.DisplayName, "Spotify", StringComparison.OrdinalIgnoreCase)) return "Spotify";
        if (string.Equals(profile.DisplayName, "YouTube", StringComparison.OrdinalIgnoreCase)) return "YouTube";
        return null;
    }
}
