using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using System.Runtime.InteropServices;

namespace VoiSe.App;

internal sealed record VirtualCableConfigurationResult(
    bool InternalRenderFound,
    bool MicrophoneFound,
    bool InternalRenderNamed,
    bool MicrophoneNamed,
    bool InternalRenderHidden,
    bool MultichannelFound,
    bool MultichannelHidden,
    int RenamedCount,
    IReadOnlyList<string> Warnings)
{
    public bool RequiredEndpointsReady => InternalRenderFound && MicrophoneFound;
    public bool RequiredEndpointsNamed => InternalRenderNamed && MicrophoneNamed;
    public bool FullyConfigured => RequiredEndpointsNamed
        && InternalRenderHidden
        && (!MultichannelFound || MultichannelHidden);
}

/// <summary>
/// Applies user-facing names to the unchanged, signed VB-CABLE endpoints. Both
/// render pins are hidden from Windows pickers while retaining their Active bit,
/// so VoiSee can keep opening its internal route by ID. Failures are non-fatal.
/// </summary>
internal static class VirtualCableEndpointManager
{
    private const short VtLpwstr = 31;
    private const int HiddenEndpointFlag = 0x10000000;
    private static readonly PropertyKey DeviceDescription = new(
        new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 2);
    private static readonly PropertyKey InterfaceFriendlyName = new(
        new Guid("b3f8fa53-0004-438e-9003-51a46e139bfc"), 6);

    public static VirtualCableConfigurationResult Inspect() => ConfigureCore(applyChanges: false);

    public static VirtualCableConfigurationResult Configure() => ConfigureCore(applyChanges: true);

    public static IReadOnlyList<string> RestoreOriginalNames()
    {
        var warnings = new List<string>();
        using var enumerator = new MMDeviceEnumerator();
        RestoreFlow(DataFlow.Render, capture: false);
        RestoreFlow(DataFlow.Capture, capture: true);
        return warnings;

        void RestoreFlow(DataFlow flow, bool capture)
        {
            foreach (var device in enumerator.EnumerateAudioEndPoints(flow, DeviceState.All))
            {
                using (device)
                {
                    try
                    {
                        var properties = device.Properties;
                        if (!properties.Contains(InterfaceFriendlyName) || !properties.Contains(DeviceDescription))
                        {
                            continue;
                        }

                        var interfaceName = properties[InterfaceFriendlyName].Value as string;
                        var description = properties[DeviceDescription].Value as string;
                        var plan = VirtualCableEndpointPolicy.Plan(capture, interfaceName, description);
                        if (plan is null || !string.Equals(description, plan.TargetName, StringComparison.Ordinal))
                        {
                            continue;
                        }

                        if (plan.HideAfterRename)
                        {
                            var visibilityHr = SetEndpointVisibility(device.ID, visible: true);
                            if (visibilityHr < 0)
                            {
                                warnings.Add($"Could not restore visibility for {plan.TargetName}: 0x{visibilityHr:X8}.");
                            }
                        }

                        var originalName = plan.Kind switch
                        {
                            VirtualCableEndpointKind.InternalRender => "CABLE Input",
                            VirtualCableEndpointKind.UnusedMultichannelRender => "CABLE In 16ch",
                            VirtualCableEndpointKind.PublicMicrophone => "CABLE Output",
                            _ => throw new InvalidOperationException("Unsupported managed VB-CABLE endpoint kind.")
                        };
                        device.GetPropertyInformation(StorageAccessMode.ReadWrite);
                        SetString(device.Properties, DeviceDescription, originalName);
                    }
                    catch (Exception ex)
                    {
                        warnings.Add($"Endpoint {device.ID}: {ex.Message}");
                    }
                }
            }
        }
    }

