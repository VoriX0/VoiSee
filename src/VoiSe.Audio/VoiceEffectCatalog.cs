using System.Collections.ObjectModel;

namespace VoiSe.Audio;

public enum VoiceEffectParameterControl { Slider, Choice, Toggle }

public sealed record VoiceEffectParameterDescriptor(
    string Id,
    double Minimum,
    double Maximum,
    double DefaultValue,
    VoiceEffectParameterControl Control = VoiceEffectParameterControl.Slider,
    IReadOnlyList<string>? Choices = null)
{
    public bool IsBipolar => Minimum < 0 && Maximum > 0;
}

public sealed record VoiceEffectDescriptor(string Id, VoiceEffectKind Kind, double Minimum, double Maximum, double DefaultValue,
    IReadOnlyList<VoiceEffectParameterDescriptor> Parameters)
{
    public bool IsBipolar => Minimum < 0 && Maximum > 0;
}

/// <summary>Stable effect IDs and UI ranges shared by persisted snapshots and the rack.</summary>
public static class VoiceEffectCatalog
{
    public const double ExperimentalMinimum = -10_000;
    public const double ExperimentalMaximum = 10_000;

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
                0,
                GetParameters(kind));
        }).ToArray());
    private static readonly IReadOnlyDictionary<string, VoiceEffectDescriptor> ById =
        new ReadOnlyDictionary<string, VoiceEffectDescriptor>(All.ToDictionary(e => e.Id, StringComparer.OrdinalIgnoreCase));
    private static readonly HashSet<VoiceEffectKind> RetiredKinds =
    [
        VoiceEffectKind.Radio, VoiceEffectKind.Chipmunk, VoiceEffectKind.Giant, VoiceEffectKind.Ghost,
        VoiceEffectKind.GenderMale, VoiceEffectKind.GenderFemale, VoiceEffectKind.Chopper,
        VoiceEffectKind.BadConnection, VoiceEffectKind.Cassette, VoiceEffectKind.Phaser,
        VoiceEffectKind.Ensemble, VoiceEffectKind.Granular, VoiceEffectKind.SpectralFreeze,
        VoiceEffectKind.Mutation, VoiceEffectKind.Space, VoiceEffectKind.Possessed,
        VoiceEffectKind.BrokenRadio, VoiceEffectKind.Overdrive
    ];
    public static IReadOnlyList<VoiceEffectDescriptor> Available { get; } = Array.AsReadOnly(All.Where(effect => !RetiredKinds.Contains(effect.Kind)).ToArray());
    public static IReadOnlyList<string> Ids { get; } = Array.AsReadOnly(Available.Select(e => e.Id).ToArray());
    public static IReadOnlyList<VoiceEffectDescriptor> Extended { get; } = Array.AsReadOnly(
        Available.Where(effect => effect.Kind >= VoiceEffectKind.Telephone).ToArray());
    public static bool IsAvailable(VoiceEffectKind kind) => !RetiredKinds.Contains(kind);
    public static bool TryGet(string id, out VoiceEffectDescriptor descriptor) => ById.TryGetValue(id, out descriptor!);
    public static VoiceEffectDescriptor Get(string id) => ById[id];

    public static string ParameterKey(string effectId, string parameterId) => $"{effectId}.{parameterId}";

    private static IReadOnlyList<VoiceEffectParameterDescriptor> GetParameters(VoiceEffectKind kind)
    {
        static VoiceEffectParameterDescriptor Slider(string id, double min, double max, double value) => new(id, min, max, value);
        static VoiceEffectParameterDescriptor Choice(string id, params string[] values) =>
            new(id, 0, values.Length - 1, 0, VoiceEffectParameterControl.Choice, Array.AsReadOnly(values));
        static VoiceEffectParameterDescriptor Toggle(string id, bool value = false) =>
            new(id, 0, 1, value ? 1 : 0, VoiceEffectParameterControl.Toggle);

        VoiceEffectParameterDescriptor[] parameters = kind switch
        {
            VoiceEffectKind.Gate => [Slider("Release", 10, 500, 120)],
            VoiceEffectKind.Compressor => [Slider("Ratio", 1, 20, 3), Slider("Attack", 1, 100, 12)],
            VoiceEffectKind.Pitch => [Slider("Smoothness", 0, 100, 78)],
            VoiceEffectKind.Formant => [Slider("Resonance", 0, 100, 55)],
            VoiceEffectKind.Bass or VoiceEffectKind.Treble => [Slider("Frequency", 80, 8000, kind == VoiceEffectKind.Bass ? 180 : 3200)],
            VoiceEffectKind.Robot or VoiceEffectKind.RingMod => [Slider("Frequency", 20, 1200, kind == VoiceEffectKind.Robot ? 72 : 180)],
            VoiceEffectKind.Tremolo or VoiceEffectKind.Vibrato or VoiceEffectKind.Chopper => [Slider("Rate", 1, 30, kind == VoiceEffectKind.Chopper ? 8 : 7)],
            VoiceEffectKind.Echo => [Slider("Delay", 25, 1000, 250), Slider("Feedback", 0, 95, 38)],
            VoiceEffectKind.Reverb => [Slider("RoomSize", 0, 100, 55), Slider("Damping", 0, 100, 45)],
            VoiceEffectKind.BadConnection => [Slider("Noise", 0, 100, 25)],
            VoiceEffectKind.BitCrusher => [Slider("Resolution", 2, 16, 8)],
            VoiceEffectKind.Mutation => [Slider("Motion", 0, 100, 50)],
            VoiceEffectKind.Chorus or VoiceEffectKind.Flanger or VoiceEffectKind.Phaser or VoiceEffectKind.Ensemble => [Slider("Rate", 1, 20, 6)],
            VoiceEffectKind.Doubler => [Slider("Delay", 5, 80, 24)],
            VoiceEffectKind.Space or VoiceEffectKind.Cave => [Slider("Tail", 0, 100, 55)],
            VoiceEffectKind.Stutter or VoiceEffectKind.Glitch => [Slider("Fragment", 10, 500, 90)],
            VoiceEffectKind.Wobbly or VoiceEffectKind.Helicopter => [Slider("Rate", 1, 30, 6)],
            VoiceEffectKind.Synth => [Slider("Metal", 0, 100, 50)],
            VoiceEffectKind.Telephone => [Slider("Bandwidth", 0, 100, 55)],
            VoiceEffectKind.Vocoder => [Slider("Carrier", 40, 800, 110)],
            VoiceEffectKind.Underwater => [Slider("Depth", 0, 100, 55)],
            VoiceEffectKind.Whisper => [Slider("Breath", 0, 100, 65)],
            VoiceEffectKind.Nasal or VoiceEffectKind.Resonator => [Slider("Resonance", 0, 100, 55)],
            VoiceEffectKind.Harmonizer => [Slider("Interval", -12, 12, 7), Slider("Voices", 1, 3, 1)],
            VoiceEffectKind.Reverse => [Slider("Fragment", 10, 500, 120), Toggle("PhraseMode")],
            VoiceEffectKind.Granular => [Slider("Fragment", 10, 250, 60)],
            VoiceEffectKind.AutoTune => [Choice("Note", "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"), Slider("Speed", 0, 100, 72)],
            VoiceEffectKind.Monotone => [Choice("Note", "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"), Slider("Naturalness", 0, 100, 35)],
            VoiceEffectKind.Growl => [Slider("Throat", 0, 100, 60)],
            VoiceEffectKind.VocalFry => [Slider("Crackle", 0, 100, 55)],
            VoiceEffectKind.VowelMorph => [Choice("Vowel", "A", "E", "I", "O", "U"), Slider("Resonance", 0, 100, 65)],
            VoiceEffectKind.AutoWah => [Slider("Sensitivity", 0, 100, 55), Slider("Resonance", 0, 100, 60)],
            VoiceEffectKind.FrequencyShift => [Slider("Shift", -1000, 1000, 180)],
            VoiceEffectKind.SpectralFreeze => [Slider("Hold", 20, 1000, 220)],
            VoiceEffectKind.SpectralBlur => [Slider("Blur", 0, 100, 55)],
            VoiceEffectKind.Cassette => [Slider("Wear", 0, 100, 45), Slider("Noise", 0, 100, 20)],
            VoiceEffectKind.Shimmer => [Slider("Interval", 7, 24, 12), Slider("Tail", 0, 100, 60)],
            VoiceEffectKind.Environment => [Choice("Room", "Studio", "Bathroom", "Cathedral", "Tunnel", "Canyon"), Slider("Size", 0, 100, 55)],
            _ => []
        };
        return Array.AsReadOnly(parameters);
    }

}
