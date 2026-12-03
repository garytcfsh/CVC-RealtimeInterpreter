using System.Windows;
using System.Windows.Documents;
using CVC.RealtimeInterpreter.Core.Transcripts;

namespace CVC.RealtimeInterpreter.Desktop.Views.Controls;

/// <summary>Retains native text wrapping and word runs while updating playback styles in place.</summary>
public sealed class SpeechTextBlock : Wpf.Ui.Controls.TextBlock
{
    public static readonly DependencyProperty TranscriptProperty = DependencyProperty.Register(
        nameof(Transcript), typeof(string), typeof(SpeechTextBlock), new PropertyMetadata(string.Empty, ContentChanged));
    public static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
        nameof(Progress), typeof(SpeechTextProgress), typeof(SpeechTextBlock), new PropertyMetadata(null, ContentChanged));

    private readonly List<Run> runs = [];
    private SpeechTextProgress? subscribed;

    public SpeechTextBlock()
    {
        Loaded += (_, _) => Rebuild();
        Unloaded += (_, _) => Unsubscribe();
    }

    public string Transcript
    {
        get => (string)GetValue(TranscriptProperty);
        set => SetValue(TranscriptProperty, value);
    }

    public SpeechTextProgress? Progress
    {
        get => (SpeechTextProgress?)GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    private static void ContentChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        ((SpeechTextBlock)sender).Rebuild();
    }

    private void Unsubscribe()
    {
        if (subscribed is not null)
        {
            subscribed.Changed -= ApplyStyles;
            subscribed = null;
        }
    }

    private void Rebuild()
    {
        Unsubscribe();
        Inlines.Clear();
        runs.Clear();
        SpeechTextProgress? progress = Progress;
        if (progress is null || progress.Text != Transcript || progress.Words.Count == 0)
        {
            Inlines.Add(new Run(Transcript));
            return;
        }

        foreach (SpeechWordProgress word in progress.Words)
        {
            Run run = new(word.Text);
            runs.Add(run);
            Inlines.Add(run);
        }

        if (IsLoaded)
        {
            subscribed = progress;
            progress.Changed += ApplyStyles;
        }

        ApplyStyles();
    }

    private void ApplyStyles()
    {
        SpeechTextProgress? progress = Progress;
        if (progress is null || progress.Words.Count != runs.Count)
        {
            return;
        }

        for (int index = 0; index < runs.Count; index++)
        {
            SpeechWordProgress word = progress.Words[index];
            Run run = runs[index];
            if (word.IsCompleted || word.IsMuted)
            {
                run.SetResourceReference(TextElement.ForegroundProperty, "SpeechCompletedForeground");
            }
            else
            {
                run.ClearValue(TextElement.ForegroundProperty);
            }

            if (word.IsCurrentPhrase)
            {
                run.SetResourceReference(TextElement.BackgroundProperty, "SpeechPhraseBackground");
            }
            else
            {
                run.ClearValue(TextElement.BackgroundProperty);
            }

            run.TextDecorations = word.IsMuted ? System.Windows.TextDecorations.Strikethrough : null;
        }
    }
}
