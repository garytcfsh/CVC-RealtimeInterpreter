namespace CVC.RealtimeInterpreter.Core.Audio;

/// <summary>Silences playback samples without pausing or discarding the playback timeline.</summary>
public sealed class AudioOutputMuteControl : IAudioOutputMuteControl
{
    private int muted;

    public bool IsMuted
    {
        get => Volatile.Read(ref muted) != 0;
        set => Volatile.Write(ref muted, value ? 1 : 0);
    }

    public bool Apply(Span<byte> samples, AudioInputFormat format)
    {
        bool silenced = IsMuted;
        if (silenced)
        {
            samples.Fill(format.Encoding == AudioSampleEncoding.Pcm && format.BitsPerSample == 8
                ? (byte)128 : (byte)0);
        }

        return silenced;
    }
}
