using System.Threading;

namespace VoiSe.Audio;

/// <summary>
/// Scalable DSP bank for effects added after the original fixed VoiSee schema.
/// Settings are snapshotted once per audio block and processing allocates no memory.
/// </summary>
internal sealed class ExtendedVoiceEffectsProcessor
{
    private const int SampleRate = 48_000;
    private const int Channels = 2;
    private const int ReverseFrames = 24_000;
    private const int ReversePhraseFrames = SampleRate * 12;
    private const int ReversePhraseReleaseFrames = SampleRate * 550 / 1000;
    private const int ReversePhraseMinimumFrames = SampleRate * 40 / 1000;
    private const float ReversePhraseStartThreshold = 0.015f;
    private const float ReversePhraseContinueThreshold = 0.006f;
    private float[] _amounts = new float[Enum.GetValues<VoiceEffectKind>().Length];

    private readonly float[] _telephoneLow = new float[Channels];
    private readonly float[] _telephoneBand = new float[Channels];
    private readonly float[] _underwaterLow = new float[Channels];
    private readonly float[] _whisperEnvelope = new float[Channels];
    private readonly float[] _whisperPrevious = new float[Channels];
    private readonly float[] _nasalLow = new float[Channels];
    private readonly float[] _nasalBand = new float[Channels];
    private readonly float[][] _hollowBuffer = CreateBuffers(512);
    private readonly int[] _hollowIndex = new int[Channels];
    private readonly float[] _octaverPrevious = new float[Channels];
    private readonly float[] _octaverPolarity = { 1, 1 };
    private readonly float[][] _harmonizerBuffer = CreateBuffers(4096);
    private readonly int[] _harmonizerIndex = new int[Channels];
    private double _harmonizerPhase;
    private readonly float[][] _ensembleBuffer = CreateBuffers(4096);
    private readonly int[] _ensembleIndex = new int[Channels];
    private double _ensemblePhase;
    private readonly float[][] _spaceBuffer = CreateBuffers(8192);
    private readonly int[] _spaceIndex = new int[Channels];
    private double _spacePhase;
    private readonly float[][] _caveBuffer = CreateBuffers(24_000);
    private readonly int[] _caveIndex = new int[Channels];
    private float[][] _reverseWrite = CreateBuffers(ReverseFrames);
    private float[][] _reverseRead = CreateBuffers(ReverseFrames);
    private readonly int[] _reverseIndex = new int[Channels];
    private float[][]? _reversePhraseBuffer;
    private bool _reversePhraseMode;
    private bool _reversePhraseModeApplied;
    private bool _reversePhraseCapturing;
    private bool _reversePhrasePlaying;
    private bool _reversePhraseFinishAfterFrame;
    private int _reversePhraseWrite;
    private int _reversePhraseLastVoice;
    private int _reversePhraseSilenceFrames;
    private int _reversePhrasePlaybackIndex;
    private float _reversePhraseFramePeak;
    private readonly float[][] _granularBuffer = CreateBuffers(4096);
    private readonly int[] _granularWrite = new int[Channels];
    private readonly int[] _granularPosition = new int[Channels];
    private readonly int[] _granularStart = new int[Channels];
    private readonly float[] _synthPrevious = new float[Channels];
    private readonly int[] _synthFramesSinceCrossing = new int[Channels];
    private readonly int[] _synthPeriod = { 218, 218 };
    private readonly double[] _synthPhase = new double[Channels];
    private readonly float[] _synthEnvelope = new float[Channels];
    private readonly float[][] _resonatorBuffer = CreateBuffers(4096);
    private readonly int[] _resonatorIndex = new int[Channels];
    private double _underwaterPhase;
    private uint _noiseState = 0xA17C93E5u;
    private float _telephoneBandwidth = 55, _underwaterDepth = 55, _whisperBreath = 65, _nasalResonance = 55;
    private float _harmonizerInterval = 7, _harmonizerVoices = 1, _ensembleRate = 6, _spaceTail = 55, _caveTail = 55;
    private float _reverseFragment = 120, _granularFragment = 60, _synthMetal = 50, _resonatorResonance = 55;

    internal float[] AmountsSnapshot => Volatile.Read(ref _amounts);

