using CVC.RealtimeInterpreter.Core.Transcripts;
using Xunit;

namespace CVC.RealtimeInterpreter.Core.Tests;

public class PlainTextTranscriptExporterTests
{
    [Fact]
    public void Exports_final_pairs_in_order_without_partial_text()
    {
        TranscriptSegment first = new(Guid.NewGuid(), 1, 1, "中文", "English", true, IsTranslationFinal: true);
        TranscriptSegment second = new(Guid.NewGuid(), 2, 1, "下一句", "partial", true);
        TranscriptSegment partial = new(Guid.NewGuid(), 3, 1, "未完成", "", false);

        Assert.Equal($"中文{Environment.NewLine}English{Environment.NewLine}{Environment.NewLine}下一句{Environment.NewLine}{Environment.NewLine}",
            PlainTextTranscriptExporter.Format([second, partial, first]));
    }

    [Fact]
    public void Marks_reported_low_confidence_and_handles_empty_history()
    {
        TranscriptSegment segment = new(Guid.NewGuid(), 1, 1, "中文", "English", true,
            MandarinLowConfidence: true, EnglishLowConfidence: true, IsTranslationFinal: true);

        Assert.Equal($"[Low confidence] 中文{Environment.NewLine}[Low confidence] English{Environment.NewLine}{Environment.NewLine}",
            PlainTextTranscriptExporter.Format([segment]));
        Assert.Empty(PlainTextTranscriptExporter.Format([]));
    }
}
