using System.Runtime.CompilerServices;
using CVC.RealtimeInterpreter.Core.Providers;

namespace CVC.RealtimeInterpreter.Core.Transcripts;

/// <summary>Joins transport phrases without holding audio or extending the first phrase's deadline.</summary>
public static class SemanticTranscriptBuffer
{
    internal const int OrderStride = 1 << 20;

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
        HashSet<Guid> completed = [];
        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                next ??= reader.MoveNextAsync().AsTask();
                if (buffered is not null)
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

                bool discontinuity = buffered is not null && update.SourceOrder is long order &&
                    lastOrder is long previousOrder && order != previousOrder + 1;
                if (discontinuity)
                {
                    yield return buffered! with
                    {
                        IsFinal = true,
                        Revision = buffered!.Revision + 1
                    };
                    buffered = null;
                    heldPartial = null;
                }

                if (!update.IsFinal)
                {
                    if (buffered is null)
                    {
                        yield return update;
                    }
                    else
                    {
                        heldPartial = update;
                    }
                    continue;
                }

                completed.Add(update.SegmentId);
                heldPartial = null;
                if (string.IsNullOrWhiteSpace(update.Text))
                {
                    if (buffered is null)
                    {
                        yield return update;
                    }
                    continue;
                }

                lastOrder = update.SourceOrder;
                if (buffered is null)
                {
                    buffered = update with
                    {
                        IsFinal = false
                    };
                    deadline = Environment.TickCount64 + (long)maximumWait.TotalMilliseconds;
                }
                else
                {
                    buffered = buffered with
                    {
                        Text = buffered.Text.TrimEnd() + " " + update.Text.TrimStart(),
                        Revision = buffered.Revision + 1,
                        Confidence = null
                    };
                }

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
                }

                if (buffered is null)
                {
                    continue;
                }

                if (maximumWait <= TimeSpan.Zero || buffered.Text.Length >= 120)
                {
                    yield return buffered with
                    {
                        IsFinal = true,
                        Revision = buffered.Revision + 1
                    };
                    buffered = null;
                }
                else
                {
                    yield return buffered;
                }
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
                character == '.' && (index == text.Length - 1 || char.IsWhiteSpace(text[index + 1])))
            {
                int end = index + 1;
                while (end < text.Length && text[end] is '」' or '』' or '”' or '）' or '？' or '！' or '?' or '!')
                {
                    end++;
                }
                return end;
            }

            // A completed Mandarin clause followed by an attribution can lack punctuation in STT.
            if (index >= 2 && text.AsSpan(index).StartsWith("他說", StringComparison.Ordinal) &&
                text.AsSpan(0, index).TrimEnd().EndsWith("來的", StringComparison.Ordinal))
            {
                return index;
            }
        }

        return 0;
    }
}