    internal void Update(EffectSettings settings)
    {
        var amounts = new float[Enum.GetValues<VoiceEffectKind>().Length];
        foreach (var pair in settings.ExtendedEffectAmounts ?? new())
        {
            var index = (int)pair.Key;
            if ((uint)index < (uint)amounts.Length)
                amounts[index] = Math.Clamp(pair.Value, -4.0f, 4.0f);
        }
        _telephoneBandwidth = Parameter(settings, VoiceEffectKind.Telephone, "Bandwidth", 55);
        _underwaterDepth = Parameter(settings, VoiceEffectKind.Underwater, "Depth", 55);
        _whisperBreath = Parameter(settings, VoiceEffectKind.Whisper, "Breath", 65);
        _nasalResonance = Parameter(settings, VoiceEffectKind.Nasal, "Resonance", 55);
        _harmonizerInterval = Parameter(settings, VoiceEffectKind.Harmonizer, "Interval", 7);
        _harmonizerVoices = Parameter(settings, VoiceEffectKind.Harmonizer, "Voices", 1);
        _ensembleRate = Parameter(settings, VoiceEffectKind.Ensemble, "Rate", 6);
        _spaceTail = Parameter(settings, VoiceEffectKind.Space, "Tail", 55);
        _caveTail = Parameter(settings, VoiceEffectKind.Cave, "Tail", 55);
        _reverseFragment = Parameter(settings, VoiceEffectKind.Reverse, "Fragment", 120);
        _reversePhraseMode = Parameter(settings, VoiceEffectKind.Reverse, "PhraseMode", 0) >= .5f;
        if (_reversePhraseMode) _reversePhraseBuffer ??= CreateBuffers(ReversePhraseFrames);
        _granularFragment = Parameter(settings, VoiceEffectKind.Granular, "Fragment", 60);
        _synthMetal = Parameter(settings, VoiceEffectKind.Synth, "Metal", 50);
        _resonatorResonance = Parameter(settings, VoiceEffectKind.Resonator, "Resonance", 55);
        Volatile.Write(ref _amounts, amounts);
    }

    internal float Process(VoiceEffectKind effect, float sample, int channel, float amount)
    {
        var magnitude = Math.Abs(amount);
        var safeAmount = Math.Min(magnitude, 1.0f);
        var effected = ProcessCore(effect, sample, channel, safeAmount);
        if (amount is >= 0.0f and <= 1.0f)
            return effected;

        // Values outside the normal slider range exaggerate (or invert) the wet
        // difference without feeding unsafe parameters into delays and filters.
        var depth = amount >= 0 ? magnitude : -magnitude;
        return sample + (effected - sample) * depth;
    }

    private float ProcessCore(VoiceEffectKind effect, float sample, int channel, float amount) => effect switch
    {
        VoiceEffectKind.Telephone => Telephone(sample, channel, amount),
        VoiceEffectKind.Underwater => Underwater(sample, channel, amount),
        VoiceEffectKind.Whisper => Whisper(sample, channel, amount),
        VoiceEffectKind.Nasal => Nasal(sample, channel, amount),
        VoiceEffectKind.Hollow => Hollow(sample, channel, amount),
        VoiceEffectKind.Overdrive => Overdrive(sample, amount),
        VoiceEffectKind.Fuzz => Fuzz(sample, amount),
        VoiceEffectKind.Octaver => Octaver(sample, channel, amount),
        VoiceEffectKind.Harmonizer => Harmonizer(sample, channel, amount),
        VoiceEffectKind.Ensemble => Ensemble(sample, channel, amount),
        VoiceEffectKind.Space => Space(sample, channel, amount),
        VoiceEffectKind.Cave => Cave(sample, channel, amount),
        VoiceEffectKind.Reverse => Reverse(sample, channel, amount),
        VoiceEffectKind.Granular => Granular(sample, channel, amount),
        VoiceEffectKind.Synth => Synth(sample, channel, amount),
        VoiceEffectKind.Resonator => Resonator(sample, channel, amount),
        _ => sample
    };

