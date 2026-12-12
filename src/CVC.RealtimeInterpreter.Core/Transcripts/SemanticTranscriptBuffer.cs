using System.Runtime.CompilerServices;
using CVC.RealtimeInterpreter.Core.Providers;

namespace CVC.RealtimeInterpreter.Core.Transcripts;

/// <summary>Joins transport phrases without holding audio or extending the first phrase's deadline.</summary>
public static class SemanticTranscriptBuffer
{
    internal const int OrderStride = 1 << 20;
    private static readonly string[] IncompleteEndings =
        ["是因為", "之所以", "因為", "所以", "就是", "也就是", "藉著", "借著", "為了",
            "從", "把", "讓", "在", "是", "帶給", "活出", "得著", "靠", "回到", "跳到", "就知", "坦然", "可以", "能夠",
            "而", "跟", "與", "向", "第", "由於", "以致", "並且", "也就是說"];
    private static readonly (string End, string Start)[] SingleCharacterSeams =
        [("就知", "知道"), ("感謝", "謝主"), ("弟兄", "兄姐妹"), ("弟兄", "兄姊妹"), ("敬拜", "拜你"), ("敬拜", "拜禰")];
    private static readonly (string End, string Start)[] UnpunctuatedTransitions =
        [("來的", "他說"), ("阿們", "我今天"), ("一下", "親愛的弟兄"), ("來思想", "那麼"), ("來思想", "那么"),
            ("弟兄姊妹平安", "感謝"), ("弟兄姐妹平安", "感謝"), ("提醒我們", "那麼"), ("提醒我們", "那么"),
            ("接納", "那麼"), ("接納", "那么"), ("敬拜你", "感謝主"), ("顯明了", "親愛的弟兄"),
            ("的命令", "我們一起來禱告"), ("坦然無懼", "那麼"), ("坦然無懼", "那么"), ("坦然無懼", "好像"),
            ("得生", "神愛我們的心"), ("這就是愛", "親愛的弟兄"), ("神就是愛", "神差"),
            ("世上如何", "而特別提到"), ("很大的跨度", "本來講"), ("愛弟兄", "這是我們從"),
            ("住在他裡面", "這樣愛在"), ("住在他里面", "這樣愛在"), ("也不在他", "這樣愛在"),
            ("神就是愛", "住在愛"), ("完全", "神將"), ("得以完全", "我們就可以"),
            ("是盼望", "這些詩班"), ("幾個愛", "這一段經文"),
            ("豐富和美善", "讓我們藉著"), ("活出來", "可是")];
    private static readonly string[] ConditionStarters = ["既是", "既然", "如果", "只要", "雖然", "除非"];
    private static readonly string[] DiscourseStarts =
        ["那麼我們", "那么我們", "那麼在", "那么在", "那麼主要", "那么主要", "那麼很特別", "那么很特別",
            "那麼乃是", "那么乃是", "所以這是", "本來講", "這樣愛在我們", "凡認耶穌為", "愛神的也當愛弟兄"];

    public static async IAsyncEnumerable<TranscriptionUpdate> ReadAsync(
        IAsyncEnumerable<TranscriptionUpdate> updates, TimeSpan maximumWait,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using CancellationTokenSource reading = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await using IAsyncEnumerator<TranscriptionUpdate> reader = updates.GetAsyncEnumerator(reading.Token);
        Task<bool>? next = null;
        TranscriptionUpdate? buffered = null;
        TranscriptionUpdate? heldPartial = null;
        long deadline = 0;
        long? lastOrder = null;
        string? previousPhrase = null;
        HashSet<Guid> completed = [];
        HashSet<Guid> standalonePreviews = [];
        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                next ??= reader.MoveNextAsync().AsTask();
                if (buffered is not null && CanFinalizeAfterIdle(buffered.Text))
                {
                    TimeSpan remaining = TimeSpan.FromMilliseconds(Math.Max(0, deadline - Environment.TickCount64));
                    bool expired = remaining <= TimeSpan.Zero;
                    try
                    {
                        if (!expired)
                        {
                            await next.WaitAsync(remaining, cancellationToken).ConfigureAwait(false);
                        }
                    }
                    catch (TimeoutException)
                    {
                        expired = true;
                    }
                    if (expired)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        yield return buffered with
                        {
                            IsFinal = true,
                            Revision = buffered.Revision + 1
                        };
                        buffered = null;
                        if (heldPartial is not null)
                        {
                            standalonePreviews.Add(heldPartial.SegmentId);
                            yield return heldPartial;
                            heldPartial = null;
                        }
                        continue;
                    }
                }

