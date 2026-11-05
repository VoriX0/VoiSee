namespace VoiSe.App;

internal enum VirtualCableEndpointKind
{
    None,
    InternalRender,
    UnusedMultichannelRender,
    PublicMicrophone
}

internal sealed record VirtualCableEndpointPlan(
    VirtualCableEndpointKind Kind,
    string TargetName,
    bool HideAfterRename);

/// <summary>
/// Pure naming rules for the unmodified VB-CABLE package. Keeping the rules
/// independent from Core Audio makes device classification regression-testable.
/// </summary>
internal static class VirtualCableEndpointPolicy
{
    public const string InterfaceName = "VB-Audio Virtual Cable";
    public const string InternalName = "VoiSee Internal";
    public const string MultichannelName = "VoiSee Internal 16ch";
    public const string MicrophoneName = "VoiSee Mic";

    public static VirtualCableEndpointPlan? Plan(bool capture, string? interfaceName, string? description)
    {
        if (!string.Equals(interfaceName?.Trim(), InterfaceName, StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(description))
        {
            return null;
        }

        var name = description.Trim();
        if (capture)
        {
            return IsAny(name, "CABLE Output", MicrophoneName)
                ? new(VirtualCableEndpointKind.PublicMicrophone, MicrophoneName, HideAfterRename: false)
                : null;
        }

        if (IsAny(name, "CABLE Input", InternalName))
        {
            return new(VirtualCableEndpointKind.InternalRender, InternalName, HideAfterRename: false);
        }

        if (IsAny(name, "CABLE In 16ch", "CABLE In 16 Ch", MultichannelName))
        {
            return new(VirtualCableEndpointKind.UnusedMultichannelRender, MultichannelName, HideAfterRename: true);
        }

        return null;
    }

    private static bool IsAny(string value, params string[] candidates) =>
        candidates.Any(candidate => string.Equals(value, candidate, StringComparison.OrdinalIgnoreCase));
}