    private float Telephone(float sample, int channel, float amount)
    {
        if (amount <= 0.001f) return sample;
        var bandwidth = Math.Clamp(_telephoneBandwidth / 100f, 0, 1);
        _telephoneLow[channel] += (0.005f + bandwidth * .018f) * (sample - _telephoneLow[channel]);
        var highPassed = sample - _telephoneLow[channel];
        _telephoneBand[channel] += (.14f + bandwidth * .28f) * (highPassed - _telephoneBand[channel]);
        var asymmetric = _telephoneBand[channel] >= 0
            ? MathF.Tanh(_telephoneBand[channel] * (3.0f + amount * 3.0f))
            : MathF.Tanh(_telephoneBand[channel] * (2.0f + amount * 1.5f)) * 0.82f;
        return Lerp(sample, asymmetric * 0.76f, 0.45f + amount * 0.55f);
    }

    private float Underwater(float sample, int channel, float amount)
    {
        if (channel == 0) Advance(ref _underwaterPhase, 0.42 + amount * 0.45);
        var depth = _underwaterDepth / 100f;
        var alpha = 0.006f + (1.0f - depth) * 0.035f;
        _underwaterLow[channel] += alpha * (sample - _underwaterLow[channel]);
        var motion = 0.68f + 0.22f * (float)Math.Sin(_underwaterPhase + channel * 0.5);
        return Lerp(sample, _underwaterLow[channel] * motion, 0.48f + amount * 0.52f);
    }

    private float Whisper(float sample, int channel, float amount)
    {
        if (amount <= 0.001f) return sample;
        var level = Math.Abs(sample);
        var coefficient = level > _whisperEnvelope[channel] ? 0.06f : 0.004f;
        _whisperEnvelope[channel] += coefficient * (level - _whisperEnvelope[channel]);
        _noiseState = unchecked(_noiseState * 1664525u + 1013904223u);
        var noise = (((_noiseState >> 8) & 0xFFFFu) / 32767.5f) - 1.0f;
        var breath = noise * MathF.Sqrt(Math.Max(0, _whisperEnvelope[channel])) * (.12f + _whisperBreath / 180f) * amount;
        var consonants = sample - _whisperPrevious[channel];
        _whisperPrevious[channel] = sample;
        var whispered = breath * 0.55f + consonants * (1.1f + amount * .55f);
        return Lerp(sample, Math.Clamp(whispered, -1, 1), amount);
    }

    private float Nasal(float sample, int channel, float amount)
    {
        if (amount <= 0.001f) return sample;
        var frequency = 650.0f + _nasalResonance * 9.0f;
        var f = 2.0f * MathF.Sin(MathF.PI * frequency / SampleRate);
        _nasalLow[channel] += f * _nasalBand[channel];
        var high = sample - _nasalLow[channel] - (0.20f + amount * 0.10f) * _nasalBand[channel];
        _nasalBand[channel] += f * high;
        var resonant = MathF.Tanh((_nasalBand[channel] * 2.6f + sample * 0.22f) * (1.0f + amount));
        return Lerp(sample, resonant * 0.82f, 0.38f + amount * 0.58f);
    }

    private float Hollow(float sample, int channel, float amount)
    {
        var buffer = _hollowBuffer[channel];
        var index = _hollowIndex[channel];
        var delay = 42 + (int)(amount * 150);
        var read = (index - delay + buffer.Length) % buffer.Length;
        var delayed = buffer[read];
        buffer[index] = sample;
        _hollowIndex[channel] = (index + 1) % buffer.Length;
        if (amount <= 0.001f) return sample;
        var comb = sample - delayed * (0.52f + amount * 0.36f);
        return Lerp(sample, comb * 0.84f, 0.42f + amount * 0.50f);
    }

    private static float Overdrive(float sample, float amount)
    {
        if (amount <= 0.001f) return sample;
        var drive = 1.8f + amount * 7.0f;
        var biased = sample + 0.08f * amount;
        var shaped = MathF.Tanh(biased * drive) / MathF.Tanh(drive) - 0.045f * amount;
        var compensated = shaped / (1.0f + (drive - 1.0f) * .55f);
        return Lerp(sample, compensated, amount);
    }

    private static float Fuzz(float sample, float amount)
    {
        if (amount <= 0.001f) return sample;
        var gain = 4.0f + amount * 24.0f;
        var threshold = 0.62f - amount * 0.40f;
        var driven = sample * gain;
        var clipped = Math.Clamp(driven, -threshold, threshold) / Math.Max(0.01f, threshold);
        var octaveEdge = MathF.Abs(clipped) * 2.0f - 1.0f;
        var fuzz = clipped * (0.82f - amount * 0.18f) + octaveEdge * amount * 0.18f;
        return Lerp(sample, fuzz * 0.72f, 0.38f + amount * 0.60f);
    }

