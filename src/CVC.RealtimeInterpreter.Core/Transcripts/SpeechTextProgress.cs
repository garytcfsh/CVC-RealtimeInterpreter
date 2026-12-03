using System.Text.RegularExpressions;
using CVC.RealtimeInterpreter.Core.Audio;

namespace CVC.RealtimeInterpreter.Core.Transcripts;

public sealed record SpeechWordProgress(string Text, int Phrase, bool IsCompleted, bool IsMuted, bool IsCurrentPhrase);

/// <summary>
/// Estimates word boundaries from text weights and the audio duration; these are not forced-alignment timestamps.
/// Muting any played portion of a word marks that whole word. Updates belong to the owning presentation thread.
/// </summary>
public sealed partial class SpeechTextProgress
{
    private readonly double[] ends;
    private double position;
    private bool finished;

    public SpeechTextProgress(string text)
    {
        Text = text;
        Match[] matches = WordPattern().Matches(text).Cast<Match>().ToArray();
        List<SpeechWordProgress> words = [];
        List<double> weights = [];
        int phrase = 0;
        int phraseWords = 0;
        for (int index = 0; index < matches.Length; index++)
        {
            Match match = matches[index];
            int start = index == 0 ? 0 : match.Index;
            int end = index + 1 == matches.Length ? text.Length : matches[index + 1].Index;
            string wordText = text[start..end];
            if (phraseWords >= 2 && IsPhraseStarter(match.Value))
            {
                phrase++;
                phraseWords = 0;
            }

            words.Add(new(wordText, phrase, false, false, false));
            // Short words still take time; punctuation contributes a pause to the estimate.
            weights.Add(Math.Max(2, match.Length) + (wordText.Any(character => ",;:.!?—".Contains(character)) ? 2 : 0));
            phraseWords++;
            if (phraseWords >= 6 || wordText.Any(character => ",;:.!?—\n".Contains(character)))
            {
                phrase++;
                phraseWords = 0;
            }
        }

        // Avoid a final one-word phrase caused only by the six-word limit.
        if (words.Count >= 3 && words[^1].Phrase != words[^2].Phrase &&
            words[^2].Phrase == words[^3].Phrase && !words[^2].Text.Any(character => ",;:.!?—\n".Contains(character)))
        {
            words[^2] = words[^2] with
            {
                Phrase = words[^1].Phrase
            };
        }

        Words = words.ToArray();
        double total = weights.Sum();
        double accumulated = 0;
        ends = weights.Select(weight => (accumulated += weight) / total).ToArray();
    }

    public string Text
    {
        get;
    }
    public IReadOnlyList<SpeechWordProgress> Words
    {
        get; private set;
    }
    public event Action? Changed;

    public void Advance(AudioPlaybackProgress playback)
    {
        if (finished || playback.Duration <= TimeSpan.Zero || Words.Count == 0)
        {
            return;
        }

        position = Math.Max(position, Math.Clamp(playback.Position.TotalSeconds / playback.Duration.TotalSeconds, 0, 1));
        int current = Array.FindIndex(ends, end => end > position);
        int currentPhrase = current >= 0 ? Words[current].Phrase : -1;
        SpeechWordProgress[] next = new SpeechWordProgress[Words.Count];
        for (int index = 0; index < Words.Count; index++)
        {
            double start = index == 0 ? 0 : ends[index - 1];
            double playedEnd = Math.Min(ends[index], position);
            bool muted = playedEnd > start && playback.MutedRanges.Any(range =>
                range.Start.TotalSeconds / playback.Duration.TotalSeconds < playedEnd &&
                range.End.TotalSeconds / playback.Duration.TotalSeconds > start);
            next[index] = Words[index] with
            {
                IsCompleted = position >= ends[index],
                IsMuted = Words[index].IsMuted || muted,
                IsCurrentPhrase = Words[index].Phrase == currentPhrase
            };
        }

        SetWords(next);
    }

    public void Finish()
    {
        finished = true;
        SetWords(Words.Select(word => word with { IsCurrentPhrase = false }).ToArray());
    }

    private void SetWords(IReadOnlyList<SpeechWordProgress> next)
    {
        if (!Words.SequenceEqual(next))
        {
            Words = next;
            Changed?.Invoke();
        }
    }

    private static bool IsPhraseStarter(string word) => word.ToLowerInvariant() is
        "and" or "but" or "or" or "with" or "without" or "because" or "when" or "while" or "through";

    [GeneratedRegex(@"[\p{L}\p{N}]+(?:['’\-][\p{L}\p{N}]+)*")]
    private static partial Regex WordPattern();
}
