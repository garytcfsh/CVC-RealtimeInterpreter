using System.Buffers.Binary;

namespace CVC.RealtimeInterpreter.Core.Audio;

public enum SpeechTurnAction
{
    Continue,
    Commit,
    ClearSilence
}

/// <summary>Client phrase boundaries for 24 kHz mono PCM16; no audio retention.</summary>
public sealed class SpeechTurnDetector(int maximumSamples = 96000, int pauseSamples = 12000,
    bool preferQuietBoundary = false)
{
    private const int PreferredBoundaryWindow = 60000;
    private const int PreferredPauseSamples = 4800;
    private int bufferedSamples;
    private int quietSamples;
    private int relativeQuietSamples;
    private bool heardSpeech;
    private double recentPeak;

    public bool HasUncommittedSpeech => heardSpeech && bufferedSamples >= 2400;

    public SpeechTurnAction Observe(ReadOnlySpan<byte> pcm)
    {
        if (pcm.Length % 2 != 0)
        {
            throw new ArgumentException("PCM16 packets must contain whole samples.", nameof(pcm));
        }

        int samples = pcm.Length / 2;
        double energy = 0;
        for (int offset = 0; offset < pcm.Length; offset += 2)
        {
            double sample = BinaryPrimitives.ReadInt16LittleEndian(pcm[offset..]) / 32768d;
            energy += sample * sample;
        }

        double level = samples == 0 ? 0 : Math.Sqrt(energy / samples);
        bool speech = level >= 0.006;
        bufferedSamples += samples;
        heardSpeech |= speech;
        quietSamples = speech ? 0 : quietSamples + samples;
        bool nearQuietBoundary = false;
        if (preferQuietBoundary)
        {
            recentPeak = Math.Max(level, recentPeak * Math.Pow(0.5, samples / 36000d));
            relativeQuietSamples = level < recentPeak * 0.1 ? relativeQuietSamples + samples : 0;
            nearQuietBoundary = bufferedSamples >= maximumSamples - PreferredBoundaryWindow &&
                relativeQuietSamples >= PreferredPauseSamples;
        }

        if (heardSpeech && (quietSamples >= pauseSamples || bufferedSamples >= maximumSamples || nearQuietBoundary))
        {
            Reset();
            return SpeechTurnAction.Commit;
        }

        if (!heardSpeech && bufferedSamples >= 24000)
        {
            Reset();
            return SpeechTurnAction.ClearSilence;
        }

        return SpeechTurnAction.Continue;
    }

    public void Reset()
    {
        bufferedSamples = 0;
        quietSamples = 0;
        relativeQuietSamples = 0;
        heardSpeech = false;
        recentPeak = 0;
    }
}