    private float Octaver(float sample, int channel, float amount)
    {
        if (_octaverPrevious[channel] <= 0 && sample > 0)
            _octaverPolarity[channel] = -_octaverPolarity[channel];
        _octaverPrevious[channel] = sample;
        if (amount <= 0.001f) return sample;
        var sub = sample * _octaverPolarity[channel];
        var body = MathF.Tanh((sample * 0.52f + sub * 1.25f) * 1.35f) * 0.86f;
        return Lerp(sample, body, 0.35f + amount * 0.60f);
    }

    private float Harmonizer(float sample, int channel, float amount)
    {
        var buffer = _harmonizerBuffer[channel];
        var write = _harmonizerIndex[channel];
        buffer[write] = sample;
        if (amount <= 0.001f)
        {
            _harmonizerIndex[channel] = (write + 1) % buffer.Length;
            return sample;
        }

        var ratio = MathF.Pow(2.0f, _harmonizerInterval / 12.0f);
        if (channel == 0)
        {
            _harmonizerPhase += (1.0 - ratio) / 1600.0;
            while (_harmonizerPhase < 0) _harmonizerPhase += 1;
            while (_harmonizerPhase >= 1) _harmonizerPhase -= 1;
        }
        float shifted = 0, weightSum = 0;
        for (var tap = 0; tap < 4; tap++)
        {
            var phase = (float)((_harmonizerPhase + tap * .25) % 1.0);
            var weight = .5f - .5f * MathF.Cos(phase * MathF.PI * 2);
            shifted += ReadTap(buffer, write, 180 + phase * 1600) * weight;
            weightSum += weight;
        }
        if (weightSum > .001f) shifted /= weightSum;
        _harmonizerIndex[channel] = (write + 1) % buffer.Length;
        var harmony = sample * 0.68f + shifted * (0.22f + amount * 0.18f + _harmonizerVoices * .08f);
        return Math.Clamp(harmony, -1, 1);
    }

    private float Ensemble(float sample, int channel, float amount)
    {
        var buffer = _ensembleBuffer[channel];
        var write = _ensembleIndex[channel];
        buffer[write] = sample;
        if (channel == 0) Advance(ref _ensemblePhase, Math.Max(.1, _ensembleRate / 10));
        var a = ReadTap(buffer, write, 420 + 260 * (1 + Math.Sin(_ensemblePhase + channel)));
        var b = ReadTap(buffer, write, 980 + 380 * (1 + Math.Sin(_ensemblePhase * 0.67 + 2.1)));
        var c = ReadTap(buffer, write, 1580 + 520 * (1 + Math.Sin(_ensemblePhase * 1.31 + 4.0)));
        _ensembleIndex[channel] = (write + 1) % buffer.Length;
        if (amount <= 0.001f) return sample;
        var layers = (a + b + c) / 3.0f;
        return Math.Clamp(sample * (1 - amount * .58f) + layers * (.25f + amount * .72f), -1, 1);
    }

    private float Space(float sample, int channel, float amount)
    {
        var buffer = _spaceBuffer[channel];
        var write = _spaceIndex[channel];
        var delayed = ReadTap(buffer, write, 3100 + amount * 1600);
        buffer[write] = Math.Clamp(sample + delayed * (0.12f + _spaceTail / 180f), -1, 1);
        _spaceIndex[channel] = (write + 1) % buffer.Length;
        if (channel == 0) Advance(ref _spacePhase, 18 + amount * 34);
        if (amount <= 0.001f) return sample;
        var carrier = (float)Math.Sin(_spacePhase + channel * .6) * .72f + (float)Math.Sin(_spacePhase * 1.97 + 1.2) * .28f;
        var distant = MathF.Tanh(delayed * carrier * 2.2f);
        return Lerp(sample, distant * .88f, amount);
    }

    private float Cave(float sample, int channel, float amount)
    {
        var buffer = _caveBuffer[channel];
        var write = _caveIndex[channel];
        var tap1 = ReadTap(buffer, write, 3200);
        var tap2 = ReadTap(buffer, write, 6900);
        var tap3 = ReadTap(buffer, write, 11_300);
        var wet = tap1 * 0.52f + tap2 * 0.31f + tap3 * 0.22f;
        buffer[write] = Math.Clamp(sample + wet * (0.15f + _caveTail / 160f), -1, 1);
        _caveIndex[channel] = (write + 1) % buffer.Length;
        if (amount <= 0.001f) return sample;
        return Math.Clamp(sample * (1 - amount * .42f) + wet * (.32f + amount * .68f), -1, 1);
    }