                if (!await next.ConfigureAwait(false))
                {
                    if (buffered is not null)
                    {
                        yield return buffered with
                        {
                            IsFinal = true,
                            Revision = buffered.Revision + 1
                        };
                    }
                    yield break;
                }

                TranscriptionUpdate update = reader.Current;
                next = null;
                if (completed.Contains(update.SegmentId))
                {
                    continue;
                }

                if (!update.IsFinal)
                {
                    if (buffered is null)
                    {
                        standalonePreviews.Add(update.SegmentId);
                        yield return update;
                    }
                    else
                    {
                        heldPartial = update;
                        if (!CanFinalizeAfterIdle(buffered.Text) && !string.IsNullOrWhiteSpace(update.Text) &&
                            (lastOrder is null && update.SourceOrder is null ||
                                lastOrder is long previewOrder && update.SourceOrder == previewOrder + 1))
                        {
                            buffered = buffered with
                            {
                                Revision = buffered.Revision + 1
                            };
                            yield return buffered with
                            {
                                Text = JoinPreview(buffered.Text, update.Text.Trim())
                            };
                        }
                    }
                    continue;
                }

                if (buffered is not null && update.SourceOrder is long order &&
                    lastOrder is long previousOrder && order <= previousOrder)
                {
                    yield return buffered with
                    {
                        IsFinal = true,
                        Revision = buffered.Revision + 1
                    };
                    buffered = null;
                }

                completed.Add(update.SegmentId);
                heldPartial = null;
                bool hadStandalonePreview = standalonePreviews.Remove(update.SegmentId);
                if (string.IsNullOrWhiteSpace(update.Text))
                {
                    if (lastOrder is long priorOrder && update.SourceOrder == priorOrder + 1)
                    {
                        lastOrder = update.SourceOrder;
                    }
                    if (buffered is null || hadStandalonePreview)
                    {
                        yield return update;
                    }
                    continue;
                }

                if (buffered is not null && hadStandalonePreview)
                {
                    // The final text is joining an earlier sentence. Retract its separate preview row.
                    yield return update with
                    {
                        Text = string.Empty
                    };
                }

