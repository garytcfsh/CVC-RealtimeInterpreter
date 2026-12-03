using CVC.RealtimeInterpreter.Core.Audio;
using CVC.RealtimeInterpreter.Core.Transcripts;
using Xunit;

namespace CVC.RealtimeInterpreter.Core.Tests;

public sealed class SpeechTextProgressTests
{
    [Fact]
    public void Preserves_text_and_keeps_contractions_and_hyphenated_words_whole()
    {
        const string text = "  “I'm here,” don't worry—it's well-known.\nWelcome!  ";
        SpeechTextProgress progress = new(text);
        Assert.Equal(text, string.Concat(progress.Words.Select(word => word.Text)));
        Assert.Equal(7, progress.Words.Count);
        Assert.Contains(progress.Words, word => word.Text.Contains("don't", StringComparison.Ordinal));
        Assert.Contains(progress.Words, word => word.Text.Contains("well-known", StringComparison.Ordinal));
    }

    [Fact]
    public void Highlights_a_phrase_while_completing_individual_words()
    {
        SpeechTextProgress progress = new("May the peace of God be with you today.");
        progress.Advance(new(TimeSpan.Zero, TimeSpan.FromSeconds(10), []));
        Assert.InRange(progress.Words.Count(word => word.IsCurrentPhrase), 2, 6);
        Assert.DoesNotContain(progress.Words, word => word.IsCompleted);

        progress.Advance(new(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(10), []));
        Assert.Contains(progress.Words, word => word.IsCompleted);
        Assert.Contains(progress.Words, word => !word.IsCompleted);
        Assert.Single(progress.Words.Where(word => word.IsCurrentPhrase).Select(word => word.Phrase).Distinct());
    }

    [Fact]
    public void Groups_long_unpunctuated_text_without_a_trailing_single_word_phrase()
    {
        SpeechTextProgress progress = new("one two three four five six seven eight nine ten eleven twelve thirteen");
        Assert.All(progress.Words.GroupBy(word => word.Phrase), phrase => Assert.InRange(phrase.Count(), 2, 6));
    }

    [Fact]
    public void Muted_words_continue_progress_and_remain_struck_after_unmute()
    {
        SpeechTextProgress progress = new("one two six ten");
        TimeSpan duration = TimeSpan.FromSeconds(4);
        AudioMutedRange[] muted = [new(TimeSpan.FromSeconds(1.2), TimeSpan.FromSeconds(1.4))];
        progress.Advance(new(TimeSpan.FromSeconds(1.5), duration, muted));
        Assert.True(progress.Words[0].IsCompleted);
        Assert.False(progress.Words[0].IsMuted);
        Assert.True(progress.Words[1].IsMuted);
        Assert.False(progress.Words[2].IsMuted);

        progress.Advance(new(duration, duration, muted));
        Assert.All(progress.Words, word => Assert.True(word.IsCompleted));
        Assert.True(progress.Words[1].IsMuted);
        Assert.DoesNotContain(progress.Words, word => word.IsCurrentPhrase);
    }

    [Fact]
    public void Future_buffered_mute_does_not_mark_unplayed_words()
    {
        SpeechTextProgress progress = new("one two six ten");
        progress.Advance(new(TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(4),
            [new(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4))]));
        Assert.DoesNotContain(progress.Words, word => word.IsMuted);
    }

    [Fact]
    public void Finishing_on_stop_preserves_history_and_rejects_late_progress()
    {
        SpeechTextProgress progress = new("one two six ten");
        progress.Advance(new(TimeSpan.FromSeconds(1.5), TimeSpan.FromSeconds(4),
            [new(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1.5))]));
        progress.Finish();
        SpeechWordProgress[] stopped = progress.Words.ToArray();
        progress.Advance(new(TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(4), []));
        Assert.Equal(stopped, progress.Words);
        Assert.DoesNotContain(progress.Words, word => word.IsCurrentPhrase);
        Assert.True(progress.Words[0].IsCompleted);
        Assert.True(progress.Words[1].IsMuted);
        Assert.False(progress.Words[2].IsCompleted);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" … \n ")]
    public void Empty_or_punctuation_only_text_has_no_artificial_words(string text)
    {
        SpeechTextProgress progress = new(text);
        progress.Advance(new(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), []));
        Assert.Empty(progress.Words);
        Assert.Equal(text, progress.Text);
    }

    [Fact]
    public void Zero_duration_and_repeated_updates_do_not_emit_spurious_changes()
    {
        SpeechTextProgress progress = new("one two");
        int changed = 0;
        progress.Changed += () => changed++;
        progress.Advance(new(TimeSpan.Zero, TimeSpan.Zero, []));
        Assert.Equal(0, changed);
        progress.Advance(new(TimeSpan.Zero, TimeSpan.FromSeconds(2), []));
        progress.Advance(new(TimeSpan.Zero, TimeSpan.FromSeconds(2), []));
        Assert.Equal(1, changed);
    }
}
