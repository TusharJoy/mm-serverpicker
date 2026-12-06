using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;

namespace ServerPickerX.Services.Audio
{
    [SupportedOSPlatform("windows")]
    public sealed class WindowsWaveOutAudioBackend : IAudioPlaybackBackend
    {
        private const uint WaveMapper = 0xFFFFFFFF;
        private const uint CallbackEvent = 0x00050000;
        private const uint WhdrDone = 0x00000001;
        private const ushort WaveFormatPcm = 1;

        private static readonly int WaveHdrSize = Marshal.SizeOf<WAVEHDR>();
        private static readonly int DwFlagsOffset = Marshal.OffsetOf<WAVEHDR>(nameof(WAVEHDR.dwFlags)).ToInt32();

        private readonly object _handleLock = new();
        private readonly SemaphoreSlim _playMutex = new(1, 1);

        private IntPtr _hWaveOut;
        private AutoResetEvent? _waveEvent;
        private int _openSampleRate;
        private short _openChannels;
        private short _openBitsPerSample;
        private CancellationTokenSource? _activePlayCts;
        private bool _disposed;

        [StructLayout(LayoutKind.Sequential)]
        private struct WAVEFORMATEX
        {
            public ushort wFormatTag;
            public ushort nChannels;
            public uint nSamplesPerSec;
            public uint nAvgBytesPerSec;
            public ushort nBlockAlign;
            public ushort wBitsPerSample;
            public ushort cbSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WAVEHDR
        {
            public IntPtr lpData;
            public uint dwBufferLength;
            public uint dwBytesRecorded;
            public IntPtr dwUser;
            public uint dwFlags;
            public uint dwLoops;
            public IntPtr lpNext;
            public IntPtr reserved;
        }

        [DllImport("winmm.dll")]
        private static extern uint waveOutGetNumDevs();

        [DllImport("winmm.dll")]
        private static extern uint waveOutOpen(
            out IntPtr phwo,
            uint uDeviceID,
            ref WAVEFORMATEX pwfx,
            IntPtr dwCallback,
            IntPtr dwInstance,
            uint fdwOpen);

        [DllImport("winmm.dll")]
        private static extern uint waveOutPrepareHeader(IntPtr hwo, IntPtr pwh, uint cbwh);

        [DllImport("winmm.dll")]
        private static extern uint waveOutWrite(IntPtr hwo, IntPtr pwh, uint cbwh);

        [DllImport("winmm.dll")]
        private static extern uint waveOutUnprepareHeader(IntPtr hwo, IntPtr pwh, uint cbwh);

        [DllImport("winmm.dll")]
        private static extern uint waveOutReset(IntPtr hwo);

        [DllImport("winmm.dll")]
        private static extern uint waveOutClose(IntPtr hwo);

        public bool IsAvailable(out string diagnosticMessage)
        {
            if (_disposed)
            {
                diagnosticMessage = "Audio backend is disposed.";
                return false;
            }

            try
            {
                uint count = waveOutGetNumDevs();
                if (count == 0)
                {
                    diagnosticMessage = "No Windows audio output device detected.";
                    return false;
                }

                diagnosticMessage = string.Empty;
                return true;
            }
            catch (Exception ex)
            {
                diagnosticMessage = $"Windows audio device check failed: {ex.Message}";
                return false;
            }
        }

        public Task<AudioPlaybackResult> PlayWavAsync(byte[] wavBytes, CancellationToken cancellationToken = default)
        {
            if (_disposed)
            {
                return Task.FromResult(new AudioPlaybackResult(AudioPlaybackStatus.Unavailable, "Audio backend is disposed."));
            }

            if (!AudioFeedbackService.TryParsePcmWav(wavBytes, out short channels, out int sampleRate, out short bitsPerSample, out int dataOffset, out int dataLength))
            {
                return Task.FromResult(new AudioPlaybackResult(AudioPlaybackStatus.Failed, "Invalid PCM WAV buffer."));
            }

            if (!IsAvailable(out string availMsg))
            {
                return Task.FromResult(new AudioPlaybackResult(AudioPlaybackStatus.Unavailable, availMsg));
            }

            CancellationTokenSource linkedCts;
            CancellationTokenSource? prevCts;
            lock (_handleLock)
            {
                prevCts = _activePlayCts;
                linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                _activePlayCts = linkedCts;

                if (_hWaveOut != IntPtr.Zero)
                {
                    waveOutReset(_hWaveOut);
                }
            }

            try
            {
                prevCts?.Cancel();
            }
            catch
            {
            }

            return Task.Run(() => PlayPcmBlocking(wavBytes, channels, sampleRate, bitsPerSample, dataOffset, dataLength, linkedCts), linkedCts.Token);
        }

