namespace CVC.RealtimeInterpreter.Core.Audio;

/// <summary>Tracks source-buffer mute decisions independently from the output device's read-ahead.</summary>
public sealed class AudioPlaybackTimeline(int bytesPerSecond, TimeSpan duration)
{
    private readonly object sync = new();
    private readonly List<AudioMutedRange> muted = [];
    private long bytesRead;
    private TimeSpan lastPosition;

    public void RecordSamples(int count, bool isMuted)
    {
        if (count <= 0)
        {
            return;
        }

        lock (sync)
        {
            TimeSpan start = TimeSpan.FromSeconds(bytesRead / (double)bytesPerSecond);
            bytesRead += count;
            TimeSpan end = TimeSpan.FromSeconds(bytesRead / (double)bytesPerSecond);
            if (isMuted)
            {
                if (muted.Count > 0 && muted[^1].End == start)
                {
                    muted[^1] = muted[^1] with
                    {
                        End = end
                    };
                }
                else
                {
                    muted.Add(new(start, end));
                }
            }
        }
    }

    public AudioPlaybackProgress Read(TimeSpan devicePosition)
    {
        lock (sync)
        {
            TimeSpan consumed = TimeSpan.FromSeconds(bytesRead / (double)bytesPerSecond);
            TimeSpan position = TimeSpan.FromTicks(Math.Clamp(devicePosition.Ticks, lastPosition.Ticks,
                Math.Max(lastPosition.Ticks, Math.Min(duration.Ticks, consumed.Ticks))));
            lastPosition = position;
            AudioMutedRange[] playedMuted = muted.Where(range => range.Start < position)
                .Select(range => range with { End = range.End < position ? range.End : position }).ToArray();
            return new(position, duration, playedMuted);
        }
    }
}