    private float Reverse(float sample, int channel, float amount)
    {
        if (channel == 0 && _reversePhraseModeApplied != _reversePhraseMode)
        {
            ResetReversePhrase();
            _reversePhraseModeApplied = _reversePhraseMode;
        }
        if (_reversePhraseModeApplied) return ReversePhrase(sample, channel, amount);

        var length = Math.Clamp((int)(_reverseFragment * SampleRate / 1000), 480, ReverseFrames);
        var index = _reverseIndex[channel];
        if (index >= length)
        {
            index = 0;
            (_reverseRead[channel], _reverseWrite[channel]) = (_reverseWrite[channel], _reverseRead[channel]);
        }
        _reverseWrite[channel][index] = sample;
        var reversed = _reverseRead[channel][length - 1 - index];
        index++;
        if (index >= length)
        {
            index = 0;
            (_reverseRead[channel], _reverseWrite[channel]) = (_reverseWrite[channel], _reverseRead[channel]);
        }
        _reverseIndex[channel] = index;
        return amount <= 0.001f ? sample : Lerp(sample, reversed, amount);
    }

    private float ReversePhrase(float sample, int channel, float amount)
    {
        var phraseBuffer = _reversePhraseBuffer;
        if (phraseBuffer is null) return sample;
        if (amount <= .001f)
        {
            if (channel == 0) ResetReversePhrase();
            return sample;
        }

        if (channel == 0) _reversePhraseFramePeak = Math.Abs(sample);
        else _reversePhraseFramePeak = Math.Max(_reversePhraseFramePeak, Math.Abs(sample));

        if (_reversePhrasePlaying)
        {
            var reversed = phraseBuffer[channel][_reversePhrasePlaybackIndex];
            if (channel == Channels - 1)
            {
                _reversePhrasePlaybackIndex--;
                if (_reversePhrasePlaybackIndex < 0) ResetReversePhrase();
            }
            return Lerp(sample, reversed, amount);
        }

        if (!_reversePhraseCapturing && Math.Abs(sample) >= ReversePhraseStartThreshold)
        {
            _reversePhraseCapturing = true;
            _reversePhraseWrite = 0;
            _reversePhraseLastVoice = 0;
            _reversePhraseSilenceFrames = 0;
            phraseBuffer[0][0] = 0;
            phraseBuffer[1][0] = 0;
        }

        if (_reversePhraseCapturing)
        {
            phraseBuffer[channel][_reversePhraseWrite] = sample;
            if (channel == Channels - 1)
            {
                if (_reversePhraseFramePeak >= ReversePhraseContinueThreshold)
                {
                    _reversePhraseLastVoice = _reversePhraseWrite;
                    _reversePhraseSilenceFrames = 0;
                }
                else
                {
                    _reversePhraseSilenceFrames++;
                }

                _reversePhraseFinishAfterFrame = _reversePhraseSilenceFrames >= ReversePhraseReleaseFrames
                    || _reversePhraseWrite >= ReversePhraseFrames - 1;
                if (_reversePhraseFinishAfterFrame)
                {
                    if (_reversePhraseLastVoice + 1 >= ReversePhraseMinimumFrames)
                    {
                        _reversePhrasePlaybackIndex = _reversePhraseLastVoice;
                        _reversePhrasePlaying = true;
                        _reversePhraseCapturing = false;
                    }
                    else
                    {
                        ResetReversePhrase();
                    }
                }
                else
                {
                    _reversePhraseWrite++;
                }
            }
        }

        // Phrase mode intentionally holds the live microphone. At 100% the user
        // hears only the completed reversed phrase; lower amounts retain dry sound.
        return Lerp(sample, 0, amount);
    }

    private void ResetReversePhrase()
    {
        _reversePhraseCapturing = false;
        _reversePhrasePlaying = false;
        _reversePhraseFinishAfterFrame = false;
        _reversePhraseWrite = 0;
        _reversePhraseLastVoice = 0;
        _reversePhraseSilenceFrames = 0;
        _reversePhrasePlaybackIndex = 0;
        _reversePhraseFramePeak = 0;
    }