        private AudioPlaybackResult PlayPcmBlocking(
            byte[] wavBytes,
            short channels,
            int sampleRate,
            short bitsPerSample,
            int dataOffset,
            int dataLength,
            CancellationTokenSource playCts)
        {
            CancellationToken ct = playCts.Token;
            bool lockTaken = false;
            try
            {
                _playMutex.Wait(ct);
                lockTaken = true;
            }
            catch (OperationCanceledException)
            {
                playCts.Dispose();
                return new AudioPlaybackResult(AudioPlaybackStatus.Played);
            }

            try
            {
                if (_disposed || ct.IsCancellationRequested)
                {
                    return new AudioPlaybackResult(AudioPlaybackStatus.Played);
                }

                uint openRes = EnsureDeviceOpen(channels, sampleRate, bitsPerSample);
                if (openRes != 0)
                {
                    return new AudioPlaybackResult(
                        AudioPlaybackStatus.Unavailable,
                        $"Windows waveOutOpen failed (MMRESULT={openRes}).");
                }

                // Copy only PCM payload into pinned array so data starts directly at index 0
                byte[] pcmBytes = new byte[dataLength];
                Buffer.BlockCopy(wavBytes, dataOffset, pcmBytes, 0, dataLength);

                GCHandle pcmHandle = GCHandle.Alloc(pcmBytes, GCHandleType.Pinned);
                IntPtr pHdr = Marshal.AllocHGlobal(WaveHdrSize);
                bool prepared = false;

                try
                {
                    var hdr = new WAVEHDR
                    {
                        lpData = pcmHandle.AddrOfPinnedObject(),
                        dwBufferLength = (uint)pcmBytes.Length,
                        dwBytesRecorded = 0,
                        dwUser = IntPtr.Zero,
                        dwFlags = 0,
                        dwLoops = 0,
                        lpNext = IntPtr.Zero,
                        reserved = IntPtr.Zero
                    };
                    Marshal.StructureToPtr(hdr, pHdr, false);

                    uint prepRes = waveOutPrepareHeader(_hWaveOut, pHdr, (uint)WaveHdrSize);
                    if (prepRes != 0)
                    {
                        CloseDeviceNoLock();
                        openRes = EnsureDeviceOpen(channels, sampleRate, bitsPerSample);
                        if (openRes == 0)
                        {
                            Marshal.WriteInt32(pHdr, DwFlagsOffset, 0);
                            prepRes = waveOutPrepareHeader(_hWaveOut, pHdr, (uint)WaveHdrSize);
                        }

                        if (prepRes != 0)
                        {
                            return new AudioPlaybackResult(
                                AudioPlaybackStatus.Failed,
                                $"Windows waveOutPrepareHeader failed (MMRESULT={prepRes}).");
                        }
                    }

                    prepared = true;
                    _waveEvent?.Reset();

                    uint writeRes = waveOutWrite(_hWaveOut, pHdr, (uint)WaveHdrSize);
                    if (writeRes != 0)
                    {
                        return new AudioPlaybackResult(
                            AudioPlaybackStatus.Failed,
                            $"Windows waveOutWrite failed (MMRESULT={writeRes}).");
                    }

                    int durationMs = Math.Max(40, (int)Math.Ceiling((double)pcmBytes.Length / (sampleRate * channels * (bitsPerSample / 8)) * 1000.0));
                    int maxWaitMs = durationMs + 750;
                    long startTick = Environment.TickCount64;

                    while ((Marshal.ReadInt32(pHdr, DwFlagsOffset) & WhdrDone) == 0)
                    {
                        if (ct.IsCancellationRequested || _disposed)
                        {
                            lock (_handleLock)
                            {
                                if (_hWaveOut != IntPtr.Zero)
                                {
                                    waveOutReset(_hWaveOut);
                                }
                            }
                            break;
                        }

                        long elapsed = Environment.TickCount64 - startTick;
                        if (elapsed >= maxWaitMs)
                        {
                            lock (_handleLock)
                            {
                                if (_hWaveOut != IntPtr.Zero)
                                {
                                    waveOutReset(_hWaveOut);
                                }
                            }
                            break;
                        }

                        AutoResetEvent? evt = _waveEvent;
                        if (evt != null)
                        {
                            int remaining = (int)Math.Min(15, maxWaitMs - elapsed);
                            WaitHandle.WaitAny([evt, ct.WaitHandle], Math.Max(1, remaining));
                        }
                        else
                        {
                            Thread.Sleep(4);
                        }
                    }

                    return new AudioPlaybackResult(AudioPlaybackStatus.Played);
                }
                finally
                {
                    if (prepared && _hWaveOut != IntPtr.Zero)
                    {
                        waveOutUnprepareHeader(_hWaveOut, pHdr, (uint)WaveHdrSize);
                    }

                    Marshal.FreeHGlobal(pHdr);
                    if (pcmHandle.IsAllocated)
                    {
                        pcmHandle.Free();
                    }
                }
            }
            catch (Exception ex)
            {
                CloseDeviceNoLock();
                return new AudioPlaybackResult(AudioPlaybackStatus.Failed, $"Windows audio playback error: {ex.Message}");
            }
            finally
            {
                lock (_handleLock)
                {
                    if (ReferenceEquals(_activePlayCts, playCts))
                    {
                        _activePlayCts = null;
                    }
                }

                playCts.Dispose();
                if (lockTaken)
                {
                    _playMutex.Release();
                }
            }
        }

