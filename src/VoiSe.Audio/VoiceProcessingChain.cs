namespace VoiSe.Audio;

// Keeps the clean microphone path lightweight while preserving the original
// per-voice input gain and limiter, before mixing with SoundBoard/Media Bridge.
internal sealed class VoiceProcessingChain
{
    private const int TransitionSamples = 960; // 10 ms of interleaved stereo at 48 kHz.
    private const int TransitionBufferSamples = 16_384;
    private SimpleVoiceProcessor? _processor;
    private SimpleVoiceProcessor? _previousProcessor;
    private readonly float[] _transitionBuffer = new float[TransitionBufferSamples];
    private VoiceEffectKind[] _effectOrder = Array.Empty<VoiceEffectKind>();
    private float _inputGain, _ceiling;
    private float _previousInputGain, _previousCeiling;
    private int _transitionRemaining;
    private bool _initialized;
    public bool IsFastPath => _processor is null;
    public VoiceProcessingChain(EffectSettings settings) => Update(settings);
    public void Update(EffectSettings settings)
    {
        var nextOrder = settings.EffectOrder?.ToArray() ?? Array.Empty<VoiceEffectKind>();
        var orderChanged = !_effectOrder.SequenceEqual(nextOrder);
        var oldProcessor = _processor;
        var oldInputGain = _inputGain;
        var oldCeiling = _ceiling;

        _inputGain = Decibels.DbToLinear(settings.InputGainDb);
        _ceiling = settings.LimiterEnabled ? Decibels.DbToLinear(settings.LimiterCeilingDb) : 1f;
        if (orderChanged)
        {
            _processor = nextOrder.Length == 0 ? null : new SimpleVoiceProcessor(settings);
            if (_initialized)
            {
                _previousProcessor = oldProcessor;
                _previousInputGain = oldInputGain;
                _previousCeiling = oldCeiling;
                _transitionRemaining = TransitionSamples;
            }
        }
        else if (_processor is not null)
        {
            _processor.UpdateSettings(settings);
        }

        _effectOrder = nextOrder;
        _initialized = true;
    }
    public void Process(Span<float> samples)
    {
        if (_transitionRemaining > 0 && samples.Length <= _transitionBuffer.Length)
        {
            var previous = _transitionBuffer.AsSpan(0, samples.Length);
            samples.CopyTo(previous);
            ProcessCurrent(samples);
            if (_previousProcessor is not null) _previousProcessor.ProcessInPlace(previous);
            else ApplyCleanPath(previous, _previousInputGain, _previousCeiling);

            var completed = TransitionSamples - _transitionRemaining;
            for (var index = 0; index < samples.Length; index++)
            {
                var blend = Math.Clamp((completed + index + 1) / (float)TransitionSamples, 0, 1);
                samples[index] = previous[index] + (samples[index] - previous[index]) * blend;
            }
            _transitionRemaining = Math.Max(0, _transitionRemaining - samples.Length);
            if (_transitionRemaining == 0) _previousProcessor = null;
            return;
        }

        _transitionRemaining = 0;
        _previousProcessor = null;
        ProcessCurrent(samples);
    }

    private void ProcessCurrent(Span<float> samples)
    {
        if (_processor is not null) _processor.ProcessInPlace(samples);
        else ApplyCleanPath(samples, _inputGain, _ceiling);
    }

    private static void ApplyCleanPath(Span<float> samples, float inputGain, float ceiling)
    {
        for (var i = 0; i < samples.Length; i++) samples[i] = Math.Clamp(samples[i] * inputGain, -ceiling, ceiling);
    }
}
