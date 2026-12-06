using ServerPickerX.Services.Loggers;
using ServerPickerX.Settings;
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace ServerPickerX.Services.Audio
{
    public enum TactileSoundKind
    {
        ButtonClick,
        SelectionTick,
        GameSelect,
        Navigation,
        Toggle,
        Confirm,
        Error
    }

    public enum AudioPlaybackStatus
    {
        Played,
        MutedOrDisabled,
        ZeroVolume,
        Unavailable,
        RateLimited,
        Failed
    }

    public sealed record AudioPlaybackResult(
        AudioPlaybackStatus Status,
        string DiagnosticMessage = "")
    {
        public bool Succeeded => Status == AudioPlaybackStatus.Played;
    }

    public interface IAudioPlaybackBackend : IDisposable
    {
        bool IsAvailable(out string diagnosticMessage);
        Task<AudioPlaybackResult> PlayWavAsync(byte[] wavBytes, CancellationToken cancellationToken = default);
        void Stop();
    }

    public interface IAudioFeedbackService
    {
        bool IsAudioAvailable { get; }
        string LastDiagnosticMessage { get; }
        void Play(TactileSoundKind sound);
        Task<AudioPlaybackResult> PlayPreviewAsync();
        void Stop();
    }

    public sealed class AudioFeedbackService : IAudioFeedbackService, IDisposable
    {
        private readonly JsonSetting _jsonSetting;
        private readonly ILoggerService _logger;
        private readonly IAudioPlaybackBackend _backend;
        private readonly ConcurrentDictionary<TactileSoundKind, long> _lastPlayedTicks = new();
        private readonly ConcurrentDictionary<string, byte> _loggedDiagnostics = new(StringComparer.Ordinal);
        private long _lastAnySoundTick;
        private bool _disposed;

        private const long MinSameSoundIntervalMs = 45;
        private const long MinAnySoundIntervalMs = 18;

        public bool IsAudioAvailable { get; private set; }
        public string LastDiagnosticMessage { get; private set; } = string.Empty;

        public AudioFeedbackService(JsonSetting jsonSetting, ILoggerService logger)
            : this(jsonSetting, logger, CreatePlatformBackend())
        {
        }

        public AudioFeedbackService(JsonSetting jsonSetting, ILoggerService logger, IAudioPlaybackBackend backend)
        {
            _jsonSetting = jsonSetting;
            _logger = logger;
            _backend = backend;

            IsAudioAvailable = _backend.IsAvailable(out string diag);
            LastDiagnosticMessage = diag;
        }

        public void Play(TactileSoundKind sound)
        {
            if (_disposed)
            {
                return;
            }

            if (!_jsonSetting.audio_feedback_enabled)
            {
                return;
            }

            double volume = Math.Clamp(_jsonSetting.audio_volume, 0.0, 1.0);
            if (volume <= 0.0001)
            {
                return;
            }

            long now = Environment.TickCount64;
            long lastSame = _lastPlayedTicks.GetOrAdd(sound, 0);
            if (now - lastSame < MinSameSoundIntervalMs)
            {
                return;
            }

            long lastAny = Volatile.Read(ref _lastAnySoundTick);
            if (now - lastAny < MinAnySoundIntervalMs && sound is not (TactileSoundKind.Confirm or TactileSoundKind.Error))
            {
                return;
            }

            _lastPlayedTicks[sound] = now;
            Volatile.Write(ref _lastAnySoundTick, now);

            _ = ExecutePlaybackAsync(sound, volume);
        }

        public async Task<AudioPlaybackResult> PlayPreviewAsync()
        {
            if (_disposed)
            {
                return new AudioPlaybackResult(AudioPlaybackStatus.Unavailable, "Audio service is disposed.");
            }

            if (!_jsonSetting.audio_feedback_enabled)
            {
                return new AudioPlaybackResult(
                    AudioPlaybackStatus.MutedOrDisabled,
                    "Interface sounds are muted. Enable interface sounds first.");
            }

            double volume = Math.Clamp(_jsonSetting.audio_volume, 0.0, 1.0);
            if (volume <= 0.0001)
            {
                return new AudioPlaybackResult(
                    AudioPlaybackStatus.ZeroVolume,
                    "Audio volume is 0%. Increase volume above 0% to preview.");
            }

            if (!_backend.IsAvailable(out string availMsg))
            {
                IsAudioAvailable = false;
                LastDiagnosticMessage = availMsg;
                await LogDiagnosticOnceAsync(availMsg);
                return new AudioPlaybackResult(AudioPlaybackStatus.Unavailable, availMsg);
            }

            return await ExecutePlaybackAsync(TactileSoundKind.Confirm, volume);
        }

        public void Stop()
        {
            if (!_disposed)
            {
                _backend.Stop();
            }
        }

        private async Task<AudioPlaybackResult> ExecutePlaybackAsync(TactileSoundKind sound, double volume)
        {
            try
            {
                byte[] wavBytes = SynthesizeWav(sound, volume);
                AudioPlaybackResult result = await _backend.PlayWavAsync(wavBytes);

                if (result.Succeeded)
                {
                    IsAudioAvailable = true;
                    LastDiagnosticMessage = string.Empty;
                }
                else if (result.Status is AudioPlaybackStatus.Unavailable or AudioPlaybackStatus.Failed)
                {
                    IsAudioAvailable = result.Status != AudioPlaybackStatus.Unavailable;
                    LastDiagnosticMessage = result.DiagnosticMessage;
                    if (!string.IsNullOrWhiteSpace(result.DiagnosticMessage))
                    {
                        await LogDiagnosticOnceAsync(result.DiagnosticMessage);
                    }
                }

                return result;
            }
            catch (Exception ex)
            {
                string msg = $"Interface audio error: {ex.Message}";
                LastDiagnosticMessage = msg;
                await LogDiagnosticOnceAsync(msg);
                return new AudioPlaybackResult(AudioPlaybackStatus.Failed, msg);
            }
        }

        private async Task LogDiagnosticOnceAsync(string message)
        {
            if (_loggedDiagnostics.TryAdd(message, 0))
            {
                await _logger.LogWarningAsync($"[Audio] {message}");
            }
        }

        public static byte[] SynthesizeWav(TactileSoundKind sound, double volume)
        {
            const int sampleRate = 44100;
            double normalizedVol = Math.Clamp(volume, 0.0, 1.0);
            // Smooth perceptual gain curve so ~30% default is clearly audible without clipping at 100%
            double amplitudeScale = normalizedVol <= 0.0001
                ? 0.0
                : Math.Pow(normalizedVol, 1.15) * 0.78;

            const int leadInMs = 5;
            const int tailSilenceMs = 15;
            int bodyDurationMs = sound switch
            {
                TactileSoundKind.SelectionTick => 36,
                TactileSoundKind.ButtonClick => 42,
                TactileSoundKind.Toggle => 46,
                TactileSoundKind.Navigation => 54,
                TactileSoundKind.GameSelect => 88,
                TactileSoundKind.Confirm => 135,
                TactileSoundKind.Error => 140,
                _ => 42
            };

            int leadSamples = (sampleRate * leadInMs) / 1000;
            int bodySamples = (sampleRate * bodyDurationMs) / 1000;
            int tailSamples = (sampleRate * tailSilenceMs) / 1000;
            short[] samples = new short[leadSamples + bodySamples + tailSamples];

            for (int i = 0; i < bodySamples; i++)
            {
                double t = (double)i / sampleRate;
                double progress = (double)i / bodySamples;

                double sampleValue = SynthesizeSample(sound, t, progress);
                double scaled = sampleValue * amplitudeScale * short.MaxValue;
                samples[leadSamples + i] = (short)Math.Clamp(scaled, short.MinValue, short.MaxValue);
            }

            return EncodePcm16MonoWav(samples, sampleRate);
        }

        private static double SynthesizeSample(TactileSoundKind sound, double t, double progress)
        {
            double fadeOut = progress > 0.85 ? (1.0 - progress) / 0.15 : 1.0;

            return sound switch
            {
                TactileSoundKind.SelectionTick => SynthesizeSelectionTick(t, progress, fadeOut),
                TactileSoundKind.ButtonClick => SynthesizeButtonClick(t, progress, fadeOut),
                TactileSoundKind.Toggle => SynthesizeToggle(t, progress, fadeOut),
                TactileSoundKind.Navigation => SynthesizeNavigation(t, progress),
                TactileSoundKind.GameSelect => SynthesizeGameSelect(t, progress, fadeOut),
                TactileSoundKind.Confirm => SynthesizeConfirm(t, progress, fadeOut),
                TactileSoundKind.Error => SynthesizeError(t, progress, fadeOut),
                _ => Math.Min(1.0, progress / 0.06) * Math.Exp(-progress * 4.5) * fadeOut * Math.Sin(2 * Math.PI * 620 * t)
            };
        }

        private static double SynthesizeSelectionTick(double t, double progress, double fadeOut)
        {
            double env = Math.Min(1.0, progress / 0.06) * Math.Exp(-progress * 5.0) * fadeOut;
            return env * (
                Math.Sin(2 * Math.PI * 1160 * t) * 0.72 +
                Math.Sin(2 * Math.PI * 1740 * t) * 0.28);
        }

        private static double SynthesizeButtonClick(double t, double progress, double fadeOut)
        {
            double env = Math.Min(1.0, progress / 0.05) * Math.Exp(-progress * 4.6) * fadeOut;
            double pitchSweep = 740.0 - (320.0 * Math.Min(1.0, progress * 2.4));
            return env * (
                Math.Sin(2 * Math.PI * pitchSweep * t) * 0.70 +
                Math.Sin(2 * Math.PI * 330 * t) * 0.30);
        }

        private static double SynthesizeToggle(double t, double progress, double fadeOut)
        {
            double env = Math.Min(1.0, progress / 0.05) * Math.Exp(-progress * 4.4) * fadeOut;
            return env * (
                Math.Sin(2 * Math.PI * 540 * t) * 0.65 +
                Math.Sin(2 * Math.PI * 1080 * t) * 0.35);
        }

        private static double SynthesizeNavigation(double t, double progress)
        {
            double env = Math.Sin(Math.PI * progress) * Math.Exp(-progress * 1.8);
            double f = 440.0 + (90.0 * progress);
            return env * (
                Math.Sin(2 * Math.PI * f * t) * 0.82 +
                Math.Sin(2 * Math.PI * (f * 1.5) * t) * 0.18);
        }

        private static double SynthesizeGameSelect(double t, double progress, double fadeOut)
        {
            double note1 = Math.Exp(-progress * 5.0) * Math.Sin(2 * Math.PI * 392.0 * t);
            double note2Env = progress < 0.25 ? 0.0 : Math.Min(1.0, (progress - 0.25) / 0.1) * Math.Exp(-(progress - 0.25) * 3.8);
            double note2 = note2Env * (
                Math.Sin(2 * Math.PI * 587.33 * t) * 0.75 +
                Math.Sin(2 * Math.PI * 783.99 * t) * 0.25);
            double attack = Math.Min(1.0, progress / 0.04);
            return attack * fadeOut * (note1 * 0.50 + note2 * 0.65);
        }

        private static double SynthesizeConfirm(double t, double progress, double fadeOut)
        {
            double p1Env = Math.Min(1.0, progress / 0.05) * Math.Exp(-progress * 4.2);
            double tone1 = p1Env * Math.Sin(2 * Math.PI * 523.25 * t) * 0.62;

            const double p2Start = 0.32;
            double tone2 = 0.0;
            if (progress >= p2Start)
            {
                double p2 = (progress - p2Start) / (1.0 - p2Start);
                double p2Env = Math.Min(1.0, p2 / 0.08) * Math.Exp(-p2 * 3.0);
                tone2 = p2Env * (
                    Math.Sin(2 * Math.PI * 783.99 * t) * 0.80 +
                    Math.Sin(2 * Math.PI * 1046.50 * t) * 0.20);
            }

            return fadeOut * (tone1 + tone2 * 0.78);
        }

        private static double SynthesizeError(double t, double progress, double fadeOut)
        {
            double attack = Math.Min(1.0, progress / 0.06);
            double pulse1 = progress < 0.45
                ? Math.Sin(Math.PI * (progress / 0.45)) * Math.Sin(2 * Math.PI * 311.13 * t)
                : 0.0;
            double pulse2 = progress >= 0.42
                ? Math.Sin(Math.PI * ((progress - 0.42) / 0.58)) * Math.Exp(-(progress - 0.42) * 2.2) * Math.Sin(2 * Math.PI * 233.08 * t)
                : 0.0;
            return attack * fadeOut * (pulse1 * 0.70 + pulse2 * 0.85);
        }

        private static byte[] EncodePcm16MonoWav(short[] samples, int sampleRate)
        {
            int dataBytes = samples.Length * 2;
            using var ms = new MemoryStream(44 + dataBytes);
            using var writer = new BinaryWriter(ms);

            writer.Write("RIFF"u8);
            writer.Write(36 + dataBytes);
            writer.Write("WAVE"u8);
            writer.Write("fmt "u8);
            writer.Write(16);
            writer.Write((short)1); // PCM
            writer.Write((short)1); // Mono
            writer.Write(sampleRate);
            writer.Write(sampleRate * 2);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write("data"u8);
            writer.Write(dataBytes);

            foreach (short s in samples)
            {
                writer.Write(s);
            }

            return ms.ToArray();
        }

        public static bool TryParsePcmWav(
            byte[] wavBytes,
            out short channels,
            out int sampleRate,
            out short bitsPerSample,
            out int dataOffset,
            out int dataLength)
        {
            channels = 1;
            sampleRate = 44100;
            bitsPerSample = 16;
            dataOffset = 44;
            dataLength = 0;

            if (wavBytes == null || wavBytes.Length < 44)
            {
                return false;
            }

            if (wavBytes[0] != (byte)'R' || wavBytes[1] != (byte)'I' || wavBytes[2] != (byte)'F' || wavBytes[3] != (byte)'F' ||
                wavBytes[8] != (byte)'W' || wavBytes[9] != (byte)'A' || wavBytes[10] != (byte)'V' || wavBytes[11] != (byte)'E')
            {
                return false;
            }

            short formatTag = BitConverter.ToInt16(wavBytes, 20);
            if (formatTag != 1)
            {
                return false;
            }

            channels = BitConverter.ToInt16(wavBytes, 22);
            sampleRate = BitConverter.ToInt32(wavBytes, 24);
            bitsPerSample = BitConverter.ToInt16(wavBytes, 34);
            dataLength = BitConverter.ToInt32(wavBytes, 40);

            if (channels <= 0 || sampleRate <= 0 || bitsPerSample <= 0 || dataLength <= 0 || 44 + dataLength > wavBytes.Length)
            {
                return false;
            }

            dataOffset = 44;
            return true;
        }

        private static IAudioPlaybackBackend CreatePlatformBackend()
        {
            if (OperatingSystem.IsWindows())
            {
                return new WindowsWaveOutAudioBackend();
            }

            if (OperatingSystem.IsLinux())
            {
                return new LinuxAudioBackend();
            }

            if (OperatingSystem.IsMacOS())
            {
                return new MacAudioBackend();
            }

            return new UnsupportedAudioBackend();
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _backend.Dispose();
        }

        private sealed class UnsupportedAudioBackend : IAudioPlaybackBackend
        {
            public bool IsAvailable(out string diagnosticMessage)
            {
                diagnosticMessage = "Audio playback is only implemented for Windows, Linux and macOS.";
                return false;
            }

            public Task<AudioPlaybackResult> PlayWavAsync(byte[] wavBytes, CancellationToken cancellationToken = default)
                => Task.FromResult(new AudioPlaybackResult(AudioPlaybackStatus.Unavailable, "Unsupported audio platform."));

            public void Stop() { }
            public void Dispose() { }
        }
    }

    public sealed class NoOpAudioFeedbackService : IAudioFeedbackService
    {
        public bool IsAudioAvailable => false;
        public string LastDiagnosticMessage => "Audio disabled in automated screenshot/no-op mode.";
        public void Play(TactileSoundKind sound) { }
        public Task<AudioPlaybackResult> PlayPreviewAsync()
            => Task.FromResult(new AudioPlaybackResult(AudioPlaybackStatus.MutedOrDisabled, LastDiagnosticMessage));
        public void Stop() { }
    }
}
