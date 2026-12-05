using System.Text;

namespace CVC.RealtimeInterpreter.Core.Transcripts;

public static class PlainTextTranscriptExporter
{
    public static string Format(IEnumerable<TranscriptSegment> segments)
    {
        StringBuilder text = new();
        foreach (TranscriptSegment segment in segments.Where(item => item.IsFinal && !string.IsNullOrWhiteSpace(item.Mandarin)).OrderBy(item => item.Sequence))
        {
            text.AppendLine((segment.MandarinLowConfidence ? "[Low confidence] " : string.Empty) + segment.Mandarin.Trim());
            if (segment.IsTranslationFinal && !string.IsNullOrWhiteSpace(segment.English))
            {
                text.AppendLine((segment.EnglishLowConfidence ? "[Low confidence] " : string.Empty) + segment.English.Trim());
            }

            text.AppendLine();
        }

        return text.ToString();
    }
}
