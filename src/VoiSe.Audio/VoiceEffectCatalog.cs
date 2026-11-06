using System.Collections.ObjectModel;

namespace VoiSe.Audio;

public sealed record VoiceEffectDescriptor(string Id, VoiceEffectKind Kind, double Minimum, double Maximum, double DefaultValue);

/// <summary>Stable effect IDs and UI ranges shared by persisted snapshots and the rack.</summary>
public static class VoiceEffectCatalog
{
    public static IReadOnlyList<VoiceEffectDescriptor> All { get; } = Array.AsReadOnly(
        Enum.GetValues<VoiceEffectKind>().Select(kind =>
        {
            var minimum = kind is VoiceEffectKind.VoiceGain or VoiceEffectKind.Pitch or VoiceEffectKind.Formant
                or VoiceEffectKind.Bass or VoiceEffectKind.Treble ? -100d : 0d;
            return new VoiceEffectDescriptor(
                kind.ToString(),
                kind,
                minimum,
                kind == VoiceEffectKind.Compressor ? 200 : 100,
                GetSafeDefault(kind));
        }).ToArray());
    private static readonly IReadOnlyDictionary<string, VoiceEffectDescriptor> ById =
        new ReadOnlyDictionary<string, VoiceEffectDescriptor>(All.ToDictionary(e => e.Id, StringComparer.OrdinalIgnoreCase));
    public static IReadOnlyList<string> Ids { get; } = Array.AsReadOnly(All.Select(e => e.Id).ToArray());
    public static IReadOnlyList<VoiceEffectDescriptor> Extended { get; } = Array.AsReadOnly(
        All.Where(effect => effect.Kind >= VoiceEffectKind.Telephone).ToArray());
    public static bool TryGet(string id, out VoiceEffectDescriptor descriptor) => ById.TryGetValue(id, out descriptor!);
    public static VoiceEffectDescriptor Get(string id) => ById[id];

    private static double GetSafeDefault(VoiceEffectKind kind) => kind switch
    {
        VoiceEffectKind.VoiceGain => 0,
        VoiceEffectKind.Gate => 100,
        VoiceEffectKind.Compressor => 100,
        VoiceEffectKind.Pitch => 35,
        VoiceEffectKind.Formant => 30,
        VoiceEffectKind.Bass => 35,
        VoiceEffectKind.Treble => 30,
        VoiceEffectKind.Distortion or VoiceEffectKind.BitCrusher or VoiceEffectKind.RingMod
            or VoiceEffectKind.BrokenRadio or VoiceEffectKind.Fuzz or VoiceEffectKind.Reverse
            or VoiceEffectKind.Granular or VoiceEffectKind.Resonator => 35,
        VoiceEffectKind.Stutter or VoiceEffectKind.Helicopter or VoiceEffectKind.Cyborg
            or VoiceEffectKind.Vocoder or VoiceEffectKind.Synth => 45,
        _ => 55
    };
}
