using System.IO;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using CVC.RealtimeInterpreter.Core.Audio;
using CVC.RealtimeInterpreter.Core.Configuration;
using CVC.RealtimeInterpreter.Core.Providers;
using CVC.RealtimeInterpreter.Core.Providers.OpenAi;
using CVC.RealtimeInterpreter.Core.Transcripts;
using CVC.RealtimeInterpreter.Desktop.Services;
using CVC.RealtimeInterpreter.Desktop.ViewModels;
using CVC.RealtimeInterpreter.Desktop.Views.Controls;
using CVC.RealtimeInterpreter.Desktop.Views.Pages;

namespace CVC.RealtimeInterpreter.Desktop.Diagnostics;

/// <summary>Exercises live translation, synthesis, playback callbacks, and loaded WPF runs without network or hardware.</summary>
internal static class SpeechProgressDiagnostics
{
    public static async Task VerifyAsync()
    {
        const string finalEnglish = "one two six ten";
        ServiceModel stt = new(Guid.NewGuid(), "Synthetic STT", ProviderConnectionType.OpenAi,
            "https://example.invalid/v1", "gpt-live-transcribe");
        ServiceModel translation = new(Guid.NewGuid(), "Synthetic translation", ProviderConnectionType.OpenAi,
            "https://example.invalid/v1", "gpt-4.1");
        ServiceModel speech = new(Guid.NewGuid(), "Synthetic speech", ProviderConnectionType.OpenAi,
            "https://example.invalid/v1", "gpt-4o-mini-tts");
        AppSettings settings = new()
        {
            AudioInputDeviceId = "preview-mixer",
            Providers = new()
            {
                Stt = new()
                {
                    Models = [stt],
                    ActiveId = stt.Id
                },
                Translation = new()
                {
                    Models = [translation],
                    ActiveId = translation.Id
                },
                SpeechGeneration = new()
                {
                    Models = [speech],
                    ActiveId = speech.Id
                }
            }
        };
        TaskCompletionSource<TranslationResult> finalTranslation = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource finalRequested = new(TaskCreationOptions.RunContinuationsAsynchronously);
        PreviewLiveServices services = new()
        {
            TranslationHandler = (source, token) =>
            {
                if (source.IsFinal)
                {
                    finalRequested.TrySetResult();
                    return finalTranslation.Task.WaitAsync(token);
                }

                return Task.FromResult(new TranslationResult(source.SegmentId, source.Revision, "Temporary English", null));
            }
        };
        AudioInputController input = new(new PreviewAudioBackend(), settings.AudioInputDeviceId);
        LiveInterpretationSession session = new(input, services, new Core.Platforms.Windows.TraditionalChineseNormalizer(),
            semanticWait: TimeSpan.Zero);
        PreviewProviderCredentialStore credentials = new();
        await credentials.WriteKeyAsync(speech.Id, "synthetic-key");
        using SyntheticSpeechHandler handler = new();
        using HttpClient http = new(handler);
        ControlledPlayback playback = new();
        SpeechOutputTester tester = new(new OpenAiSpeechSynthesisServiceFactory(credentials, http), playback);
        MainViewModel viewModel = new(settings, new MemorySettings(), new PreviewLocations(), null,
            input, credentials, session, speechOutputTester: tester, audioOutputDeviceProvider: playback);
        HomePage home = new(viewModel);
        using HwndSource source = new(new HwndSourceParameters("Speech progress regression")
        {
            WindowStyle = unchecked((int)0x80000000),
            Width = 1100,
            Height = 800
        });
        Application.Current.Resources["SpeechCompletedForeground"] = Brushes.SeaGreen;
        Application.Current.Resources["SpeechPhraseBackground"] = Brushes.LightBlue;
        source.RootVisual = home;
        home.Measure(new Size(1100, 800));
        home.Arrange(new Rect(0, 0, 1100, 800));
        home.UpdateLayout();
        try
        {
            await input.RefreshAsync();
            await viewModel.StartAudioCommand.ExecuteAsync(null);
            Guid id = Guid.NewGuid();
            services.Transcription.Emit(new(id, 1, "暫存中文", false, null));
            await UntilAsync(() => viewModel.Segments.FirstOrDefault()?.English == "Temporary English…");
            services.Transcription.Emit(new(id, 2, "完整中文。", true, null));
            await finalRequested.Task.WaitAsync(TimeSpan.FromSeconds(3));
            await UntilAsync(() => viewModel.Segments[0].IsFinal);
            // Drain the queued speech state changes too: the old code queues the retained partial here.
            await Application.Current.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            if (handler.Inputs.Count != 0 || playback.Progress is not null ||
                viewModel.Segments[0].SpeechOutputState != SpeechOutputState.NotRequested)
            {
                throw new InvalidOperationException("Final Mandarin must not synthesize retained partial English before the final translation arrives.");
            }

            finalTranslation.SetResult(new(id, 2, finalEnglish, null));
            await UntilAsync(() => playback.Progress is not null && viewModel.Segments[0].SpeechProgress is not null);
            home.UpdateLayout();
            SpeechTextBlock text = FindText(home) ?? throw new InvalidOperationException("The live transcript text was not loaded.");
            Run[] runs = text.Inlines.Cast<Run>().ToArray();
            playback.Advance(1, false);
            await UntilAsync(() => viewModel.Segments[0].SpeechProgress!.Words[0].IsCompleted);
            if (handler.Inputs.Single() != finalEnglish || runs.Length != 4 ||
                !Equals(runs[0].Foreground, Application.Current.Resources["SpeechCompletedForeground"]) ||
                runs[0].Background is null)
            {
                throw new InvalidOperationException("Live final-English playback must update colors and phrase shading on the loaded transcript.");
            }

            viewModel.SetMuteHeld(MuteHoldSource.Pointer, true);
            playback.Advance(2, playback.IsMuted);
            await UntilAsync(() => runs[1].TextDecorations?.Count > 0);
            viewModel.ReleaseMute();
            playback.Advance(3, playback.IsMuted);
            await UntilAsync(() => viewModel.Segments[0].SpeechProgress!.Words[2].IsCompleted);
            if (runs[1].TextDecorations?.Count != 1 || runs[2].TextDecorations?.Count > 0 ||
                !runs.SequenceEqual(text.Inlines.Cast<Run>()))
            {
                throw new InvalidOperationException("Live mute marks must persist after release and progress must retain existing word runs.");
            }

            services.TranslationHandler = (update, _) => Task.FromResult(
                new TranslationResult(update.SegmentId, update.Revision, "Next sentence.", null));
            services.Transcription.Emit(new(Guid.NewGuid(), 1, "第二句。", true, null));
            services.Transcription.Emit(new(Guid.NewGuid(), 1, "第三句。", true, null));
            await UntilAsync(() => handler.Inputs.Count == 2 && viewModel.Segments.Count == 3 &&
                viewModel.Segments[1].SpeechOutputState == SpeechOutputState.Queued);
            await Task.Delay(100);
            if (handler.Inputs.Count != 2 || playback.Starts != 1)
            {
                throw new InvalidOperationException("Prefetch must prepare the next sentence during playback, bound prepared audio, and never overlap playback.");
            }

            await viewModel.StopAudioCommand.ExecuteAsync(null);
            playback.Advance(4, false); // Deliberately deliver a callback after cancellation.
            await Task.Delay(50);
            if (viewModel.Segments[0].SpeechProgress!.Words[3].IsCompleted || runs.Any(run => run.Background is not null))
            {
                throw new InvalidOperationException("Stopping must remove current shading and reject delayed playback progress.");
            }

            Console.WriteLine("PASS: partial-to-final translation waits before speech; live callbacks update loaded word colors, phrase shading, mute strikes, release, and Stop.");
        }
        finally
        {
            await viewModel.ShutdownAsync();
        }
    }

