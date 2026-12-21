using GlassDesk.Core.Models;
using GlassDesk.Core.Utils;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace GlassDesk.Services;

/// <summary>
/// Captures default render loopback audio via WASAPI and emits 30fps FFT bars, auto-sleeping on silence.
/// </summary>
public sealed class AudioVisualizerService : IDisposable
{
    private const int FftSize = 1024;
    private readonly FftProcessor _fft = new(FftSize, barCount: 24, sampleRate: 48000);
    private readonly float[] _ring = new float[FftSize];
    private readonly float[] _fftInput = new float[FftSize];
    private readonly object _sampleLock = new();
    private readonly System.Timers.Timer _frameTimer;

    private WasapiLoopbackCapture? _capture;
    private int _ringWritePos;
    private bool _isPaused;
    private bool _wasSilent = true;
    private DateTime _lastAudioUtc = DateTime.MinValue;

    public event Action<AudioSpectrumSnapshot>? SpectrumUpdated;

    public AudioVisualizerService()
    {
        _frameTimer = new System.Timers.Timer(33);
        _frameTimer.Elapsed += (_, _) => EmitFrame();
        _frameTimer.AutoReset = true;
    }

    public void Start()
    {
        if (_capture is not null || _isPaused)
        {
            return;
        }

        try
        {
            _capture = new WasapiLoopbackCapture();
            _fft.ConfigureFrequencyBands(_capture.WaveFormat.SampleRate);
            _capture.DataAvailable += OnAudioDataAvailable;
            _capture.RecordingStopped += OnRecordingStopped;
            _capture.StartRecording();
            _frameTimer.Start();
        }
        catch
        {
            StopCapture();
        }
    }

    public void SetPaused(bool paused)
    {
        if (_isPaused == paused)
        {
            return;
        }

        _isPaused = paused;
        if (paused)
        {
            StopCapture();
            SpectrumUpdated?.Invoke(new AudioSpectrumSnapshot(new float[24], true));
        }
        else
        {
            Start();
        }
    }

    private void OnAudioDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (_capture is null || e.BytesRecorded == 0)
        {
            return;
        }

        var format = _capture.WaveFormat;
        int channels = Math.Max(1, format.Channels);
        int bytesPerSample = format.BitsPerSample / 8;
        int frameBytes = channels * bytesPerSample;
        if (frameBytes == 0)
        {
            return;
        }

        int frameCount = e.BytesRecorded / frameBytes;
        bool isFloat = format.Encoding == WaveFormatEncoding.IeeeFloat || bytesPerSample == 4;

        lock (_sampleLock)
        {
            for (int f = 0; f < frameCount; f++)
            {
                int offset = f * frameBytes;
                float mono = 0f;
                for (int ch = 0; ch < channels; ch++)
                {
                    int chOffset = offset + (ch * bytesPerSample);
                    if (chOffset + bytesPerSample > e.BytesRecorded)
                    {
                        break;
                    }

                    mono += isFloat
                        ? BitConverter.ToSingle(e.Buffer, chOffset)
                        : BitConverter.ToInt16(e.Buffer, chOffset) / 32768f;
                }

                mono /= channels;
                if (MathF.Abs(mono) > 0.0005f)
                {
                    _lastAudioUtc = DateTime.UtcNow;
                }

                _ring[_ringWritePos] = mono;
                _ringWritePos = (_ringWritePos + 1) % FftSize;
            }
        }
    }

    private void EmitFrame()
    {
        if (_isPaused)
        {
            return;
        }

        // Auto-sleep when no audio signal has arrived recently.
        if ((DateTime.UtcNow - _lastAudioUtc).TotalMilliseconds > 1800 && _wasSilent)
        {
            return;
        }

        lock (_sampleLock)
        {
            int firstPart = FftSize - _ringWritePos;
            Array.Copy(_ring, _ringWritePos, _fftInput, 0, firstPart);
            Array.Copy(_ring, 0, _fftInput, firstPart, _ringWritePos);
        }

        var (bars, isSilent) = _fft.Process(_fftInput);
        if (isSilent && _wasSilent)
        {
            return;
        }

        _wasSilent = isSilent;
        SpectrumUpdated?.Invoke(new AudioSpectrumSnapshot(bars, isSilent));
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        // Audio endpoint may change (e.g. headphones plugged/unplugged); restart lazily if not paused.
        StopCapture();
        if (!_isPaused)
        {
            Task.Delay(1200).ContinueWith(_ =>
            {
                if (!_isPaused)
                {
                    Start();
                }
            });
        }
    }

    private void StopCapture()
    {
        _frameTimer.Stop();
        if (_capture is not null)
        {
            _capture.DataAvailable -= OnAudioDataAvailable;
            _capture.RecordingStopped -= OnRecordingStopped;
            try { _capture.StopRecording(); } catch { }
            _capture.Dispose();
            _capture = null;
        }
    }

    public void Dispose()
    {
        _isPaused = true;
        StopCapture();
        _frameTimer.Dispose();
    }
}
