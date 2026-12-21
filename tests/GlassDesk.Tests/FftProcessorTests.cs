using GlassDesk.Core.Utils;
using Xunit;

namespace GlassDesk.Tests;

public class FftProcessorTests
{
    [Fact]
    public void Process_SilenceInputReturnsSilentAndZeroBars()
    {
        var fft = new FftProcessor(fftSize: 512, barCount: 24, sampleRate: 48000);
        var silence = new float[512];

        var (bars, isSilent) = fft.Process(silence);

        Assert.True(isSilent);
        Assert.Equal(24, bars.Length);
        Assert.All(bars, b => Assert.Equal(0f, b));
    }

    [Fact]
    public void Process_SineWaveProducesNonZeroEnergy()
    {
        var fft = new FftProcessor(fftSize: 1024, barCount: 24, sampleRate: 48000);
        var samples = new float[1024];
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = 0.5f * MathF.Sin(2f * MathF.PI * 1000f * i / 48000f);
        }

        var (bars, isSilent) = fft.Process(samples);

        Assert.False(isSilent);
        Assert.Contains(bars, b => b > 0.1f);
        Assert.All(bars, b => Assert.InRange(b, 0f, 1f));
    }
}
