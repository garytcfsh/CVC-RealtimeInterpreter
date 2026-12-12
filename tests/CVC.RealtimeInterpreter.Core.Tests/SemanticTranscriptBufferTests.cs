using System.Threading.Channels;
using CVC.RealtimeInterpreter.Core.Providers;
using CVC.RealtimeInterpreter.Core.Transcripts;
using Xunit;

namespace CVC.RealtimeInterpreter.Core.Tests;

public sealed class SemanticTranscriptBufferTests
{
    [Fact]
    public async Task Moving_the_audio_boundary_does_not_change_two_complete_sentences()
    {
        const string first = "在世上等候的日子，我們滿了從他而來的平安。";
        const string second = "我們也當彼此相愛。";
        string stream = first + second;
        for (int split = 1; split < stream.Length; split++)
        {
            var results = await CollectAsync([
                new(Guid.NewGuid(), 1, stream[..split], true, null, 1),
                new(Guid.NewGuid(), 1, stream[split..], true, null, 2)]);

            Assert.Equal([first, second], results.Where(item => item.IsFinal).Select(item => item.Text));
        }
    }

    [Theory]
    [InlineData("這些詩班剛才帶給我們", "我們的這一首詩歌提醒我們。", "這些詩班剛才帶給我們的這一首詩歌提醒我們。")]
    [InlineData("是主把祂的愛", "帶給我們。", "是主把祂的愛帶給我們。")]
    [InlineData("神愛我們。", "我們的心在此就顯明了。", "神愛我們的心在此就顯明了。")]
    [InlineData("神將祂的靈賜給我們，從此就知", "知道我們是住在他里面。", "神將祂的靈賜給我們，從此就知道我們是住在他里面。")]
    [InlineData("我們在世上等候的日子，我們滿了平安，所以我們感謝。", "謝主的恩。", "我們在世上等候的日子，我們滿了平安，所以我們感謝主的恩。")]
    [InlineData("我今天想跟弟兄姐妹來談的，我們能夠在愛神的愛中活出。", "活出生命來。", "我今天想跟弟兄姐妹來談的，我們能夠在愛神的愛中活出生命來。")]
    [InlineData("是從祂", "祂帶給我們的一切的豐富。", "是從祂帶給我們的一切的豐富。")]
    [InlineData("跟弟兄", "兄姐妹來思想。", "跟弟兄姐妹來思想。")]
    [InlineData("我們是住在", "在他裡面。", "我們是住在他裡面。")]
    [InlineData("我們在世上。", "如何彼此相愛？", "我們在世上如何彼此相愛？")]
    [InlineData("你可以坦然。", "無懼地面對審判。", "你可以坦然無懼地面對審判。")]
    [InlineData("神愛我們的心。", "在此就顯明了。", "神愛我們的心在此就顯明了。")]
    [InlineData("神既是這樣愛我們。", "也當彼此相愛。", "神既是這樣愛我們也當彼此相愛。")]
    [InlineData("在禰的殿中歌頌讚美敬拜。", "拜你。", "在禰的殿中歌頌讚美敬拜你。")]
    [InlineData("是給弟兄姊妹", "姐妹的提醒。", "是給弟兄姊妹的提醒。")]
    [InlineData("讀的時候請弟兄姊妹。", "特別的注意到他所提到的幾個愛。", "讀的時候請弟兄姊妹特別的注意到他所提到的幾個愛。")]
    [InlineData("到殿中歌頌讚美你。", "敬拜你。", "到殿中歌頌讚美你敬拜你。")]
    [InlineData("讀的時候請弟兄姐妹特別的注意。", "到他所提到的幾個愛。", "讀的時候請弟兄姐妹特別的注意到他所提到的幾個愛。")]
    [InlineData("請注意他所提到的。", "幾個愛。", "請注意他所提到的幾個愛。")]
    [InlineData("他也住在我們裡。", "面。", "他也住在我們裡面。")]
    public async Task Sermon_phrase_seams_join_without_repeating_the_overlap(string first, string next, string expected)
    {
        List<TranscriptionUpdate> results = await CollectAsync([
            new(Guid.NewGuid(), 1, first, true, null, 1),
            new(Guid.NewGuid(), 1, next, true, null, 2)]);

        Assert.Equal(expected, Assert.Single(results, item => item.IsFinal).Text);
    }

