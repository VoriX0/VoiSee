using System.Threading;

namespace VoiSe.Audio;

/// <summary>Realtime processors for the expandable, multi-parameter voice-effect catalog.</summary>
internal sealed class CreativeVoiceEffectsProcessor
{
    private const int Rate = 48_000;
    private const int Channels = 2;
    private const int ParameterSlots = 3;
    private static readonly float[] VowelCenters = { 800, 530, 300, 500, 350 };
    private float[] _parameters = new float[Enum.GetValues<VoiceEffectKind>().Length * ParameterSlots];
    private readonly float[][] _pitch = Buffers(8192); private readonly int[] _pitchWrite = new int[Channels]; private double _pitchPhase;
    private readonly float[] _trackerPrevious = new float[Channels]; private readonly int[] _trackerFrames = new int[Channels]; private readonly int[] _trackerPeriod = { 240, 240 };
    private readonly float[] _growlPrevious = new float[Channels]; private readonly float[] _growlPolarity = { 1, 1 };
    private readonly double[] _fryPhase = new double[Channels]; private uint _noise = 0x6E624EB7u;
    private double _chopperPhase;
    private readonly float[] _vowelLow = new float[Channels]; private readonly float[] _vowelBand = new float[Channels];
    private readonly float[] _wahEnvelope = new float[Channels]; private readonly float[] _wahLow = new float[Channels]; private readonly float[] _wahBand = new float[Channels];
    private readonly float[] _frequencyPrevious = new float[Channels]; private double _frequencyPhase;
    private readonly float[][] _freeze = Buffers(48_000); private readonly int[] _freezeWrite = new int[Channels]; private readonly int[] _freezeRead = new int[Channels]; private readonly bool[] _freezeReady = new bool[Channels];
    private readonly float[][] _blur = Buffers(8192); private readonly int[] _blurWrite = new int[Channels];
    private readonly float[][] _glitch = Buffers(8192); private readonly int[] _glitchWrite = new int[Channels]; private readonly int[] _glitchRead = new int[Channels]; private int _glitchRemaining;
    private readonly float[] _codecHeld = new float[Channels]; private int _codecCounter; private int _codecDrop;
    private readonly float[][] _cassette = Buffers(4096); private readonly int[] _cassetteWrite = new int[Channels]; private double _cassettePhase;
    private readonly float[][] _shimmer = Buffers(16_384); private readonly int[] _shimmerWrite = new int[Channels]; private double _shimmerPhase;
    private double _mutationPhase; private readonly float[] _mutationLow = new float[Channels];
    private readonly float[][] _environment = Buffers(48_000); private readonly int[] _environmentWrite = new int[Channels];

    internal float[] ParametersSnapshot => Volatile.Read(ref _parameters);

    internal void Update(EffectSettings settings)
    {
        var values = new float[Enum.GetValues<VoiceEffectKind>().Length * ParameterSlots];
        foreach (var effect in VoiceEffectCatalog.All)
        {
            for (var slot = 0; slot < Math.Min(ParameterSlots, effect.Parameters.Count); slot++)
            {
                var descriptor = effect.Parameters[slot];
                var key = VoiceEffectCatalog.ParameterKey(effect.Id, descriptor.Id);
                var value = settings.EffectParameters.TryGetValue(key, out var stored) ? stored : (float)descriptor.DefaultValue;
                values[(int)effect.Kind * ParameterSlots + slot] = Math.Clamp(value, (float)descriptor.Minimum, (float)descriptor.Maximum);
            }
        }
        Volatile.Write(ref _parameters, values);
    }