    private static VirtualCableConfigurationResult ConfigureCore(bool applyChanges)
    {
        var internalFound = false;
        var microphoneFound = false;
        var internalNamed = false;
        var microphoneNamed = false;
        var internalHidden = false;
        var multichannelFound = false;
        var multichannelHidden = false;
        var renamed = 0;
        var warnings = new List<string>();

        using var enumerator = new MMDeviceEnumerator();
        ProcessFlow(DataFlow.Render, capture: false);
        ProcessFlow(DataFlow.Capture, capture: true);

        return new(internalFound, microphoneFound, internalNamed, microphoneNamed, internalHidden,
            multichannelFound, multichannelHidden, renamed, warnings);

        void ProcessFlow(DataFlow flow, bool capture)
        {
            foreach (var device in enumerator.EnumerateAudioEndPoints(flow, DeviceState.All))
            {
                using (device)
                {
                    try
                    {
                        if (!IsActive(device.State))
                        {
                            continue;
                        }

                        var properties = device.Properties;
                        if (!properties.Contains(InterfaceFriendlyName) || !properties.Contains(DeviceDescription))
                        {
                            continue;
                        }

                        var interfaceName = properties[InterfaceFriendlyName].Value as string;
                        var description = properties[DeviceDescription].Value as string;
                        var plan = VirtualCableEndpointPolicy.Plan(capture, interfaceName, description);
                        if (plan is null)
                        {
                            continue;
                        }

                        switch (plan.Kind)
                        {
                            case VirtualCableEndpointKind.InternalRender:
                                internalFound = true;
                                internalNamed |= string.Equals(description, plan.TargetName, StringComparison.Ordinal);
                                internalHidden |= IsHidden(device.State);
                                break;
                            case VirtualCableEndpointKind.PublicMicrophone:
                                microphoneFound = true;
                                microphoneNamed |= string.Equals(description, plan.TargetName, StringComparison.Ordinal);
                                break;
                            case VirtualCableEndpointKind.UnusedMultichannelRender:
                                multichannelFound = true;
                                multichannelHidden |= IsHidden(device.State);
                                break;
                        }

                        if (!applyChanges)
                        {
                            continue;
                        }

                        if (!string.Equals(description, plan.TargetName, StringComparison.Ordinal))
                        {
                            device.GetPropertyInformation(StorageAccessMode.ReadWrite);
                            SetString(device.Properties, DeviceDescription, plan.TargetName);
                            renamed++;
                            if (plan.Kind == VirtualCableEndpointKind.InternalRender)
                            {
                                internalNamed = true;
                            }
                            else if (plan.Kind == VirtualCableEndpointKind.PublicMicrophone)
                            {
                                microphoneNamed = true;
                            }
                        }

                        if (plan.HideAfterRename && !IsHidden(device.State))
                        {
                            var hr = SetEndpointVisibility(device.ID, visible: false);
                            if (hr >= 0)
                            {
                                if (plan.Kind == VirtualCableEndpointKind.InternalRender)
                                {
                                    internalHidden = true;
                                }
                                else if (plan.Kind == VirtualCableEndpointKind.UnusedMultichannelRender)
                                {
                                    multichannelHidden = true;
                                }
                            }
                            else
                            {
                                warnings.Add($"Could not hide {plan.TargetName}: 0x{hr:X8}.");
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        warnings.Add($"Endpoint {device.ID}: {ex.Message}");
                    }
                }
            }
        }
    }

    private static bool IsActive(DeviceState state) => ((int)state & (int)DeviceState.Active) != 0;

    private static bool IsHidden(DeviceState state) => ((int)state & HiddenEndpointFlag) != 0;

    private static void SetString(PropertyStore properties, PropertyKey key, string value)
    {
        var variant = new PropVariant
        {
            vt = VtLpwstr,
            pointerValue = Marshal.StringToCoTaskMemUni(value)
        };

        try
        {
            properties.SetValue(key, variant);
            properties.Commit();
        }
        finally
        {
            Marshal.FreeCoTaskMem(variant.pointerValue);
        }
    }

    private static int SetEndpointVisibility(string endpointId, bool visible)
    {
        object? policyObject = null;
        try
        {
            var type = Type.GetTypeFromCLSID(
                new Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9"),
                throwOnError: true)!;
            policyObject = Activator.CreateInstance(type);
            return ((IPolicyConfig)policyObject!).SetEndpointVisibility(endpointId, visible ? 1 : 0);
        }
        finally
        {
            if (policyObject is not null && Marshal.IsComObject(policyObject))
            {
                Marshal.FinalReleaseComObject(policyObject);
            }
        }
    }

    // Undocumented interface used by the Windows sound control panel. It is
    // isolated here so a Windows change can only disable the optional hiding
    // step; endpoint naming and the audio path continue to work.
    [ComImport]
    [Guid("f8679f50-850a-41cf-9c72-430f290290c8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceId, IntPtr format);
        [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int isDefault, IntPtr format);
        [PreserveSig] int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
        [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceId, IntPtr endpointFormat, IntPtr mixFormat);
        [PreserveSig] int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int isDefault, IntPtr defaultPeriod, IntPtr minimumPeriod);
        [PreserveSig] int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string deviceId, IntPtr period);
        [PreserveSig] int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string deviceId, IntPtr mode);
        [PreserveSig] int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string deviceId, IntPtr mode);
        [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string deviceId, IntPtr key, IntPtr value);
        [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string deviceId, IntPtr key, IntPtr value);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int role);
        [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int visible);
    }
}