    [Theory]
    [InlineData("讀的時候請弟兄姊妹。特別注意他提到的幾個愛。", "讀的時候請弟兄姊妹特別注意他提到的幾個愛。")]
    [InlineData("他並沒有再請弟兄姊妹。後來他自己讀。", "他並沒有再請弟兄姊妹。|後來他自己讀。")]
    public async Task Request_punctuation_depends_on_the_words_on_both_sides(string text, string expected)
    {
        var results = await CollectAsync([new(Guid.NewGuid(), 1, text, true, null)]);
        Assert.Equal(expected.Split('|'), results.Where(item => item.IsFinal).Select(item => item.Text));
    }

    [Fact]
    public async Task Future_partial_does_not_split_adjacent_final_phrases()
    {
        List<TranscriptionUpdate> results = await CollectAsync([
            new(Guid.NewGuid(), 1, "我們能夠把", true, null, 1),
            new(Guid.NewGuid(), 1, "還未定稿", false, null, 3),
            new(Guid.NewGuid(), 1, "神的愛活出來。", true, null, 2)]);

        Assert.Equal("我們能夠把神的愛活出來。", Assert.Single(results, item => item.IsFinal).Text);
    }

    [Fact]
    public async Task A_preview_that_arrived_before_its_predecessor_is_retracted_when_joined()
    {
        Guid later = Guid.NewGuid();
        List<TranscriptionUpdate> results = await CollectAsync([
            new(later, 1, "神的愛", false, null, 2),
            new(Guid.NewGuid(), 1, "我們能夠把", true, null, 1),
            new(later, 2, "神的愛活出來。", true, null, 2)]);

        Assert.Contains(results, item => item.SegmentId == later && item.IsFinal && item.Text.Length == 0);
        Assert.Equal("我們能夠把神的愛活出來。", results[^1].Text);
    }

    [Fact]
    public async Task Overlap_after_a_complete_sentence_keeps_boundary_and_removes_the_echo()
    {
        List<TranscriptionUpdate> results = await CollectAsync([
            new(Guid.NewGuid(), 1, "我們滿了從他而來的平安。", true, null, 1),
            new(Guid.NewGuid(), 1, "平安所以我們感謝主的恩。", true, null, 2)]);

        Assert.Equal(["我們滿了從他而來的平安。", "所以我們感謝主的恩。"],
            results.Where(item => item.IsFinal).Select(item => item.Text));
    }

    [Fact]
    public async Task Short_echo_before_a_topic_reset_is_removed_without_joining_sentences()
    {
        List<TranscriptionUpdate> results = await CollectAsync([
            new(Guid.NewGuid(), 1, "這一首詩歌提醒我們。", true, null, 1),
            new(Guid.NewGuid(), 1, "給我們那麼我們先來讀經。", true, null, 2)]);

        Assert.Equal(["這一首詩歌提醒我們。", "那麼我們先來讀經。"],
            results.Where(item => item.IsFinal).Select(item => item.Text));
    }

    [Fact]
    public async Task Repeated_prayer_seam_recovers_the_object_before_starting_the_next_sentence()
    {
        List<TranscriptionUpdate> results = await CollectAsync([
            new(Guid.NewGuid(), 1, "到殿中歌頌讚美敬拜。", true, null, 1),
            new(Guid.NewGuid(), 1, "禮拜你感謝主你將愛賜給我們。", true, null, 2)]);

        Assert.Equal(["到殿中歌頌讚美敬拜你", "感謝主你將愛賜給我們。"],
            results.Where(item => item.IsFinal).Select(item => item.Text));
    }

    [Theory]
    [InlineData("禮拜你感謝主")]
    [InlineData("禮拜  感謝主")]
    public async Task Prayer_ending_keeps_its_boundary_when_the_next_phrase_echoes_the_whole_ending(string next)
    {
        var results = await CollectAsync([
            new(Guid.NewGuid(), 1, "到殿中歌頌讚美敬拜你。", true, null, 1),
            new(Guid.NewGuid(), 1, next + "你將愛帶到我們的裡面。", true, null, 2)]);

        Assert.Equal(["到殿中歌頌讚美敬拜你。", "感謝主你將愛帶到我們的裡面。"],
            results.Where(item => item.IsFinal).Select(item => item.Text));
    }

