using System.Buffers.Binary;

namespace CVC.RealtimeInterpreter.Core.Audio;

public enum SpeechTurnAction
{
    Continue,
    Commit,
    ClearSilence
}

/// <summary>Client phrase boundaries for 24 kHz mono PCM16; no audio retention.</summary>
public sealed class SpeechTurnDetector
{
    private int bufferedSamples;
    private int quietSamples;
    private bool heardSpeech;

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

        bool speech = samples > 0 && Math.Sqrt(energy / samples) >= 0.006;
        bufferedSamples += samples;
        heardSpeech |= speech;
        quietSamples = speech ? 0 : quietSamples + samples;
        if (heardSpeech && (quietSamples >= 12000 || bufferedSamples >= 96000))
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
        heardSpeech = false;
    }
}
