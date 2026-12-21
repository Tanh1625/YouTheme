namespace GlassDesk.Core.Utils;

/// <summary>
/// Lightweight in-place Radix-2 FFT processor converting PCM samples into smoothed logarithmic spectrum bars.
/// </summary>
public sealed class FftProcessor
{
    private readonly int _fftSize;
    private readonly int _barCount;
    private readonly float[] _window;
    private readonly float[] _real;
    private readonly float[] _imag;
    private readonly float[] _smoothedBars;
    private readonly int[] _binStarts;
    private readonly int[] _binEnds;

    public FftProcessor(int fftSize = 1024, int barCount = 24, int sampleRate = 48000)
    {
        if ((fftSize & (fftSize - 1)) != 0 || fftSize < 64)
        {
            throw new ArgumentException("FFT size must be a power of two >= 64.", nameof(fftSize));
        }

        _fftSize = fftSize;
        _barCount = barCount;
        _window = new float[fftSize];
        _real = new float[fftSize];
        _imag = new float[fftSize];
        _smoothedBars = new float[barCount];
        _binStarts = new int[barCount];
        _binEnds = new int[barCount];

        for (int i = 0; i < fftSize; i++)
        {
            _window[i] = 0.5f * (1.0f - MathF.Cos(2.0f * MathF.PI * i / (fftSize - 1)));
        }

        ConfigureFrequencyBands(sampleRate);
    }

    public void ConfigureFrequencyBands(int sampleRate)
    {
        float minFreq = 45f;
        float maxFreq = MathF.Min(16000f, sampleRate * 0.45f);
        float binHz = (float)sampleRate / _fftSize;
        int maxBin = (_fftSize / 2) - 1;

        for (int b = 0; b < _barCount; b++)
        {
            float f0 = minFreq * MathF.Pow(maxFreq / minFreq, (float)b / _barCount);
            float f1 = minFreq * MathF.Pow(maxFreq / minFreq, (float)(b + 1) / _barCount);

            int start = Math.Clamp((int)MathF.Floor(f0 / binHz), 1, maxBin);
            int end = Math.Clamp((int)MathF.Ceiling(f1 / binHz), start, maxBin);
            _binStarts[b] = start;
            _binEnds[b] = end;
        }
    }

    /// <summary>
    /// Computes normalized [0..1] bar heights and reports whether the frame is silent.
    /// </summary>
    public (float[] Bars, bool IsSilent) Process(ReadOnlySpan<float> monoSamples)
    {
        float peak = 0f;
        int copyCount = Math.Min(monoSamples.Length, _fftSize);

        for (int i = 0; i < _fftSize; i++)
        {
            float s = i < copyCount ? monoSamples[i] : 0f;
            float abs = MathF.Abs(s);
            if (abs > peak)
            {
                peak = abs;
            }

            _real[i] = s * _window[i];
            _imag[i] = 0f;
        }

        if (peak < 0.0005f)
        {
            bool allDecayed = true;
            for (int b = 0; b < _barCount; b++)
            {
                _smoothedBars[b] *= 0.72f;
                if (_smoothedBars[b] < 0.01f)
                {
                    _smoothedBars[b] = 0f;
                }
                else
                {
                    allDecayed = false;
                }
            }

            return ((float[])_smoothedBars.Clone(), allDecayed);
        }

        PerformRadix2Fft(_real, _imag);

        for (int b = 0; b < _barCount; b++)
        {
            float sum = 0f;
            int count = 0;
            for (int bin = _binStarts[b]; bin <= _binEnds[b]; bin++)
            {
                float mag = MathF.Sqrt((_real[bin] * _real[bin]) + (_imag[bin] * _imag[bin])) / (_fftSize * 0.25f);
                sum += mag;
                count++;
            }

            float avg = count > 0 ? sum / count : 0f;
            float dbNormalized = Math.Clamp((MathF.Log10(1f + (avg * 28f)) / 1.45f), 0f, 1f);

            // Fast attack, smooth decay.
            if (dbNormalized > _smoothedBars[b])
            {
                _smoothedBars[b] = (_smoothedBars[b] * 0.35f) + (dbNormalized * 0.65f);
            }
            else
            {
                _smoothedBars[b] = (_smoothedBars[b] * 0.78f) + (dbNormalized * 0.22f);
            }
        }

        return ((float[])_smoothedBars.Clone(), false);
    }

    private static void PerformRadix2Fft(float[] real, float[] imag)
    {
        int n = real.Length;
        int j = 0;
        for (int i = 0; i < n; i++)
        {
            if (i < j)
            {
                (real[i], real[j]) = (real[j], real[i]);
                (imag[i], imag[j]) = (imag[j], imag[i]);
            }

            int m = n >> 1;
            while (m >= 1 && j >= m)
            {
                j -= m;
                m >>= 1;
            }
            j += m;
        }

        for (int step = 2; step <= n; step <<= 1)
        {
            int half = step >> 1;
            float angleStep = -2.0f * MathF.PI / step;
            for (int group = 0; group < n; group += step)
            {
                for (int k = 0; k < half; k++)
                {
                    float angle = k * angleStep;
                    float cos = MathF.Cos(angle);
                    float sin = MathF.Sin(angle);

                    int even = group + k;
                    int odd = even + half;

                    float tReal = (cos * real[odd]) - (sin * imag[odd]);
                    float tImag = (sin * real[odd]) + (cos * imag[odd]);

                    real[odd] = real[even] - tReal;
                    imag[odd] = imag[even] - tImag;
                    real[even] += tReal;
                    imag[even] += tImag;
                }
            }
        }
    }
}