    private static SpeechTextBlock? FindText(DependencyObject root)
    {
        if (root is SpeechTextBlock text)
        {
            return text;
        }

        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            SpeechTextBlock? child = FindText(VisualTreeHelper.GetChild(root, index));
            if (child is not null)
            {
                return child;
            }
        }

        return null;
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        using CancellationTokenSource deadline = new(TimeSpan.FromSeconds(3));
        while (!condition())
        {
            await Task.Delay(10, deadline.Token);
        }
    }

    private sealed class ControlledPlayback : IAudioPlaybackProgressService, IAudioOutputDeviceProvider, IAudioOutputMuteControl
    {
        private readonly AudioPlaybackTimeline timeline = new(100, TimeSpan.FromSeconds(4));
        private int seconds;
        public int Starts
        {
            get; private set;
        }
        public Action<AudioPlaybackProgress>? Progress
        {
            get; private set;
        }
        public bool IsMuted
        {
            get; set;
        }
        public Task<IReadOnlyList<AudioOutputDevice>> GetDevicesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AudioOutputDevice>>([new(null, "Synthetic output")]);
        public Task PlayAsync(ReadOnlyMemory<byte> audio, string? device, CancellationToken token) =>
            throw new InvalidOperationException("Speech must use playback progress callbacks.");
        public async Task PlayAsync(ReadOnlyMemory<byte> audio, string? device, CancellationToken token, Action<AudioPlaybackProgress> progress)
        {
            Starts++;
            Progress = progress;
            progress(timeline.Read(TimeSpan.Zero));
            await Task.Delay(Timeout.Infinite, token);
        }
        public void Advance(int position, bool muted)
        {
            timeline.RecordSamples((position - seconds) * 100, muted);
            seconds = position;
            Progress!(timeline.Read(TimeSpan.FromSeconds(position)));
        }
    }

    private sealed class SyntheticSpeechHandler : HttpMessageHandler
    {
        public ConcurrentQueue<string> Inputs { get; } = new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            using JsonDocument payload = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            Inputs.Enqueue(payload.RootElement.GetProperty("input").GetString()!);
            byte[] header = new byte[44];
            "RIFF"u8.CopyTo(header);
            "WAVE"u8.CopyTo(header.AsSpan(8));
            return new(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(header)
            };
        }
    }

    private sealed class MemorySettings : ISettingsStore
    {
        public Task<AppSettings> LoadAsync(CancellationToken token = default) => Task.FromResult(new AppSettings());
        public Task SaveAsync(AppSettings settings, CancellationToken token = default) => Task.CompletedTask;
    }

    private sealed class PreviewLocations : IStorageLocations
    {
        public string DataDirectory => "Synthetic speech progress check";
        public string SettingsFile => string.Empty;
    }
}