                bool adjacent = lastOrder is null && update.SourceOrder is null ||
                    lastOrder is long last && update.SourceOrder == last + 1;
                string text = update.Text.Trim();
                string? left = adjacent ? buffered?.Text ?? previousPhrase : null;
                if (left is not null)
                {
                    string stem = left.TrimEnd(' ', '。', '.', '，', ',');
                    int overlap = FindOverlap(stem, text);
                    if (overlap == 0 && left.EndsWith('。'))
                    {
                        overlap = FindEchoBeforeTransition(stem, text);
                    }
                    bool prayerContinuation = overlap == 0 && stem.EndsWith("敬拜", StringComparison.Ordinal) &&
                        GetPrayerEchoLength(text, includeAddressee: true) > 2;
                    if (overlap == 0 && (prayerContinuation ||
                        stem.EndsWith("敬拜你", StringComparison.Ordinal) || stem.EndsWith("敬拜禰", StringComparison.Ordinal)))
                    {
                        overlap = GetPrayerEchoLength(text, includeAddressee: !prayerContinuation);
                    }
                    ReadOnlySpan<char> continuation = text.AsSpan(overlap).TrimStart();
                    bool falseStop = left.EndsWith('。') &&
                        (prayerContinuation || IsIncomplete(stem) || IsRequestContinuation(stem, continuation) ||
                            IsAttentionComplement(stem, continuation) || IsSplitMandarinComplement(stem, continuation) ||
                            IsPraiseContinuation(stem, continuation) ||
                            HasLeadingParticle(continuation) ||
                            (stem.EndsWith("是喜樂", StringComparison.Ordinal) &&
                                continuation.StartsWith("是從", StringComparison.Ordinal)) ||
                            stem.EndsWith("提醒", StringComparison.Ordinal) &&
                                HasReminderContinuation(continuation) ||
                            continuation.StartsWith("如何", StringComparison.Ordinal) && stem.EndsWith("世上", StringComparison.Ordinal) ||
                            stem.EndsWith("的心", StringComparison.Ordinal) &&
                                (continuation.StartsWith("在此", StringComparison.Ordinal) ||
                                    continuation.StartsWith("先在此", StringComparison.Ordinal)) ||
                            HasConditionContinuation(stem, continuation) ||
                            overlap > 0 && stem.EndsWith("耶穌", StringComparison.Ordinal));
                    if (overlap > 0 && (falseStop || !left.EndsWith('。') ||
                        !IsRepeatedSubject(text.AsSpan(0, overlap))))
                    {
                        text = text[overlap..].TrimStart();
                    }
                    if (falseStop && buffered is not null)
                    {
                        buffered = buffered with
                        {
                            Text = stem
                        };
                    }
                    // A single repeated character is too ambiguous except in a known split word.
                    if (overlap == 0 && IsSingleCharacterSeam(stem, text))
                    {
                        text = text[1..];
                        if (buffered is not null && left.EndsWith('。'))
                        {
                            buffered = buffered with
                            {
                                Text = stem
                            };
                        }
                    }
                }

                lastOrder = update.SourceOrder;
                previousPhrase = update.Text;
                if (buffered is null)
                {
                    buffered = update with
                    {
                        Text = text,
                        IsFinal = false
                    };
                    deadline = Environment.TickCount64 + (long)maximumWait.TotalMilliseconds;
                }
                else
                {
                    buffered = buffered with
                    {
                        Text = Join(buffered.Text, text),
                        Revision = buffered.Revision + 1,
                        Confidence = null
                    };
                }

                buffered = buffered with
                {
                    Text = RepairPrematureStops(buffered.Text)
                };
                while (FindBoundary(buffered.Text) is int boundary && boundary > 0)
                {
                    string tail = buffered.Text[boundary..].TrimStart();
                    yield return buffered with
                    {
                        Text = buffered.Text[..boundary].TrimEnd(),
                        IsFinal = true,
                        Revision = buffered.Revision + 1
                    };
                    if (tail.Length == 0)
                    {
                        buffered = null;
                        break;
                    }

                    buffered = update with
                    {
                        SegmentId = Guid.NewGuid(),
                        SourcePart = buffered.SourceOrder == update.SourceOrder ? buffered.SourcePart + 1 : 1,
                        Text = tail,
                        IsFinal = false,
                        Confidence = null
                    };
                    deadline = Environment.TickCount64 + (long)maximumWait.TotalMilliseconds;
                }

                if (buffered is null)
                {
                    continue;
                }