        private uint EnsureDeviceOpen(short channels, int sampleRate, short bitsPerSample)
        {
            lock (_handleLock)
            {
                if (_hWaveOut != IntPtr.Zero &&
                    _openSampleRate == sampleRate &&
                    _openChannels == channels &&
                    _openBitsPerSample == bitsPerSample)
                {
                    return 0;
                }

                CloseDeviceNoLock();

                _waveEvent ??= new AutoResetEvent(false);
                var fmt = new WAVEFORMATEX
                {
                    wFormatTag = WaveFormatPcm,
                    nChannels = (ushort)channels,
                    nSamplesPerSec = (uint)sampleRate,
                    wBitsPerSample = (ushort)bitsPerSample,
                    nBlockAlign = (ushort)(channels * (bitsPerSample / 8)),
                    nAvgBytesPerSec = (uint)(sampleRate * channels * (bitsPerSample / 8)),
                    cbSize = 0
                };

                IntPtr eventHandle = _waveEvent.SafeWaitHandle.DangerousGetHandle();
                uint res = waveOutOpen(out IntPtr hWaveOut, WaveMapper, ref fmt, eventHandle, IntPtr.Zero, CallbackEvent);
                if (res == 0)
                {
                    _hWaveOut = hWaveOut;
                    _openSampleRate = sampleRate;
                    _openChannels = channels;
                    _openBitsPerSample = bitsPerSample;
                }

                return res;
            }
        }

        private void CloseDeviceNoLock()
        {
            if (_hWaveOut != IntPtr.Zero)
            {
                try
                {
                    waveOutReset(_hWaveOut);
                    waveOutClose(_hWaveOut);
                }
                catch
                {
                }
                finally
                {
                    _hWaveOut = IntPtr.Zero;
                }
            }
        }

        public void Stop()
        {
            CancellationTokenSource? active;
            lock (_handleLock)
            {
                active = _activePlayCts;
                if (_hWaveOut != IntPtr.Zero)
                {
                    waveOutReset(_hWaveOut);
                }
            }

            try
            {
                active?.Cancel();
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

            lock (_handleLock)
            {
                CloseDeviceNoLock();
                _waveEvent?.Dispose();
                _waveEvent = null;
            }

            _playMutex.Dispose();
        }
    }
}