    [Theory]
    [InlineData("靠主耶穌的名阿們我今天想跟弟兄姊妹來談的", "靠主耶穌的名阿們", "我今天想跟弟兄姊妹來談的")]
    [InlineData("所以我們特別的留心一下親愛的弟兄啊，我們應當彼此相愛。", "所以我們特別的留心一下", "親愛的弟兄啊，我們應當彼此相愛。")]
    [InlineData("我們在審判的日子可以坦然無懼所以這是約翰講的一段話。", "我們在審判的日子可以坦然無懼", "所以這是約翰講的一段話。")]
    [InlineData("今天是將臨期第一個主日將臨期第一個主日是盼望。", "今天是將臨期第一個主日", "將臨期第一個主日是盼望。")]
    [InlineData("我們一起來禱告：天父我們感謝你。", "我們一起來禱告：", "天父我們感謝你。")]
    [InlineData("這是我們從神所受的命令：我們一起來禱告：", "這是我們從神所受的命令：", "我們一起來禱告：")]
    [InlineData("Amen，我今天想跟弟兄姊妹來談的", "Amen，", "我今天想跟弟兄姊妹來談的")]
    [InlineData("AMEN, 我今天想跟弟兄姊妹來談的", "AMEN,", "我今天想跟弟兄姊妹來談的")]
    public async Task Prayer_and_scripture_transitions_split_without_recognizer_punctuation(
        string text, string first, string second)
    {
        List<TranscriptionUpdate> results = await CollectAsync([new(Guid.NewGuid(), 1, text, true, null, 1)]);

        Assert.Equal([first, second], results.Where(item => item.IsFinal).Select(item => item.Text));
    }

    [Fact]
    public async Task Discourse_marker_does_not_cut_an_open_condition()
    {
        const string text = "如果我們在日常生活中持續彼此相愛，那麼我們就能彼此扶持。";
        var results = await CollectAsync([new(Guid.NewGuid(), 1, text, true, null)]);
        Assert.Equal(text, Assert.Single(results, item => item.IsFinal).Text);
    }

    [Theory]
    [InlineData("所以我們特別的留心一下。", "親愛的弟兄啊，我們應當彼此相愛。")]
    [InlineData("我們應當彼此相愛。", "我們應當彼此相愛。")]
    [InlineData("祂愛我們。", "我們應當彼此相愛。")]
    public async Task Full_sentences_and_complete_repetitions_keep_their_boundaries(string first, string next)
    {
        List<TranscriptionUpdate> results = await CollectAsync([
            new(Guid.NewGuid(), 1, first, true, null, 1),
            new(Guid.NewGuid(), 1, next, true, null, 2)]);

        Assert.Equal([first, next], results.Where(item => item.IsFinal).Select(item => item.Text));
    }

    [Fact]
    public async Task Question_finalizes_before_its_answer_and_the_answer_joins_the_next_phrase()
    {
        List<TranscriptionUpdate> results = await CollectAsync([
            new(Guid.NewGuid(), 1, "為什麼？因為", true, null, 1),
            new(Guid.NewGuid(), 1, "約翰要我們回到", true, null, 2)]);

        TranscriptionUpdate[] finals = results.Where(item => item.IsFinal).ToArray();
        Assert.Equal(["為什麼？", "因為約翰要我們回到"], finals.Select(item => item.Text));
        Assert.NotEqual(finals[0].SegmentId, finals[1].SegmentId);
    }

    [Fact]
    public async Task Attribution_starts_a_new_sentence_after_a_completed_clause_without_punctuation()
    {
        List<TranscriptionUpdate> results = await CollectAsync([
            new(Guid.NewGuid(), 1, "愛是從", true, null, 1),
            new(Guid.NewGuid(), 1, "那一個信來的他說神愛我們的心", true, null, 2),
            new(Guid.NewGuid(), 1, "我們也知道也信。", true, null, 3)]);

        Assert.Equal(["愛是從那一個信來的", "他說神愛我們的心我們也知道也信。"],
            results.Where(item => item.IsFinal).Select(item => item.Text));
    }

