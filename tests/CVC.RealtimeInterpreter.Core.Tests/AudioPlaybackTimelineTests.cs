using CVC.RealtimeInterpreter.Core.Audio;
using Xunit;

namespace CVC.RealtimeInterpreter.Core.Tests;

public sealed class AudioPlaybackTimelineTests
{
    [Fact]
    public void Reports_only_played_muted_samples_even_when_source_reads_ahead()
    {
        AudioPlaybackTimeline timeline = new(48000, TimeSpan.FromSeconds(4));
        timeline.RecordSamples(48000, false);
        timeline.RecordSamples(48000, true);
        timeline.RecordSamples(48000, true);
        timeline.RecordSamples(48000, false);

        Assert.Empty(timeline.Read(TimeSpan.FromSeconds(0.5)).MutedRanges);
        AudioPlaybackProgress duringMute = timeline.Read(TimeSpan.FromSeconds(2));
        Assert.Equal(new AudioMutedRange(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)), Assert.Single(duringMute.MutedRanges));
        AudioPlaybackProgress complete = timeline.Read(TimeSpan.FromSeconds(4));
        Assert.Equal(new AudioMutedRange(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3)), Assert.Single(complete.MutedRanges));
        Assert.Equal(TimeSpan.FromSeconds(4), complete.Position);
    }

    [Fact]
    public void Keeps_separate_mute_holds_and_does_not_rewind_when_device_clock_resets()
    {
        AudioPlaybackTimeline timeline = new(100, TimeSpan.FromSeconds(4));
        timeline.RecordSamples(100, true);
        timeline.RecordSamples(100, false);
        timeline.RecordSamples(100, true);
        Assert.Equal(2, timeline.Read(TimeSpan.FromSeconds(3)).MutedRanges.Count);
        Assert.Equal(TimeSpan.FromSeconds(3), timeline.Read(TimeSpan.Zero).Position);
    }

    [Fact]
    public void Never_claims_more_audio_than_was_consumed_or_the_wav_duration()
    {
        AudioPlaybackTimeline timeline = new(100, TimeSpan.FromSeconds(2));
        timeline.RecordSamples(100, false);
        Assert.Equal(TimeSpan.FromSeconds(1), timeline.Read(TimeSpan.FromSeconds(10)).Position);
        timeline.RecordSamples(200, true);
        AudioPlaybackProgress complete = timeline.Read(TimeSpan.FromSeconds(10));
        Assert.Equal(TimeSpan.FromSeconds(2), complete.Position);
        Assert.Equal(TimeSpan.FromSeconds(2), Assert.Single(complete.MutedRanges).End);
    }
}