    internal float Process(VoiceEffectKind effect, float sample, int channel, float amount, float[] parameters)
    {
        var strength = Math.Clamp(Math.Abs(amount), 0, 1);
        var wet = effect switch
        {
            VoiceEffectKind.AutoTune => Tune(sample, channel, strength, parameters, monotone: false),
            VoiceEffectKind.Monotone => Tune(sample, channel, strength, parameters, monotone: true),
            VoiceEffectKind.Growl => Growl(sample, channel, strength, P(parameters, effect, 0)),
            VoiceEffectKind.VocalFry => VocalFry(sample, channel, strength, P(parameters, effect, 0)),
            VoiceEffectKind.Chopper => Chopper(sample, channel, strength, P(parameters, effect, 0)),
            VoiceEffectKind.VowelMorph => Vowel(sample, channel, strength, P(parameters, effect, 0), P(parameters, effect, 1)),
            VoiceEffectKind.AutoWah => Wah(sample, channel, strength, P(parameters, effect, 0), P(parameters, effect, 1)),
            VoiceEffectKind.FrequencyShift => FrequencyShift(sample, channel, strength, P(parameters, effect, 0)),
            VoiceEffectKind.SpectralFreeze => Freeze(sample, channel, strength, P(parameters, effect, 0)),
            VoiceEffectKind.SpectralBlur => Blur(sample, channel, strength, P(parameters, effect, 0)),
            VoiceEffectKind.Glitch => Glitch(sample, channel, strength, P(parameters, effect, 0)),
            VoiceEffectKind.BadConnection => BadConnection(sample, channel, strength, P(parameters, effect, 0)),
            VoiceEffectKind.Cassette => Cassette(sample, channel, strength, P(parameters, effect, 0), P(parameters, effect, 1)),
            VoiceEffectKind.Shimmer => Shimmer(sample, channel, strength, P(parameters, effect, 0), P(parameters, effect, 1)),
            VoiceEffectKind.Mutation => Mutation(sample, channel, strength, P(parameters, effect, 0)),
            VoiceEffectKind.Environment => Environment(sample, channel, strength, P(parameters, effect, 0), P(parameters, effect, 1)),
            _ => sample
        };
        if (amount >= 0 && amount <= 1) return wet;
        var depth = amount >= 0 ? Math.Abs(amount) : -Math.Abs(amount);
        return sample + (wet - sample) * depth;
    }

    private float Tune(float sample, int channel, float amount, float[] p, bool monotone)
    {
        TrackPitch(sample, channel);
        var hz = Rate / (double)Math.Max(48, _trackerPeriod[channel]);
        var midi = 69.0 + 12.0 * Math.Log2(Math.Max(30, hz) / 440.0);
        var note = P(p, monotone ? VoiceEffectKind.Monotone : VoiceEffectKind.AutoTune, 0);
        var target = monotone ? 48 + note : Math.Round((midi - note) / 12.0) * 12.0 + note;
        var correction = Math.Clamp(target - midi, -12, 12);
        var secondary = P(p, monotone ? VoiceEffectKind.Monotone : VoiceEffectKind.AutoTune, 1) / 100f;
        var semitones = (float)(correction * amount * (monotone ? 1.0 - secondary * 0.35 : 0.25 + secondary * 0.75));
        var shifted = PitchShift(sample, channel, semitones);
        return Mix(sample, shifted, monotone ? 0.55f + amount * 0.45f : amount);
    }

    private void TrackPitch(float sample, int channel)
    {
        _trackerFrames[channel]++;
        if (_trackerPrevious[channel] <= 0 && sample > 0 && _trackerFrames[channel] is >= 48 and <= 1200)
        { _trackerPeriod[channel] = _trackerFrames[channel]; _trackerFrames[channel] = 0; }
        _trackerPrevious[channel] = sample;
    }

    private float PitchShift(float sample, int channel, float semitones)
    {
        var buffer = _pitch[channel]; var write = _pitchWrite[channel]; buffer[write] = sample;
        if (Math.Abs(semitones) < .01f) { _pitchWrite[channel] = (write + 1) % buffer.Length; return sample; }
        var ratio = Math.Pow(2, semitones / 12.0);
        if (channel == 0) { _pitchPhase += (1 - ratio) / 2048.0; while (_pitchPhase < 0) _pitchPhase++; while (_pitchPhase >= 1) _pitchPhase--; }
        float sum = 0, weight = 0;
        for (var tap = 0; tap < 4; tap++)
        {
            var phase = (float)((_pitchPhase + tap * .25) % 1.0);
            var window = .5f - .5f * MathF.Cos(phase * MathF.PI * 2);
            sum += Read(buffer, write, 128 + phase * 2048) * window; weight += window;
        }
        _pitchWrite[channel] = (write + 1) % buffer.Length;
        return weight > .001f ? sum / weight : sample;
    }

    private float Growl(float x, int c, float a, float throat)
    {
        if (_growlPrevious[c] <= 0 && x > 0) _growlPolarity[c] = -_growlPolarity[c]; _growlPrevious[c] = x;
        var sub = x * _growlPolarity[c]; var y = MathF.Tanh((x * .55f + sub * (1 + throat / 100f)) * (1.4f + a * 2));
        return Mix(x, y * .82f, a);
    }

