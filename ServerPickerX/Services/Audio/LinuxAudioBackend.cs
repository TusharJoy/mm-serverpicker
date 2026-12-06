using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace ServerPickerX.Services.Audio
{
    public sealed class LinuxAudioBackend : IAudioPlaybackBackend
    {
        private readonly object _sync = new();
        private string? _resolvedPlayer;
        private bool _playerProbed;
        private Process? _activeProcess;
        private CancellationTokenSource? _activeCts;
        private bool _disposed;

        private static readonly string[] CandidatePlayers = ["pw-play", "paplay", "aplay"];

        public bool IsAvailable(out string diagnosticMessage)
        {
            if (_disposed)
            {
                diagnosticMessage = "Audio backend is disposed.";
                return false;
            }

            string? player = ResolvePlayer();
            if (string.IsNullOrWhiteSpace(player))
            {
                diagnosticMessage = "No supported Linux audio player found (checked pw-play, paplay, aplay).";
                return false;
            }

            diagnosticMessage = string.Empty;
            return true;
        }

        public async Task<AudioPlaybackResult> PlayWavAsync(byte[] wavBytes, CancellationToken cancellationToken = default)
        {
            if (_disposed)
            {
                return new AudioPlaybackResult(AudioPlaybackStatus.Unavailable, "Audio backend is disposed.");
            }

            string? player = ResolvePlayer();
            if (string.IsNullOrWhiteSpace(player))
            {
                return new AudioPlaybackResult(
                    AudioPlaybackStatus.Unavailable,
                    "No supported Linux audio player found (checked pw-play, paplay, aplay).");
            }

            Stop();

            CancellationTokenSource linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            lock (_sync)
            {
                _activeCts = linkedCts;
            }

            string tempWav = Path.Combine(Path.GetTempPath(), $"spplus_ui_{Guid.NewGuid():N}.wav");
            try
            {
                await File.WriteAllBytesAsync(tempWav, wavBytes, linkedCts.Token);

                using var proc = new Process();
                proc.StartInfo.FileName = player;
                if (player == "aplay")
                {
                    proc.StartInfo.ArgumentList.Add("-q");
                }
                proc.StartInfo.ArgumentList.Add(tempWav);
                proc.StartInfo.UseShellExecute = false;
                proc.StartInfo.CreateNoWindow = true;
                proc.StartInfo.RedirectStandardError = true;

                lock (_sync)
                {
                    if (_disposed || linkedCts.IsCancellationRequested)
                    {
                        return new AudioPlaybackResult(AudioPlaybackStatus.Played);
                    }

                    _activeProcess = proc;
                }

                proc.Start();
                await proc.WaitForExitAsync(linkedCts.Token);

                if (proc.ExitCode != 0 && !linkedCts.IsCancellationRequested)
                {
                    string err = await proc.StandardError.ReadToEndAsync();
                    return new AudioPlaybackResult(
                        AudioPlaybackStatus.Failed,
                        $"{player} exited with code {proc.ExitCode}: {err}".Trim());
                }

                return new AudioPlaybackResult(AudioPlaybackStatus.Played);
            }
            catch (OperationCanceledException)
            {
                return new AudioPlaybackResult(AudioPlaybackStatus.Played);
            }
            catch (Exception ex)
            {
                return new AudioPlaybackResult(AudioPlaybackStatus.Failed, $"Linux audio playback failed ({player}): {ex.Message}");
            }
            finally
            {
                lock (_sync)
                {
                    _activeProcess = null;
                    if (ReferenceEquals(_activeCts, linkedCts))
                    {
                        _activeCts = null;
                    }
                }

                linkedCts.Dispose();
                try
                {
                    if (File.Exists(tempWav))
                    {
                        File.Delete(tempWav);
                    }
                }
                catch
                {
                }
            }
        }

        public void Stop()
        {
            CancellationTokenSource? cts;
            Process? proc;
            lock (_sync)
            {
                cts = _activeCts;
                proc = _activeProcess;
            }

            try
            {
                cts?.Cancel();
            }
            catch
            {
            }

            try
            {
                if (proc != null && !proc.HasExited)
                {
                    proc.Kill(entireProcessTree: true);
                }
            }
            catch
            {
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Stop();
        }

        private string? ResolvePlayer()
        {
            lock (_sync)
            {
                if (_playerProbed)
                {
                    return _resolvedPlayer;
                }

                _playerProbed = true;
                string? pathEnv = Environment.GetEnvironmentVariable("PATH");
                if (string.IsNullOrWhiteSpace(pathEnv))
                {
                    return null;
                }

                string[] dirs = pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                foreach (string candidate in CandidatePlayers)
                {
                    foreach (string dir in dirs)
                    {
                        string fullPath = Path.Combine(dir, candidate);
                        if (File.Exists(fullPath))
                        {
                            _resolvedPlayer = candidate;
                            return _resolvedPlayer;
                        }
                    }
                }

                return null;
            }
        }
    }
}