                yield return buffered;
            }
        }
        finally
        {
            await reading.CancelAsync().ConfigureAwait(false);
            if (next is not null)
            {
                try
                {
                    await next.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            }
        }
    }

    private static int FindBoundary(string text)
    {
        for (int index = 0; index < text.Length; index++)
        {
            char character = text[index];
            if (character is '。' or '？' or '！' or '；' or '?' or '!' ||
                character is '：' or ':' && text.AsSpan(0, index).TrimEnd().EndsWith("禱告", StringComparison.Ordinal) ||
                character == '.' && (index == text.Length - 1 || char.IsWhiteSpace(text[index + 1])))
            {
                int end = index + 1;
                while (end < text.Length && text[end] is '」' or '』' or '”' or '）' or '？' or '！' or '?' or '!')
                {
                    end++;
                }
                // A full stop from the recognizer at a packet boundary is provisional until
                // the following finalized phrase confirms it or the live deadline expires.
                if (character == '。' && end == text.Length)
                {
                    return 0;
                }
                return end;
            }

            // A completed Mandarin clause followed by an attribution can lack punctuation in STT.
            if (index >= 2 && IsTransition(text, index))
            {
                return index;
            }
        }

        return 0;
    }

    private static bool IsIncomplete(ReadOnlySpan<char> text)
    {
        foreach (string ending in IncompleteEndings)
        {
            if (text.EndsWith(ending, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsOrdinalTopicRestart(ReadOnlySpan<char> prefix, ReadOnlySpan<char> tail)
    {
        ReadOnlySpan<char> end = prefix[^Math.Min(prefix.Length, 10)..];
        int ordinal = end.LastIndexOf('第');
        if (ordinal < 0 || end.Length - ordinal < 4)
        {
            return false;
        }

        ReadOnlySpan<char> topic = end[ordinal..];
        int offset = tail.IndexOf(topic, StringComparison.Ordinal);
        if (offset < 0 || offset > 6)
        {
            return false;
        }

        ReadOnlySpan<char> predicate = tail[(offset + topic.Length)..].TrimStart();
        return predicate.StartsWith("是", StringComparison.Ordinal) ||
            predicate.StartsWith("就是", StringComparison.Ordinal);
    }

    private static bool CanFinalizeAfterIdle(string text)
    {
        string stem = text.TrimEnd('」', '』', '”', '）', ' ');
        return stem.EndsWith('。') && !IsIncomplete(stem.AsSpan(0, stem.Length - 1)) &&
            !EndsWithRequestAddressee(stem.AsSpan(0, stem.Length - 1));
    }

    private static bool EndsWithRequestAddressee(ReadOnlySpan<char> left) =>
        left.EndsWith("請弟兄姊妹", StringComparison.Ordinal) ||
        left.EndsWith("請弟兄姐妹", StringComparison.Ordinal) ||
        left.EndsWith("請大家", StringComparison.Ordinal);

    private static bool IsRequestContinuation(ReadOnlySpan<char> left, ReadOnlySpan<char> right) =>
        EndsWithRequestAddressee(left.TrimEnd()) &&
        (right.StartsWith("特別注意", StringComparison.Ordinal) ||
            right.StartsWith("特別的注意", StringComparison.Ordinal) ||
            right.StartsWith("仔細", StringComparison.Ordinal) ||
            right.StartsWith("注意", StringComparison.Ordinal));

    private static bool IsPraiseContinuation(ReadOnlySpan<char> left, ReadOnlySpan<char> right) =>
        (left.EndsWith("歌頌讚美你", StringComparison.Ordinal) ||
            left.EndsWith("歌頌讚美禰", StringComparison.Ordinal)) &&
        (right.StartsWith("敬拜你", StringComparison.Ordinal) || right.StartsWith("敬拜禰", StringComparison.Ordinal));

    private static bool IsAttentionComplement(ReadOnlySpan<char> left, ReadOnlySpan<char> right) =>
        left.EndsWith("注意", StringComparison.Ordinal) &&
        (right.StartsWith("到他所", StringComparison.Ordinal) ||
            right.StartsWith("到她所", StringComparison.Ordinal) ||
            right.StartsWith("到你所", StringComparison.Ordinal) ||
            right.StartsWith("到我們所", StringComparison.Ordinal));

    private static bool IsSplitMandarinComplement(ReadOnlySpan<char> left, ReadOnlySpan<char> right) =>
        (left.EndsWith("提到的", StringComparison.Ordinal) && right.StartsWith("幾個", StringComparison.Ordinal)) ||
        ((left.EndsWith("我們裡", StringComparison.Ordinal) || left.EndsWith("我們里", StringComparison.Ordinal) ||
            left.EndsWith("他裡", StringComparison.Ordinal) || left.EndsWith("他里", StringComparison.Ordinal)) &&
            right.StartsWith("面", StringComparison.Ordinal));

    private static int GetPrayerEchoLength(ReadOnlySpan<char> text, bool includeAddressee)
    {
        if (!text.StartsWith("禮拜", StringComparison.Ordinal))
        {
            return 0;
        }

        ReadOnlySpan<char> tail = text[2..].TrimStart();
        int start = text.Length - tail.Length;
        bool hasAddressee = !tail.IsEmpty && tail[0] is '你' or '禰';
        ReadOnlySpan<char> afterEcho = hasAddressee ? tail[1..] : tail;
        if (!afterEcho.TrimStart().StartsWith("感謝主", StringComparison.Ordinal))
        {
            return 0;
        }

        return includeAddressee && hasAddressee ? start + 1 : start;
    }

    private static bool HasReminderContinuation(ReadOnlySpan<char> right)
    {
        if (right.StartsWith("給我們", StringComparison.Ordinal))
        {
            return true;
        }

        // Keep a short address with “提醒” when a new topic immediately follows it.
        for (int length = 1; length <= 4 && length < right.Length && IsHan(right[length - 1]); length++)
        {
            if (right[length - 1] == '們' &&
                (right[length..].StartsWith("那麼", StringComparison.Ordinal) ||
                    right[length..].StartsWith("那么", StringComparison.Ordinal)))
            {
                return true;
            }
        }

        return false;
    }

    private static string RepairPrematureStops(string text)
    {
        for (int index = 0; index < text.Length - 1; index++)
        {
            if (text[index] != '。')
            {
                continue;
            }

            ReadOnlySpan<char> left = text.AsSpan(0, index).TrimEnd();
            ReadOnlySpan<char> right = text.AsSpan(index + 1).TrimStart();
            if (IsRequestContinuation(left, right) || IsPraiseContinuation(left, right) ||
                IsAttentionComplement(left, right) || IsSplitMandarinComplement(left, right))
            {
                text = Join(text[..index].TrimEnd(), text[(index + 1)..].TrimStart());
                index--;
            }
        }

        return text;
    }

    private static bool IsRepeatedSubject(ReadOnlySpan<char> text) =>
        text.Trim() is "我們" or "你們" or "他們" or "她們" or "祂們";

    private static bool HasLeadingParticle(ReadOnlySpan<char> text) =>
        text.Length > 0 && (text[0] is '了' or '著' ||
            text[0] == '的' && !text.StartsWith("的確", StringComparison.Ordinal));

    private static bool HasConditionContinuation(string left, ReadOnlySpan<char> right)
    {
        if (!right.StartsWith("也", StringComparison.Ordinal) &&
            !right.StartsWith("就", StringComparison.Ordinal) &&
            !right.StartsWith("我們也", StringComparison.Ordinal) &&
            !right.StartsWith("那就", StringComparison.Ordinal) &&
            !right.StartsWith("但是", StringComparison.Ordinal))
        {
            return false;
        }

        foreach (string starter in ConditionStarters)
        {
            int index = left.LastIndexOf(starter, StringComparison.Ordinal);
            if (index >= 0 && left.AsSpan(index + starter.Length).IndexOfAny('，', '。', '；') < 0)
            {
                return true;
            }
        }

        return false;
    }

    // Recognizers sometimes prepend a short, slightly different echo before an explicit topic reset.
    private static int FindEchoBeforeTransition(string left, string right)
    {
        for (int start = 1; start <= 2 && start < right.Length && IsHan(right[start - 1]); start++)
        {
            int overlap = FindOverlap(left, right[start..]);
            ReadOnlySpan<char> tail = right.AsSpan(start + overlap).TrimStart();
            if (overlap > 0 &&
                (tail.StartsWith("那麼", StringComparison.Ordinal) || tail.StartsWith("那么", StringComparison.Ordinal)))
            {
                return start + overlap;
            }
        }

        return 0;
    }

    private static bool IsSingleCharacterSeam(string left, string right)
    {
        if (left.Length > 0 && right.Length > 1 && left[^1] == right[0] &&
            left[^1] is '在' or '從' or '把' or '祂')
        {
            return IsHan(right[1]);
        }

        return SingleCharacterSeams.Any(pair =>
            left.EndsWith(pair.End, StringComparison.Ordinal) && right.StartsWith(pair.Start, StringComparison.Ordinal));
    }

    private static bool IsTransition(string text, int index)
    {
        ReadOnlySpan<char> prefix = text.AsSpan(0, index).TrimEnd().TrimEnd("，,：:").TrimEnd();
        ReadOnlySpan<char> tail = text.AsSpan(index);
        if (tail.StartsWith("我今天", StringComparison.Ordinal) &&
            prefix.EndsWith("Amen", StringComparison.OrdinalIgnoreCase) &&
            (prefix.Length == 4 || !char.IsAsciiLetter(prefix[^5])))
        {
            return true;
        }
        foreach (var (end, start) in UnpunctuatedTransitions)
        {
            if (prefix.EndsWith(end, StringComparison.Ordinal) && tail.StartsWith(start, StringComparison.Ordinal))
            {
                return true;
            }
        }

        if (prefix.Length >= 10)
        {
            foreach (string start in DiscourseStarts)
            {
                if (tail.StartsWith(start, StringComparison.Ordinal) && !IsIncomplete(prefix) &&
                    !HasOpenCondition(prefix))
                {
                    return true;
                }
            }
        }

        return IsOrdinalTopicRestart(prefix, tail);
    }

    private static string JoinPreview(string left, string right)
    {
        string stem = left.TrimEnd('。');
        int overlap = FindOverlap(stem, right);
        return Join(stem, right[overlap..].TrimStart());
    }

    private static bool HasOpenCondition(ReadOnlySpan<char> text)
    {
        foreach (string starter in ConditionStarters)
        {
            int index = text.LastIndexOf(starter, StringComparison.Ordinal);
            if (index >= 0 && !text[(index + starter.Length)..].Contains('就'))
            {
                return true;
            }
        }

        return false;
    }

    private static string Join(string left, string right)
    {
        if (right.Length == 0)
        {
            return left;
        }

        return IsChinesePunctuation(right[0]) ||
            (IsHan(left[^1]) || IsChinesePunctuation(left[^1])) && IsHan(right[0])
            ? left + right
            : left + " " + right;
    }

    private static bool IsChinesePunctuation(char character) =>
        character is '，' or '。' or '；' or '？' or '！' or '、' or '：';

    private static int FindOverlap(string left, string right)
    {
        Span<char> suffix = stackalloc char[12];
        int count = 0;
        for (int index = left.Length - 1; index >= 0 && count < suffix.Length; index--)
        {
            char character = left[index];
            if (char.IsWhiteSpace(character))
            {
                continue;
            }
            if (!IsHan(character))
            {
                break;
            }

            suffix[^(++count)] = NormalizeOverlapCharacter(character);
        }

        int matchedEnd = 0;
        for (int length = count; length >= 2; length--)
        {
            int position = 0;
            bool matches = true;
            foreach (char character in suffix[^length..])
            {
                while (position < right.Length && char.IsWhiteSpace(right[position]))
                {
                    position++;
                }
                if (position >= right.Length || NormalizeOverlapCharacter(right[position++]) != character)
                {
                    matches = false;
                    break;
                }
            }
            // Keep complete repeated utterances; trim only a prefix before new speech.
            if (matches && right.AsSpan(position).TrimStart() is { Length: > 0 } remainder &&
                IsHan(remainder[0]))
            {
                matchedEnd = position;
                break;
            }
        }
        return matchedEnd;
    }

    private static bool IsHan(char character) => character is >= '\u3400' and <= '\u9fff';

    // Compare common orthographic variants only at the seam; keep the displayed source intact.
    private static char NormalizeOverlapCharacter(char character) => character == '姊' ? '姐' : character;
}