    private float VocalFry(float x, int c, float a, float crackle)
    {
        _fryPhase[c] += (55 + crackle * .7) / Rate; if (_fryPhase[c] >= 1) _fryPhase[c]--;
        _noise = unchecked(_noise * 1664525u + 1013904223u);
        var jitter = ((_noise >> 16) / 65535f - .5f) * crackle / 250f;
        var pulse = MathF.Exp(-35 * MathF.Abs((float)_fryPhase[c] - .08f));
        return Mix(x, MathF.Tanh(x * .7f + MathF.Sign(x) * pulse * (.18f + jitter)), a);
    }

    private float Chopper(float x, int c, float a, float rate)
    {
        if (c == 0) { _chopperPhase += Math.Max(1, rate) / Rate; if (_chopperPhase >= 1) _chopperPhase--; }
        var gate = _chopperPhase < .58 ? 1f : 0f; return Mix(x, x * gate, a);
    }

    private float Vowel(float x, int c, float a, float vowel, float resonance)
    {
        var f = 2 * MathF.Sin(MathF.PI * VowelCenters[(int)Math.Clamp(vowel, 0, 4)] / Rate);
        _vowelLow[c] += f * _vowelBand[c]; var high = x - _vowelLow[c] - (.38f - resonance / 500f) * _vowelBand[c]; _vowelBand[c] += f * high;
        return Mix(x, MathF.Tanh(_vowelBand[c] * 2.4f + x * .25f), a);
    }

    private float Wah(float x, int c, float a, float sensitivity, float resonance)
    {
        _wahEnvelope[c] += (Math.Abs(x) - _wahEnvelope[c]) * (Math.Abs(x) > _wahEnvelope[c] ? .04f : .002f);
        var hz = 250 + Math.Clamp(_wahEnvelope[c] * (900 + sensitivity * 45), 0, 4200); var f = 2 * MathF.Sin(MathF.PI * hz / Rate);
        _wahLow[c] += f * _wahBand[c]; var high = x - _wahLow[c] - (.45f - resonance / 300f) * _wahBand[c]; _wahBand[c] += f * high;
        return Mix(x, _wahBand[c] * 1.7f, a);
    }

    private float FrequencyShift(float x, int c, float a, float shift)
    {
        if (c == 0) { _frequencyPhase += 2 * Math.PI * shift / Rate; if (_frequencyPhase > Math.PI * 2) _frequencyPhase -= Math.PI * 2; if (_frequencyPhase < -Math.PI * 2) _frequencyPhase += Math.PI * 2; }
        var quadrature = x - _frequencyPrevious[c]; _frequencyPrevious[c] = x;
        var y = x * (float)Math.Cos(_frequencyPhase) - quadrature * (float)Math.Sin(_frequencyPhase) * 3;
        return Mix(x, y, a);
    }

    private float Freeze(float x, int c, float a, float holdMs)
    {
        var length = Math.Clamp((int)(holdMs * Rate / 1000), 480, _freeze[c].Length); var w = _freezeWrite[c];
        if (!_freezeReady[c])
        {
            _freeze[c][w++] = x;
            if (w >= length) { w = 0; _freezeReady[c] = true; _freezeRead[c] = 0; }
            _freezeWrite[c] = w;
            return x;
        }
        var read = _freezeRead[c] % length;
        var frozen = _freeze[c][read];
        _freezeRead[c] = (read + 1) % length;
        return Mix(x, frozen, a);
    }

    private float Blur(float x, int c, float a, float blur)
    {
        var b = _blur[c]; var w = _blurWrite[c]; b[w] = x; var spread = 80 + blur * 35;
        var y = (Read(b, w, spread) + Read(b, w, spread * 1.73) + Read(b, w, spread * 2.41)) / 3f; _blurWrite[c] = (w + 1) % b.Length;
        return Mix(x, y, a * .85f);
    }

    private float Glitch(float x, int c, float a, float fragmentMs)
    {
        var b = _glitch[c]; var w = _glitchWrite[c]; b[w] = x;
        if (c == 0 && _glitchRemaining-- <= 0) { _noise = unchecked(_noise * 1103515245u + 12345u); _glitchRemaining = Math.Max(32, (int)(fragmentMs * Rate / 1000)); _glitchRead[0] = (w - (int)(_noise % 3000) + b.Length) % b.Length; _glitchRead[1] = _glitchRead[0]; }
        var y = b[_glitchRead[c]++ % b.Length]; _glitchWrite[c] = (w + 1) % b.Length; return Mix(x, y, a);
    }

