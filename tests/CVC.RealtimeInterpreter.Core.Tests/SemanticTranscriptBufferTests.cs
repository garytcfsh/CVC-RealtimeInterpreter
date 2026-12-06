using System.Threading.Channels;
using CVC.RealtimeInterpreter.Core.Providers;
using CVC.RealtimeInterpreter.Core.Transcripts;
using Xunit;

namespace CVC.RealtimeInterpreter.Core.Tests;

public sealed class SemanticTranscriptBufferTests
{
    [Fact]
    public async Task Question_finalizes_before_its_answer_and_the_answer_joins_the_next_phrase()
    {
        List<TranscriptionUpdate> results = await CollectAsync([
            new(Guid.NewGuid(), 1, "為什麼？因為", true, null, 1),
            new(Guid.NewGuid(), 1, "約翰要我們回到", true, null, 2)]);

        TranscriptionUpdate[] finals = results.Where(item => item.IsFinal).ToArray();
        Assert.Equal(["為什麼？", "因為 約翰要我們回到"], finals.Select(item => item.Text));
        Assert.NotEqual(finals[0].SegmentId, finals[1].SegmentId);
    }

    [Fact]
    public async Task Attribution_starts_a_new_sentence_after_a_completed_clause_without_punctuation()
    {
        List<TranscriptionUpdate> results = await CollectAsync([
            new(Guid.NewGuid(), 1, "愛是從", true, null, 1),
            new(Guid.NewGuid(), 1, "那一個信來的他說神愛我們的心", true, null, 2),
            new(Guid.NewGuid(), 1, "我們也知道也信。", true, null, 3)]);

        Assert.Equal(["愛是從 那一個信來的", "他說神愛我們的心 我們也知道也信。"],
            results.Where(item => item.IsFinal).Select(item => item.Text));
    }

    [Fact]
    public async Task Adjacent_phrases_share_identity_and_finalize_only_at_sentence_end()
    {
        TranscriptionUpdate first = new(Guid.NewGuid(), 2, "神愛我們的心，我們", true, null, 1);
        TranscriptionUpdate second = new(Guid.NewGuid(), 1, "也知道，也信。", true, null, 2);
        List<TranscriptionUpdate> results = await CollectAsync([first, second]);

        Assert.Equal(2, results.Count);
        Assert.False(results[0].IsFinal);
        Assert.True(results[1].IsFinal);
        Assert.Equal(first.SegmentId, results[1].SegmentId);
        Assert.Equal(1, results[1].SourceOrder);
        Assert.Equal("神愛我們的心，我們 也知道，也信。", results[1].Text);
        Assert.True(results[1].Revision > results[0].Revision);
    }

    [Theory]
    [InlineData("完整句。")]
    [InlineData("為什麼？")]
    [InlineData("Complete!")]
    [InlineData("下一段；")]
    public async Task Terminal_punctuation_commits_without_waiting(string text)
    {
        List<TranscriptionUpdate> results = await CollectAsync([new(Guid.NewGuid(), 1, text, true, null)]);
        Assert.True(Assert.Single(results).IsFinal);
    }

    [Fact]
    public async Task Character_limit_commits_even_without_punctuation()
    {
        List<TranscriptionUpdate> results = await CollectAsync([
            new(Guid.NewGuid(), 1, new string('信', 120), true, null)]);
        Assert.True(Assert.Single(results).IsFinal);
    }

    [Fact]
    public async Task Completion_flushes_final_recognition_but_does_not_promote_unfinished_recognition()
    {
        Guid next = Guid.NewGuid();
        List<TranscriptionUpdate> results = await CollectAsync([
            new(Guid.NewGuid(), 1, "因著信", true, null),
            new(next, 1, "尚未完成", false, null)]);
        Assert.Equal("因著信", results[^1].Text);
        Assert.True(results[^1].IsFinal);
        Assert.DoesNotContain(results, item => item.SegmentId == next && item.IsFinal);
    }

    [Fact]
    public async Task Deadline_flushes_without_new_updates_and_does_not_reset_for_more_phrases()
    {
        Channel<TranscriptionUpdate> channel = Channel.CreateUnbounded<TranscriptionUpdate>();
        await using var reader = SemanticTranscriptBuffer.ReadAsync(channel.Reader.ReadAllAsync(),
            TimeSpan.FromMilliseconds(120)).GetAsyncEnumerator();
        channel.Writer.TryWrite(new(Guid.NewGuid(), 1, "因為", true, null));
        Assert.True(await reader.MoveNextAsync());
        Assert.False(reader.Current.IsFinal);
        await Task.Delay(150);
        channel.Writer.TryWrite(new(Guid.NewGuid(), 1, "下一段", true, null));
        Assert.True(await reader.MoveNextAsync());
        Assert.True(reader.Current.IsFinal);
        Assert.Equal("因為", reader.Current.Text);
        channel.Writer.TryComplete();
    }

