using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace ServerPickerX.Services.Audio
{
    /// <summary>Plays UI feedback sounds on macOS through the built-in `afplay` tool.</summary>
    public sealed class MacAudioBackend : IAudioPlaybackBackend
    {
        private const string PlayerPath = "/usr/bin/afplay";
        private readonly object _sync = new();
        private Process? _activeProcess;
        private CancellationTokenSource? _activeCts;
        private bool _disposed;

        public bool IsAvailable(out string diagnosticMessage)
        {
            if (_disposed)
            {
                diagnosticMessage = "Audio backend is disposed.";
                return false;
            }

            if (!File.Exists(PlayerPath))
            {
                diagnosticMessage = "macOS audio player /usr/bin/afplay was not found.";
                return false;
            }

            diagnosticMessage = string.Empty;
            return true;
        }

        public async Task<AudioPlaybackResult> PlayWavAsync(byte[] wavBytes, CancellationToken cancellationToken = default)
        {
            if (!IsAvailable(out string diagnostic))
            {
                return new AudioPlaybackResult(AudioPlaybackStatus.Unavailable, diagnostic);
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
                proc.StartInfo.FileName = PlayerPath;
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
                        $"afplay exited with code {proc.ExitCode}: {err}".Trim());
                }

                return new AudioPlaybackResult(AudioPlaybackStatus.Played);
            }
            catch (OperationCanceledException)
            {
                return new AudioPlaybackResult(AudioPlaybackStatus.Played);
            }
            catch (Exception ex)
            {
                return new AudioPlaybackResult(AudioPlaybackStatus.Failed, $"macOS audio playback failed: {ex.Message}");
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

            try { cts?.Cancel(); } catch { }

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
    }
}
