using NAudio.Wave;
using System.Text.Json;
using VoiSe.App;
using VoiSe.Audio;
using VoiSe.Core;

internal static class CompletionRegressionTests
{
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    private static bool Throws<T>(Action action) where T : Exception { try { action(); return false; } catch (T) { return true; } }
    public static void Run(Action<string, Action> test, string root)
    {
        var directory = Path.Combine(root, "completion"); Directory.CreateDirectory(directory);
        test("device notifications ignore volume traffic and stop after disposal", () =>
        {
            var events = new List<bool>(); using var watcher = new AudioDeviceWatcher(events.Add, subscribe: false);
            watcher.OnDeviceAdded("mic"); watcher.OnDeviceStateChanged("mic", NAudio.CoreAudioApi.DeviceState.Unplugged);
            watcher.OnDefaultDeviceChanged(NAudio.CoreAudioApi.DataFlow.Render, NAudio.CoreAudioApi.Role.Communications, "out");
            watcher.OnDefaultDeviceChanged(NAudio.CoreAudioApi.DataFlow.Render, NAudio.CoreAudioApi.Role.Multimedia, "out");
            watcher.OnPropertyValueChanged("out", default); watcher.Dispose(); watcher.OnDeviceRemoved("mic");
            Check(events.SequenceEqual(new[] { false, false, true }), "Unbounded or late device notification");
        });
        test("sleep resume only permits the exact previous route", () =>
        {
            var mic = new AudioDeviceInfo("mic", "Same name", "Capture", "Active");
            var cable = new AudioDeviceInfo("cable", "CABLE Input", "Render", "Active");
            var selection = new AudioDeviceSelection(mic, cable, null);
            var resume = AudioResumePlan.Capture(selection, running: true)!;
            Check(resume.Matches(selection) && !resume.Matches(selection with { Input = mic with { Id = "other" } }), "Resume switched microphone");
            Check(!resume.Matches(selection with { Input = null }) && AudioResumePlan.Capture(selection, running: false) is null, "Resume started a stopped session");
        });
        test("rack state restores defensive snapshots including bypass", () =>
        {
            var state = new VoiceChainState();
            state.Restore(new VoicePreset { SchemaVersion = 3, EffectOrder = new() { "Robot", "Pitch" },
                Sliders = new() { ["Robot"] = 40, ["Pitch"] = 10 }, BypassedEffects = new() { "Robot" }, ChainBypassed = true });
            var captured = state.Capture("Voice"); captured.EffectOrder.Clear(); captured.Sliders["Pitch"] = 80;
            Check(state.Order.SequenceEqual(new[] { "Robot", "Pitch" }) && state.Values["Pitch"] == 10 && state.Bypassed, "Rack snapshot alias");
            state.Restore(new VoicePreset { EffectOrder = new() { "Robot", "Pitch" }, Sliders = new() { ["Robot"] = 10000, ["Pitch"] = -10000 } });
            var experimental = state.Capture("Experimental");
            Check(experimental.Sliders["Robot"] == 10000 && experimental.Sliders["Pitch"] == -10000, "Experimental values were normalized out of the preset");
        });
        test("effect catalog has stable unique IDs and every DSP kind", () =>
        {
            Check(VoiceEffectCatalog.All.Count == Enum.GetValues<VoiceEffectKind>().Length, "Missing effect");
            Check(VoiceEffectCatalog.All.Count == 66 && VoiceEffectCatalog.Available.Count == 48 && VoiceEffectCatalog.Extended.Count == 23, "Unexpected effect catalog size");
            Check(VoiceEffectCatalog.All.Select(effect => effect.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() == VoiceEffectCatalog.All.Count, "Duplicate ID");
            Check(VoiceEffectCatalog.Ids.Distinct(StringComparer.OrdinalIgnoreCase).Count() == VoiceEffectCatalog.Available.Count, "Duplicate available ID");
            var retired = new[] { "Radio", "Chipmunk", "Giant", "Ghost", "GenderMale", "GenderFemale", "Chopper", "BadConnection", "Cassette",
                "Phaser", "Ensemble", "Granular", "SpectralFreeze", "Mutation", "Space", "Possessed", "BrokenRadio", "Overdrive" };
            Check(retired.All(id => !VoiceEffectCatalog.Ids.Contains(id, StringComparer.OrdinalIgnoreCase)), "Retired effect is still advertised");
            Check(retired.All(id => VoiceEffectCatalog.TryGet(id, out _)), "Retired effect can no longer migrate old presets");
            Check(VoiceEffectCatalog.Get("Pitch").Minimum == -100 && VoiceEffectCatalog.Get("Compressor").Maximum == 200, "Range changed");
            Check((int)VoiceEffectKind.Vocoder == 33 && (int)VoiceEffectKind.Telephone == 34, "Existing effect IDs changed");
            Check(VoiceEffectCatalog.All.All(effect => effect.DefaultValue == 0), "New effects must start at zero");
            Check(VoiceEffectCatalog.All.SelectMany(effect => effect.Parameters.Select(parameter => VoiceEffectCatalog.ParameterKey(effect.Id, parameter.Id))).Distinct(StringComparer.OrdinalIgnoreCase).Count()
                == VoiceEffectCatalog.All.Sum(effect => effect.Parameters.Count), "Duplicate effect parameter ID");
            var bipolar = VoiceEffectCatalog.All.Where(effect => effect.IsBipolar).Select(effect => effect.Kind).ToArray();
            Check(bipolar.SequenceEqual(new[] { VoiceEffectKind.VoiceGain, VoiceEffectKind.Pitch, VoiceEffectKind.Formant, VoiceEffectKind.Bass, VoiceEffectKind.Treble }),
                "Bipolar and zero-based slider ranges were mixed");
        });
        test("extended voice effects are finite audible distinct and persist in settings", () =>
        {
            var input = new float[96_000];
            for (var frame = 0; frame < input.Length / 2; frame++)
            {
                var time = frame / 48_000.0;
                var envelope = 0.35 + 0.25 * Math.Sin(2 * Math.PI * 3.1 * time);
                var sample = (float)(envelope * (0.58 * Math.Sin(2 * Math.PI * 173 * time) + 0.31 * Math.Sin(2 * Math.PI * 431 * time)));
                input[frame * 2] = sample;
                input[frame * 2 + 1] = sample * 0.93f;
            }

            var fingerprints = new HashSet<string>();
            foreach (var descriptor in VoiceEffectCatalog.Extended)
            {
                var settings = new EffectSettings
                {
                    EffectOrder = new[] { descriptor.Kind },
                    ExtendedEffectAmounts = new() { [descriptor.Kind] = 0.65f },
                    LimiterEnabled = true
                };
                var output = input.ToArray();
                new SimpleVoiceProcessor(settings).ProcessInPlace(output);
                Check(output.All(float.IsFinite), descriptor.Id + " produced a non-finite sample");
                Check(output.All(sample => Math.Abs(sample) <= 1.001f), descriptor.Id + " exceeded the limiter");
                Check(output.Zip(input, (actual, original) => Math.Abs(actual - original)).Sum() > 0.05, descriptor.Id + " is inaudible");
                var fingerprint = string.Join(',', Enumerable.Range(0, 48).Select(i => Math.Round(output[60_000 + i * 71], 4)));
                Check(fingerprints.Add(fingerprint), descriptor.Id + " duplicates another effect");

                var json = JsonSerializer.Serialize(settings);
                var restored = JsonSerializer.Deserialize<EffectSettings>(json)!;
                Check(restored.EffectOrder.SequenceEqual(settings.EffectOrder) && Math.Abs(restored.ExtendedEffectAmounts[descriptor.Kind] - 0.65f) < 0.0001f,
                    descriptor.Id + " did not survive a settings roundtrip");
            }
        });
        test("effect card parameters persist and alter realtime processing", () =>
        {
            var noteKey = VoiceEffectCatalog.ParameterKey("AutoTune", "Note");
            var speedKey = VoiceEffectCatalog.ParameterKey("AutoTune", "Speed");
            var preset = new VoicePreset { SchemaVersion = 3, EffectOrder = new() { "AutoTune" }, Sliders = new() { ["AutoTune"] = 80, [noteKey] = 7, [speedKey] = 90 } };
            var copy = VoicePresetSnapshot.Copy(preset);
            Check(copy.Sliders[noteKey] == 7 && copy.Sliders[speedKey] == 90, "Advanced effect parameters were lost");

            float[] Render(float note)
            {
                var settings = new EffectSettings
                {
                    EffectOrder = new[] { VoiceEffectKind.AutoTune },
                    ExtendedEffectAmounts = new() { [VoiceEffectKind.AutoTune] = .8f },
                    EffectParameters = new() { [noteKey] = note, [speedKey] = 90 }
                };
                var samples = Enumerable.Range(0, 12_000).Select(index => .35f * (float)Math.Sin(index * 2 * Math.PI * 185 / 48_000)).ToArray();
                new SimpleVoiceProcessor(settings).ProcessInPlace(samples);
                return samples;
            }
            var c = Render(0); var g = Render(7);
            Check(c.Zip(g, (left, right) => Math.Abs(left - right)).Sum() > 1, "Note selection does not affect Auto-Tune");
        });
        test("retired effects disappear from modern presets while compatible IDs remain readable", () =>
        {
            var preset = new VoicePreset { SchemaVersion = 3, EffectOrder = new() { "Radio", "Pitch", "Cassette", "Robot" },
                Sliders = new() { ["Radio"] = 80, ["Pitch"] = 4, ["Cassette"] = 90, ["Robot"] = 30 } };
            var copy = VoicePresetSnapshot.Copy(preset);
            Check(copy.EffectOrder.SequenceEqual(new[] { "Pitch", "Robot" }), "Retired effects survived preset migration");
        });
        test("environment size zero is transparent and low noise effects stay controlled", () =>
        {
            var input = Enumerable.Range(0, 48_000).Select(index => .22f * (float)Math.Sin(index * 2 * Math.PI * 211 / 48_000)).ToArray();
            var environment = new EffectSettings
            {
                EffectOrder = new[] { VoiceEffectKind.Environment },
                ExtendedEffectAmounts = new() { [VoiceEffectKind.Environment] = 1 },
                EffectParameters = new() { [VoiceEffectCatalog.ParameterKey("Environment", "Size")] = 0 }
            };
            var clean = input.ToArray(); new SimpleVoiceProcessor(environment).ProcessInPlace(clean);
            Check(clean.SequenceEqual(input), "Environment size zero changed or muted the microphone");

            double DeltaRms(VoiceEffectKind kind)
            {
                var settings = new EffectSettings { EffectOrder = new[] { kind } };
                if (kind == VoiceEffectKind.BrokenRadio) settings.BrokenRadioAmount = .01f;
                else settings.ExtendedEffectAmounts[kind] = .01f;
                var output = input.ToArray(); new SimpleVoiceProcessor(settings).ProcessInPlace(output);
                return Math.Sqrt(output.Zip(input, (actual, original) => Math.Pow(actual - original, 2)).Average());
            }
            Check(DeltaRms(VoiceEffectKind.BrokenRadio) < .01, "Broken Radio is still excessive at 1%");
            Check(DeltaRms(VoiceEffectKind.Whisper) < .01, "Whisper is still excessive at 1%");
        });
        test("reworked subtle effects and reverse fragments produce a deliberate transformation", () =>
        {
            var input = new float[72_000];
            for (var index = 0; index < input.Length; index++)
            {
                var time = index / 48_000.0;
                input[index] = (float)((.25 + .12 * Math.Sin(time * Math.PI * 5)) *
                    (.65 * Math.Sin(time * Math.PI * 2 * 173) + .28 * Math.Sin(time * Math.PI * 2 * 617)));
            }
            foreach (var kind in new[] { VoiceEffectKind.Formant })
            {
                var settings = new EffectSettings { EffectOrder = new[] { kind } };
                if (kind == VoiceEffectKind.Formant) settings.FormantShiftSemitones = 9;
                var output = input.ToArray(); new SimpleVoiceProcessor(settings).ProcessInPlace(output);
                var difference = output.Zip(input, (actual, original) => Math.Abs(actual - original)).Average();
                Check(difference > .01, kind + " is still effectively inaudible");
            }

            float[] Reverse(float fragment)
            {
                var settings = new EffectSettings { EffectOrder = new[] { VoiceEffectKind.Reverse },
                    ExtendedEffectAmounts = new() { [VoiceEffectKind.Reverse] = 1 },
                    EffectParameters = new() { [VoiceEffectCatalog.ParameterKey("Reverse", "Fragment")] = fragment } };
                var output = input.ToArray(); new SimpleVoiceProcessor(settings).ProcessInPlace(output); return output;
            }
            var shortFragments = Reverse(20); var longFragments = Reverse(220);
            Check(shortFragments.Zip(longFragments, (left, right) => Math.Abs(left - right)).Average() > .01, "Reverse fragment control has no audible effect");

            var mutableSettings = new EffectSettings { EffectOrder = new[] { VoiceEffectKind.Reverse },
                ExtendedEffectAmounts = new() { [VoiceEffectKind.Reverse] = 1 },
                EffectParameters = new() { [VoiceEffectCatalog.ParameterKey("Reverse", "Fragment")] = 250 } };
            var mutable = new SimpleVoiceProcessor(mutableSettings); var block = input[..24_000]; mutable.ProcessInPlace(block);
            mutableSettings.EffectParameters[VoiceEffectCatalog.ParameterKey("Reverse", "Fragment")] = 10;
            mutable.UpdateSettings(mutableSettings); mutable.ProcessInPlace(block);
            Check(block.All(float.IsFinite), "Changing Reverse fragment while live corrupted the stream");

        });
        test("reverse phrase mode waits for silence and then plays the complete phrase backwards", () =>
        {
            const int frames = 72_000;
            const int voiceStart = 4_800;
            const int voiceEnd = 14_400;
            const int releaseFrames = 48_000 * 550 / 1000;
            var input = new float[frames * 2];
            for (var frame = voiceStart; frame < voiceEnd; frame++)
            {
                var value = .08f + .2f * (frame - voiceStart) / (voiceEnd - voiceStart);
                input[frame * 2] = value;
                input[frame * 2 + 1] = -value;
            }
            var phraseKey = VoiceEffectCatalog.ParameterKey("Reverse", "PhraseMode");
            var fragment = VoiceEffectCatalog.Get("Reverse").Parameters.Single(parameter => parameter.Id == "Fragment");
            var phrase = VoiceEffectCatalog.Get("Reverse").Parameters.Single(parameter => parameter.Id == "PhraseMode");
            Check(fragment.Maximum == 500 && phrase.Control == VoiceEffectParameterControl.Toggle, "Reverse controls do not expose the requested modes");
            var settings = new EffectSettings { EffectOrder = new[] { VoiceEffectKind.Reverse },
                ExtendedEffectAmounts = new() { [VoiceEffectKind.Reverse] = 1 },
                EffectParameters = new() { [phraseKey] = 1 } };
            var output = input.ToArray(); new SimpleVoiceProcessor(settings).ProcessInPlace(output);
            Check(output.Take((voiceEnd + releaseFrames) * 2).All(value => value == 0), "Phrase mode leaked live microphone audio");
            var playbackFrame = voiceEnd + releaseFrames;
            Check(Math.Abs(output[playbackFrame * 2] - input[(voiceEnd - 1) * 2]) < .000001f, "Phrase did not start from its end");
            Check(Math.Abs(output[(playbackFrame + 1) * 2] - input[(voiceEnd - 2) * 2]) < .000001f, "Phrase playback is not reversed");
            Check(Math.Abs(output[playbackFrame * 2 + 1] - input[(voiceEnd - 1) * 2 + 1]) < .000001f, "Phrase channels lost synchronization");

            var realtime = new SimpleVoiceProcessor(settings); var block = new float[960];
            Array.Fill(block, .08f); for (var index = 0; index < 25; index++) realtime.ProcessInPlace(block);
            var allocated = GC.GetAllocatedBytesForCurrentThread();
            for (var index = 0; index < 100; index++) realtime.ProcessInPlace(block);
            Check(GC.GetAllocatedBytesForCurrentThread() == allocated, "Phrase detection allocates on the realtime audio path");
        });
        test("every catalog effect changes the control signal safely", () =>
        {
            // Long enough to exercise the 250 ms legacy echo delay as well as immediate effects.
            var input = new float[60_000];
            for (var frame = 0; frame < input.Length / 2; frame++)
            {
                var time = frame / 48_000.0;
                var envelope = frame % 2400 < 360 ? 0.018 : 0.28 + 0.20 * Math.Sin(2 * Math.PI * 2.7 * time);
                var sample = (float)(envelope * (0.67 * Math.Sin(2 * Math.PI * 181 * time) + 0.27 * Math.Sin(2 * Math.PI * 607 * time)));
                input[frame * 2] = sample;
                input[frame * 2 + 1] = sample * 0.91f;
            }

            foreach (var descriptor in VoiceEffectCatalog.All)
            {
                const float strength = 0.55f;
                var settings = new EffectSettings { EffectOrder = new[] { descriptor.Kind }, LimiterEnabled = true };
                switch (descriptor.Kind)
                {
                    case VoiceEffectKind.VoiceGain: settings.VoiceGainDb = 4; break;
                    case VoiceEffectKind.Gate: settings.GateEnabled = true; settings.GateThresholdDb = -32; break;
                    case VoiceEffectKind.Compressor: settings.CompressorEnabled = true; settings.CompressorThresholdDb = -18; break;
                    case VoiceEffectKind.Pitch: settings.PitchSemitones = strength * 12; break;
                    case VoiceEffectKind.Formant: settings.FormantShiftSemitones = strength * 12; break;
                    case VoiceEffectKind.Bass: settings.BassAmount = strength; break;
                    case VoiceEffectKind.Treble: settings.TrebleAmount = strength; break;
                    default:
                        if (descriptor.Kind >= VoiceEffectKind.Telephone) settings.ExtendedEffectAmounts[descriptor.Kind] = strength;
                        else typeof(EffectSettings).GetProperty(descriptor.Id + "Amount")!.SetValue(settings, strength);
                        break;
                }

                var output = input.ToArray();
                new SimpleVoiceProcessor(settings).ProcessInPlace(output);
                Check(output.All(float.IsFinite), descriptor.Id + " produced invalid samples");
                Check(output.All(sample => Math.Abs(sample) <= 1.001f), descriptor.Id + " escaped the limiter");
                Check(output.Zip(input, (actual, original) => Math.Abs(actual - original)).Sum() > 0.01, descriptor.Id + " did not change the signal");
            }
        });
        test("experimental effect values remain finite outside the slider range", () =>
        {
            foreach (var amount in new[] { -4.0f, 4.0f })
            {
                var settings = new EffectSettings
                {
                    EffectOrder = new[] { VoiceEffectKind.Granular, VoiceEffectKind.Space, VoiceEffectKind.Fuzz },
                    ExtendedEffectAmounts = new()
                    {
                        [VoiceEffectKind.Granular] = amount,
                        [VoiceEffectKind.Space] = amount,
                        [VoiceEffectKind.Fuzz] = amount
                    }
                };
                var samples = Enumerable.Range(0, 12_000).Select(index => 0.4f * (float)Math.Sin(index * 0.07)).ToArray();
                new SimpleVoiceProcessor(settings).ProcessInPlace(samples);
                Check(samples.All(float.IsFinite) && samples.All(sample => Math.Abs(sample) <= 1.001f), "Experimental range escaped DSP safety");
            }
        });
        test("extended voice effect chain allocates nothing per audio block", () =>
        {
            var amounts = VoiceEffectCatalog.Extended.ToDictionary(effect => effect.Kind, _ => 0.5f);
            var settings = new EffectSettings { EffectOrder = VoiceEffectCatalog.Extended.Select(effect => effect.Kind).ToArray(), ExtendedEffectAmounts = amounts };
            var processor = new SimpleVoiceProcessor(settings);
            var block = new float[960];
            for (var i = 0; i < 25; i++) processor.ProcessInPlace(block);
            var allocated = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 100; i++) processor.ProcessInPlace(block);
            Check(GC.GetAllocatedBytesForCurrentThread() == allocated, "Extended DSP allocates every audio block");
        });
        test("legacy presets migrate values and preserve their original activation rules", () =>
        {
            var preset = new VoicePreset { SchemaVersion = 1, Sliders = new() { ["Pitch"] = 25, ["Gate"] = -100, ["Compressor"] = -50, ["Robot"] = 0 } };
            var snapshot = VoicePresetSnapshot.Copy(preset);
            Check(snapshot.EffectOrder.SequenceEqual(new[] { "Compressor", "Pitch" }) && snapshot.Sliders["Compressor"] == 50, "Legacy conversion");
            Check(preset.SchemaVersion == 1 && preset.Sliders["Compressor"] == -50, "Input mutated");
        });
        test("scene voice snapshots survive preset changes and include bypass and order", () =>
        {
            var preset = new VoicePreset { Id = "stable", Name = "Original", EffectOrder = new() { "Pitch", "Robot" },
                Sliders = new() { ["Pitch"] = 20, ["Robot"] = 35 }, BypassedEffects = new() { "Robot" }, ChainBypassed = true };
            var scene = new VoiSeScene(); SceneVoiceState.Capture(scene, preset);
            preset.Name = "Renamed"; preset.Sliders["Pitch"] = 80; preset.EffectOrder.Reverse();
            var snapshot = SceneVoiceState.Resolve(scene, Array.Empty<VoicePreset>())!;
            Check(snapshot.EffectOrder.SequenceEqual(new[] { "Pitch", "Robot" }) && snapshot.Sliders["Pitch"] == 20, "Scene changed with preset");
            Check(snapshot.ChainBypassed && snapshot.BypassedEffects.SequenceEqual(new[] { "Robot" }), "Bypass lost");
            Check(SceneVoiceState.FindPreset(scene, new[] { preset }) == preset, "Rename broke ID link");
            snapshot.Sliders.Clear(); Check(scene.VoiceSliders["Pitch"] == 20 && scene.VoiceSliders["Robot"] == 35, "Snapshot alias");
            SceneVoiceState.Clear(scene); Check(SceneVoiceState.Resolve(scene, new[] { preset })!.EffectOrder.Count == 0, "Cleared scene resurrected preset");
        });
        test("preset IDs persist across legacy loading, renaming and reloading", () =>
        {
            var store = new VoicePresetStore(Path.Combine(directory, "presets"));
            var path = Path.Combine(store.PresetsDirectory, "legacy.json");
            File.WriteAllText(path, "{\"SchemaVersion\":2,\"Name\":\"Legacy\",\"Sliders\":{\"Pitch\":20},\"EffectOrder\":[\"Pitch\"]}");
            var preset = store.LoadPresets().Single(); var id = preset.Id;
            Check(!string.IsNullOrWhiteSpace(id) && store.LoadPresets().Single().Id == id, "Unstable legacy ID");
            store.RenamePreset(preset, "Renamed");
            Check(store.LoadPresets().Single().Id == id && !File.Exists(path), "Rename identity or file");
        });
        test("failed preset rename preserves previous JSON and model name", () =>
        {
            var store = new VoicePresetStore(Path.Combine(directory, "locked-preset"));
            var preset = new VoicePreset { Name = "Before", EffectOrder = new() { "Pitch" }, Sliders = new() { ["Pitch"] = 20 } };
            store.SavePreset(preset); var originalPath = preset.FilePath!; var original = File.ReadAllBytes(originalPath);
            using (var handle = new FileStream(originalPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                Check(Throws<IOException>(() => store.RenamePreset(preset, "After")), "Locked old file was deleted");
            Check(preset.Name == "Before" && preset.FilePath == originalPath && File.ReadAllBytes(originalPath).SequenceEqual(original), "Rename lost original");
            Check(store.LoadPresets().Count == 1, "Failed rename left duplicate");
        });
        test("scene snapshot schema roundtrips without changing the global equalizer", () =>
        {
            var store = new SceneStore(Path.Combine(directory, "scenes")); var scene = new VoiSeScene();
            SceneVoiceState.Capture(scene, new VoicePreset { EffectOrder = new() { "Robot", "Pitch" }, Sliders = new() { ["Robot"] = 40, ["Pitch"] = 10 } });
            store.SaveScene(scene); var loaded = store.LoadScenes().Single();
            Check(loaded.SchemaVersion >= 10 && loaded.HasVoiceSnapshot && loaded.VoiceEffectOrder.SequenceEqual(new[] { "Robot", "Pitch" }), "Scene schema");
            Check(!File.ReadAllText(loaded.FilePath!).Contains("Equalizer"), "Scene owns user EQ");
        });
        test("failed atomic audio commit preserves target and leaves no temporary file", () =>
        {
            var path = Path.Combine(directory, "atomic.wav"); File.WriteAllText(path, "original");
            using (var handle = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                Check(Throws<IOException>(() => AtomicFileTransaction.Write(path, temp => File.WriteAllText(temp, "replacement"))), "Locked target replaced");
            Check(File.ReadAllText(path) == "original" && !Directory.EnumerateFiles(directory, "atomic.wav.*.tmp").Any(), "Atomic rollback");
            using var cancel = new CancellationTokenSource();
            Check(Throws<OperationCanceledException>(() => AtomicFileTransaction.Write(path, temp => { File.WriteAllText(temp, "replacement"); cancel.Cancel(); }, cancel.Token)), "Cancellation committed");
            Check(File.ReadAllText(path) == "original", "Cancelled commit changed original");
        });
        var wave = Path.Combine(directory, "source.wav");
        using (var writer = new WaveFileWriter(wave, new WaveFormat(48000, 16, 1)))
        {
            var samples = Enumerable.Range(0, 48000).Select(i => .1f * (float)Math.Sin(i * 2 * Math.PI * 220 / 48000)).ToArray();
            for (var i = 0; i < 4; i++) writer.WriteSamples(samples, 0, samples.Length);
        }
        test("editor waveform is bounded and cancellation releases the decoder", () =>
        {
            var peaks = AudioWaveform.Read(wave, 64);
            Check(peaks.Length is > 0 and <= 64 && peaks.All(float.IsFinite), "Waveform bounds");
            using var cancel = new CancellationTokenSource(); cancel.Cancel();
            Check(Throws<OperationCanceledException>(() => AudioWaveform.Read(wave, 64, cancel.Token)), "Waveform ignores cancellation");
            using var exclusive = new FileStream(wave, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        });
        test("audio rendering commits valid WAV and cancellation preserves previous output", () =>
        {
            var path = Path.Combine(directory, "render.wav");
            var request = new SoundEditRequest { SourcePath = wave, TargetPath = path, TrimStartSeconds = .5, TrimEndSeconds = 1.5, GainDb = -3 };
            SoundEditProcessor.RenderToWav(request); using (var reader = new WaveFileReader(path)) Check(Math.Abs(reader.TotalTime.TotalSeconds - 1) < .001, "Render duration");
            var before = File.ReadAllBytes(path); using var cancel = new CancellationTokenSource(); cancel.Cancel();
            Check(Throws<OperationCanceledException>(() => SoundEditProcessor.RenderToWav(request, cancel.Token)), "Render cancellation");
            Check(File.ReadAllBytes(path).SequenceEqual(before), "Cancelled render overwrote output");
        });
        test("metadata cache invalidates file revisions, retries errors and stays bounded", () =>
        {
            var calls = 0; var fail = false;
            var cache = new AudioMetadataCache(2, _ => { calls++; if (fail) throw new IOException("retry"); return calls; });
            var path = Path.Combine(directory, "metadata"); File.WriteAllText(path, "1");
            var first = cache.GetDuration(path); Check(cache.GetDuration(path) == first && calls == 1, "Metadata hit");
            var stamp = File.GetLastWriteTimeUtc(path); File.WriteAllText(path, "longer"); File.SetLastWriteTimeUtc(path, stamp);
            Check(cache.GetDuration(path) != first, "Same timestamp, new size not detected");
            cache.Remove(path); fail = true; Check(Throws<IOException>(() => cache.GetDuration(path)), "Metadata error swallowed");
            fail = false; cache.GetDuration(path);
            for (var i = 0; i < 12; i++) { var next = path + i; File.WriteAllText(next, "1"); cache.GetDuration(next); }
            Check(cache.Count == 2, "Unbounded metadata");
        });
        test("failed persistence stays visible and retry uses latest state", () =>
        {
            var coordinator = new PersistenceCoordinator(); var fail = true; var value = 1; var saved = 0;
            void Write() { if (fail) throw new IOException("disk unavailable"); saved = value; }
            Check(!coordinator.Save("settings", Write) && coordinator.PendingCount == 1 && coordinator.LastError is not null, "Save falsely reported success");
            value = 2; coordinator.Save("settings", Write); Check(coordinator.PendingCount == 1, "Duplicate pending save");
            fail = false; coordinator.Retry(); Check(saved == 2 && coordinator.PendingCount == 0 && coordinator.LastError is null, "Retry stale or failed");
        });
        test("editor lifetime cancels queued work and drains active operations before disposal", () =>
        {
            var scope = new BackgroundOperationScope(); var active = 0; var maximum = 0;
            var tasks = Enumerable.Range(0, 12).Select(_ => scope.Run(token =>
            {
                var count = Interlocked.Increment(ref active); lock (scope) maximum = Math.Max(maximum, count);
                try { token.WaitHandle.WaitOne(); token.ThrowIfCancellationRequested(); return 0; }
                finally { Interlocked.Decrement(ref active); }
            })).ToArray();
            SpinWait.SpinUntil(() => Volatile.Read(ref active) == 2, 2000);
            scope.DisposeAsync().AsTask().GetAwaiter().GetResult();
            Check(active == 0 && maximum <= 2 && tasks.All(t => t.IsCanceled), "Late work or unbounded concurrency");
            Check(Throws<ObjectDisposedException>(() => scope.Run(_ => 0)), "Disposed scope accepts work");
        });
        test("queued playback is cancelled by Stop before workers can resurrect it", () =>
        {
            using var transport = new SoundboardTransport(WaveFormat.CreateIeeeFloatWaveFormat(48000, 2));
            var tasks = Enumerable.Range(0, 40).Select(i => transport.PlayAsync(wave, 1, 0, 0, playbackKey: "queued-"+i)).ToArray();
            transport.Stop();
            foreach (var task in tasks) { try { task.GetAwaiter().GetResult(); } catch (OperationCanceledException) { } }
            Check(!transport.IsActive && tasks.Any(t => t.IsCanceled), "Stop was followed by late playback");
            transport.PlayAsync(wave, 1, 0, 0).GetAwaiter().GetResult(); Check(transport.IsActive, "Retry after Stop");
        });
        test("failed asynchronous decode releases pending request and admits retry", () =>
        {
            using var transport = new SoundboardTransport(WaveFormat.CreateIeeeFloatWaveFormat(48000, 2));
            var missing = Path.Combine(directory, "missing.wav");
            Check(Throws<FileNotFoundException>(() => transport.PlayAsync(missing, 1, 0, 0, playbackKey: "same").GetAwaiter().GetResult()), "Decode failure hidden");
            transport.PlayAsync(wave, 1, 0, 0, playbackKey: "same").GetAwaiter().GetResult(); Check(transport.IsActive, "Failed request retained");
        });
    }
}
