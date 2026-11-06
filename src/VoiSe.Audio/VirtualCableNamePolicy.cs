namespace VoiSe.Audio;

/// <summary>Shared name rules for the normal VB-CABLE render endpoint.</summary>
internal static class VirtualCableNamePolicy
{
    internal static bool IsNormalRenderEndpoint(string? friendlyName)
    {
        if (string.IsNullOrWhiteSpace(friendlyName)
            || friendlyName.Contains("16ch", StringComparison.OrdinalIgnoreCase)
            || friendlyName.Contains("16 Ch", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return friendlyName.StartsWith("CABLE Input", StringComparison.OrdinalIgnoreCase)
            || friendlyName.StartsWith("VoiSee Internal", StringComparison.OrdinalIgnoreCase);
    }
}
