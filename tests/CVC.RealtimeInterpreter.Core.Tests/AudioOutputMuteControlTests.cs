using CVC.RealtimeInterpreter.Core.Audio;
using Xunit;

namespace CVC.RealtimeInterpreter.Core.Tests;

public sealed class AudioOutputMuteControlTests
{
    [Theory]
    [InlineData(AudioSampleEncoding.Pcm, 8, 128)]
    [InlineData(AudioSampleEncoding.Pcm, 16, 0)]
    [InlineData(AudioSampleEncoding.Pcm, 24, 0)]
    [InlineData(AudioSampleEncoding.Pcm, 32, 0)]
    [InlineData(AudioSampleEncoding.Float, 32, 0)]
    [InlineData(AudioSampleEncoding.Float, 64, 0)]
    public void Muting_replaces_samples_with_format_correct_silence_and_release_restores_subsequent_audio(
        AudioSampleEncoding encoding, int bits, byte silence)
    {
        AudioOutputMuteControl control = new();
        AudioInputFormat format = new(48000, 1, bits, encoding);
        byte[] original = Enumerable.Repeat((byte)42, bits / 8 * 4).ToArray();
        byte[] samples = original.ToArray();
        control.Apply(samples, format);
        Assert.Equal(original, samples);

        control.IsMuted = true;
        control.Apply(samples, format);
        Assert.All(samples, sample => Assert.Equal(silence, sample));

        control.IsMuted = false;
        byte[] nextSamples = original.ToArray();
        control.Apply(nextSamples, format);
        Assert.Equal(original, nextSamples);
    }
}