    [Fact]
    public async Task Waiting_without_any_following_audio_has_a_bounded_deadline()
    {
        Channel<TranscriptionUpdate> channel = Channel.CreateUnbounded<TranscriptionUpdate>();
        await using var reader = SemanticTranscriptBuffer.ReadAsync(channel.Reader.ReadAllAsync(),
            TimeSpan.FromMilliseconds(30)).GetAsyncEnumerator();
        channel.Writer.TryWrite(new(Guid.NewGuid(), 1, "我們", true, null));
        Assert.True(await reader.MoveNextAsync());
        Assert.True(await reader.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.True(reader.Current.IsFinal);
        channel.Writer.TryComplete();
    }

    [Fact]
    public async Task Reordered_source_phrases_are_not_joined()
    {
        Guid later = Guid.NewGuid();
        Guid earlier = Guid.NewGuid();
        List<TranscriptionUpdate> results = await CollectAsync([
            new(later, 1, "第二段", true, null, 2),
            new(earlier, 1, "第一段", true, null, 1)]);
        TranscriptionUpdate[] finals = results.Where(item => item.IsFinal).ToArray();
        Assert.Equal(2, finals.Length);
        Assert.Equal(later, finals[0].SegmentId);
        Assert.Equal(earlier, finals[1].SegmentId);
    }

    [Fact]
    public async Task Empty_final_retracts_a_partial_without_erasing_buffered_text()
    {
        Guid empty = Guid.NewGuid();
        List<TranscriptionUpdate> results = await CollectAsync([
            new(Guid.NewGuid(), 1, "保留文字", true, null),
            new(empty, 1, "暫定", false, null),
            new(empty, 2, "", true, null)]);
        Assert.Equal("保留文字", results[^1].Text);
        Assert.True(results[^1].IsFinal);
        Assert.DoesNotContain(results, item => item.SegmentId == empty);

        results = await CollectAsync([new(empty, 1, "暫定", false, null), new(empty, 2, "", true, null)]);
        Assert.Equal("", results[^1].Text);
        Assert.True(results[^1].IsFinal);
    }

    [Fact]
    public async Task Cancellation_does_not_finalize_buffered_text()
    {
        Channel<TranscriptionUpdate> channel = Channel.CreateUnbounded<TranscriptionUpdate>();
        using CancellationTokenSource cancellation = new();
        await using var reader = SemanticTranscriptBuffer.ReadAsync(channel.Reader.ReadAllAsync(),
            TimeSpan.FromSeconds(10), cancellation.Token).GetAsyncEnumerator();
        channel.Writer.TryWrite(new(Guid.NewGuid(), 1, "等待中", true, null));
        Assert.True(await reader.MoveNextAsync());
        Task<bool> waiting = reader.MoveNextAsync().AsTask();
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
    }

    [Fact]
    public async Task Network_failure_does_not_finalize_buffered_text()
    {
        Channel<TranscriptionUpdate> channel = Channel.CreateUnbounded<TranscriptionUpdate>();
        await using var reader = SemanticTranscriptBuffer.ReadAsync(channel.Reader.ReadAllAsync(),
            TimeSpan.FromSeconds(10)).GetAsyncEnumerator();
        channel.Writer.TryWrite(new(Guid.NewGuid(), 1, "等待中", true, null));
        Assert.True(await reader.MoveNextAsync());
        channel.Writer.TryComplete(new IOException("Synthetic network failure"));
        await Assert.ThrowsAsync<IOException>(() => reader.MoveNextAsync().AsTask());
    }

    private static async Task<List<TranscriptionUpdate>> CollectAsync(TranscriptionUpdate[] updates)
    {
        Channel<TranscriptionUpdate> channel = Channel.CreateUnbounded<TranscriptionUpdate>();
        foreach (TranscriptionUpdate update in updates)
        {
            channel.Writer.TryWrite(update);
        }
        channel.Writer.TryComplete();
        List<TranscriptionUpdate> results = [];
        await foreach (TranscriptionUpdate update in SemanticTranscriptBuffer.ReadAsync(
            channel.Reader.ReadAllAsync(), TimeSpan.FromSeconds(2)))
        {
            results.Add(update);
        }
        return results;
    }
}