    [Fact]
    public async Task Adjacent_phrases_share_identity_and_finalize_only_at_sentence_end()
    {
        TranscriptionUpdate first = new(Guid.NewGuid(), 2, "神愛我們的心，我們", true, null, 1);
        TranscriptionUpdate second = new(Guid.NewGuid(), 1, "也知道，也信。", true, null, 2);
        List<TranscriptionUpdate> results = await CollectAsync([first, second]);

        Assert.Equal(3, results.Count);
        Assert.False(results[0].IsFinal);
        Assert.True(results[^1].IsFinal);
        Assert.Equal(first.SegmentId, results[^1].SegmentId);
        Assert.Equal(1, results[^1].SourceOrder);
        Assert.Equal("神愛我們的心，我們也知道，也信。", results[^1].Text);
        Assert.True(results[^1].Revision > results[0].Revision);
    }

    [Theory]
    [InlineData("為什麼？")]
    [InlineData("Complete!")]
    [InlineData("下一段；")]
    public async Task Terminal_punctuation_commits_without_waiting(string text)
    {
        List<TranscriptionUpdate> results = await CollectAsync([new(Guid.NewGuid(), 1, text, true, null)]);
        Assert.True(Assert.Single(results).IsFinal);
    }

    [Fact]
    public async Task Long_unfinished_line_is_not_committed_at_the_old_character_limit()
    {
        List<TranscriptionUpdate> results = await CollectAsync([
            new(Guid.NewGuid(), 1, new string('信', 120), true, null)]);
        Assert.False(results[0].IsFinal);
        Assert.True(results[^1].IsFinal);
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
        channel.Writer.TryWrite(new(Guid.NewGuid(), 1, "前一句完成了。", true, null));
        Assert.True(await reader.MoveNextAsync());
        Assert.False(reader.Current.IsFinal);
        await Task.Delay(150);
        channel.Writer.TryWrite(new(Guid.NewGuid(), 1, "下一段", true, null));
        Assert.True(await reader.MoveNextAsync());
        Assert.True(reader.Current.IsFinal);
        Assert.Equal("前一句完成了。", reader.Current.Text);
        channel.Writer.TryComplete();
    }

    [Fact]
    public async Task A_complete_sentence_can_finalize_when_no_speech_follows()
    {
        Channel<TranscriptionUpdate> channel = Channel.CreateUnbounded<TranscriptionUpdate>();
        await using var reader = SemanticTranscriptBuffer.ReadAsync(channel.Reader.ReadAllAsync(),
            TimeSpan.FromMilliseconds(30)).GetAsyncEnumerator();
        channel.Writer.TryWrite(new(Guid.NewGuid(), 1, "前一句完成了。", true, null));
        Assert.True(await reader.MoveNextAsync());
        Assert.True(await reader.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.True(reader.Current.IsFinal);
        channel.Writer.TryComplete();
    }

    [Fact]
    public async Task Unfinished_sentence_crosses_silence_and_audio_chunks_without_finalizing()
    {
        Channel<TranscriptionUpdate> channel = Channel.CreateUnbounded<TranscriptionUpdate>();
        await using var reader = SemanticTranscriptBuffer.ReadAsync(channel.Reader.ReadAllAsync(),
            TimeSpan.FromMilliseconds(20)).GetAsyncEnumerator();
        Guid first = Guid.NewGuid();
        channel.Writer.TryWrite(new(first, 1, "所以我們可以把。", true, null, 1));
        Assert.True(await reader.MoveNextAsync());
        Task<bool> waiting = reader.MoveNextAsync().AsTask();
        await Task.Delay(60);
        Assert.False(waiting.IsCompleted);
        channel.Writer.TryWrite(new(Guid.NewGuid(), 1, "", true, null, 2));
        channel.Writer.TryWrite(new(Guid.NewGuid(), 1, "神的愛活出來。", true, null, 3));
        channel.Writer.TryComplete();
        Assert.True(await waiting);
        Assert.False(reader.Current.IsFinal);
        Assert.True(await reader.MoveNextAsync());
        Assert.True(reader.Current.IsFinal);
        Assert.Equal(first, reader.Current.SegmentId);
        Assert.Equal("所以我們可以把神的愛活出來。", reader.Current.Text);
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