    private float BadConnection(float x, int c, float a, float noise)
    {
        if (c == 0 && _codecCounter++ % Math.Max(1, 2 + (int)(a * 14)) == 0) { _noise = unchecked(_noise * 1664525u + 1013904223u); if ((_noise & 255) < a * 20) _codecDrop = 120 + (int)(a * 900); }
        if (_codecDrop > 0) { if (c == 1) _codecDrop--; return Mix(x, 0, a); }
        var levels = Math.Max(8, 128 - (int)(a * 112)); _codecHeld[c] = MathF.Round(x * levels) / levels;
        var hiss = ((_noise >> 16) / 65535f - .5f) * noise / 500f; return Mix(x, _codecHeld[c] + hiss, a);
    }

    private float Cassette(float x, int c, float a, float wear, float noise)
    {
        var b = _cassette[c]; var w = _cassetteWrite[c]; b[w] = x; if (c == 0) { _cassettePhase += 2 * Math.PI * (.35 + wear / 80) / Rate; if (_cassettePhase > Math.PI * 2) _cassettePhase -= Math.PI * 2; }
        var y = Read(b, w, 80 + Math.Sin(_cassettePhase) * (2 + wear / 8)); _cassetteWrite[c] = (w + 1) % b.Length;
        _noise = unchecked(_noise * 1664525u + 1013904223u); var hiss = ((_noise >> 16) / 65535f - .5f) * noise / 450f;
        return Mix(x, MathF.Tanh(y * (1.2f + wear / 80f)) * .82f + hiss, a);
    }

    private float Shimmer(float x, int c, float a, float interval, float tail)
    {
        var b = _shimmer[c]; var w = _shimmerWrite[c]; var delayed = Read(b, w, 3600); b[w] = Math.Clamp(x + delayed * (.25f + tail / 180f), -1, 1); _shimmerWrite[c] = (w + 1) % b.Length;
        if (c == 0) { _shimmerPhase += (1 - Math.Pow(2, interval / 12)) / 1800; while (_shimmerPhase < 0) _shimmerPhase++; }
        var raised = Read(b, w, 200 + _shimmerPhase * 1800); return Mix(x, Math.Clamp(raised * 1.15f + delayed * .35f, -1, 1), a);
    }

    private float Mutation(float x, int c, float a, float motion)
    {
        if (c == 0) { _mutationPhase += 2 * Math.PI * (.12 + motion / 180) / Rate; if (_mutationPhase > Math.PI * 2) _mutationPhase -= Math.PI * 2; }
        var alpha = .015f + .06f * (.5f + .5f * (float)Math.Sin(_mutationPhase)); _mutationLow[c] += alpha * (x - _mutationLow[c]);
        var ring = x * (float)Math.Sin(_mutationPhase * (18 + motion * .3));
        var y = MathF.Tanh((_mutationLow[c] * .65f + (x - _mutationLow[c]) * (.15f + .85f * (float)Math.Abs(Math.Sin(_mutationPhase * .73))) + ring * .65f) * 2.5f);
        return Mix(x, y * .82f, a);
    }

    private float Environment(float x, int c, float a, float room, float size)
    {
        if (size <= .001f || a <= .001f) return x;
        var b = _environment[c]; var w = _environmentWrite[c]; var scale = .55 + size / 75; var baseDelay = room switch { < .5f => 900, < 1.5f => 1400, < 2.5f => 4200, < 3.5f => 2600, _ => 6800 };
        var t1 = Read(b, w, baseDelay * scale); var t2 = Read(b, w, baseDelay * 1.73 * scale); var t3 = Read(b, w, baseDelay * 2.37 * scale); var wet = t1 * .52f + t2 * .31f + t3 * .22f;
        b[w] = Math.Clamp(x + wet * (.15f + a * .35f), -1, 1); _environmentWrite[c] = (w + 1) % b.Length;
        var roomMix = a * Math.Clamp(size / 100f, 0, 1); return Mix(x, Math.Clamp(x * .42f + wet * .86f, -1, 1), roomMix);
    }

    private static float P(float[] values, VoiceEffectKind effect, int slot) => values[(int)effect * ParameterSlots + slot];
    private static float[][] Buffers(int length) => [new float[length], new float[length]];
    private static float Read(float[] b, int write, double delay) { var r = write - Math.Clamp(delay, 1, b.Length - 2); while (r < 0) r += b.Length; var i = (int)r; var f = (float)(r - i); return b[i] * (1 - f) + b[(i + 1) % b.Length] * f; }
    private static float Mix(float dry, float wet, float amount) => dry + (wet - dry) * Math.Clamp(amount, 0, 1);
}