    private float Granular(float sample, int channel, float amount)
    {
        var buffer = _granularBuffer[channel];
        var write = _granularWrite[channel];
        buffer[write] = sample;
        var grainLength = Math.Clamp((int)(_granularFragment * SampleRate / 1000), 80, 1800);
        var position = _granularPosition[channel];
        if (position == 0) _granularStart[channel] = (write - 900 - (int)(amount * 850) + buffer.Length) % buffer.Length;
        var grain = buffer[(_granularStart[channel] + position) % buffer.Length];
        position = (position + 1) % grainLength;
        _granularPosition[channel] = position;
        _granularWrite[channel] = (write + 1) % buffer.Length;
        if (amount <= 0.001f) return sample;
        var window = MathF.Sin(MathF.PI * position / Math.Max(1, grainLength));
        var textured = grain * (.35f + .85f * window);
        return Lerp(sample, textured, amount);
    }

    private float Synth(float sample, int channel, float amount)
    {
        var level = Math.Abs(sample);
        var envelopeCoefficient = level > _synthEnvelope[channel] ? 0.08f : 0.003f;
        _synthEnvelope[channel] += envelopeCoefficient * (level - _synthEnvelope[channel]);
        _synthFramesSinceCrossing[channel]++;
        if (_synthPrevious[channel] <= 0 && sample > 0 && _synthFramesSinceCrossing[channel] is >= 48 and <= 1200)
        {
            _synthPeriod[channel] = _synthFramesSinceCrossing[channel];
            _synthFramesSinceCrossing[channel] = 0;
        }
        _synthPrevious[channel] = sample;
        _synthPhase[channel] += 1.0 / Math.Max(48, _synthPeriod[channel]);
        if (_synthPhase[channel] >= 1) _synthPhase[channel] -= 1;
        if (amount <= 0.001f) return sample;
        var p = (float)_synthPhase[channel];
        var square = p < 0.5f ? 1.0f : -1.0f;
        var triangle = 1.0f - 4.0f * MathF.Abs(p - 0.5f);
        var metal = _synthMetal / 100f;
        var carrier = square * (0.20f + metal * 0.45f) + triangle * (0.65f - metal * .25f);
        var synth = carrier * MathF.Sqrt(Math.Max(0, _synthEnvelope[channel])) * 1.5f;
        return Lerp(sample, Math.Clamp(synth, -1, 1), 0.42f + amount * 0.58f);
    }

    private float Resonator(float sample, int channel, float amount)
    {
        var buffer = _resonatorBuffer[channel];
        var write = _resonatorIndex[channel];
        var delay = 110 + (int)(amount * 330);
        var resonated = ReadTap(buffer, write, delay);
        buffer[write] = Math.Clamp(sample + resonated * (0.35f + _resonatorResonance / 170f), -1, 1);
        _resonatorIndex[channel] = (write + 1) % buffer.Length;
        if (amount <= 0.001f) return sample;
        return Lerp(sample, MathF.Tanh((sample * 0.36f + resonated) * 1.25f) * 0.84f, 0.38f + amount * 0.56f);
    }

    private static float[][] CreateBuffers(int length) =>
        new[] { new float[length], new float[length] };

    private static float ReadTap(float[] buffer, int writeIndex, double delay)
    {
        var read = writeIndex - Math.Clamp(delay, 1, buffer.Length - 2);
        while (read < 0) read += buffer.Length;
        var i0 = (int)read;
        var i1 = (i0 + 1) % buffer.Length;
        var fraction = (float)(read - i0);
        return buffer[i0] * (1 - fraction) + buffer[i1] * fraction;
    }

    private static void Advance(ref double phase, double frequency)
    {
        phase += 2 * Math.PI * frequency / SampleRate;
        if (phase >= Math.PI * 2) phase -= Math.PI * 2;
    }

    private static float Lerp(float a, float b, float amount) =>
        a + (b - a) * Math.Clamp(amount, 0, 1);

    private static float Parameter(EffectSettings settings, VoiceEffectKind effect, string id, float fallback) =>
        settings.EffectParameters.TryGetValue(VoiceEffectCatalog.ParameterKey(effect.ToString(), id), out var value) ? value : fallback;
}
