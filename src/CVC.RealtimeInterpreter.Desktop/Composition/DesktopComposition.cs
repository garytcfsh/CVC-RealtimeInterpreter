using System.IO;
using System.Text.Json;
using System.Windows;
using CVC.RealtimeInterpreter.Core.Configuration;
using CVC.RealtimeInterpreter.Core.Audio;
using CVC.RealtimeInterpreter.Core.Platforms.Windows;
using CVC.RealtimeInterpreter.Core.Providers;
using CVC.RealtimeInterpreter.Desktop.ViewModels;
using CVC.RealtimeInterpreter.Desktop.Views;
using CVC.RealtimeInterpreter.Core.Providers.OpenAi;
using CVC.RealtimeInterpreter.Core.Transcripts;
using CVC.RealtimeInterpreter.Desktop.Services;
using System.Net.Http;

namespace CVC.RealtimeInterpreter.Desktop.Composition;

internal static class DesktopComposition
{
    private static readonly HttpClient ApiHttp = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(15)
    };

    public static async Task StartAsync(Application application)
    {
        IStorageLocations locations = new WindowsStorageLocations();
        ISettingsStore store = new JsonSettingsStore(locations.SettingsFile);
        AppSettings settings = new();
        string? loadError = null;

        try
        {
            settings = await store.LoadAsync();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            loadError = "Settings could not be loaded. Defaults are shown; the original file has not been changed. " +
                exception.Message;
        }

        AudioInputController audioInput = new(new WindowsAudioInputBackend(), settings.AudioInputDeviceId);
        WindowsProviderCredentialStore credentials = new();
        OpenAiLiveServiceFactory liveServices = new(credentials, ApiHttp);
        OpenAiSpeechSynthesisServiceFactory speechServices = new(credentials, ApiHttp);
        WindowsAudioPlaybackService audioPlayback = new();
        SpeechOutputTester speechOutput = new(speechServices, audioPlayback);
        LiveAudioTranscriptionTest transcriptionTest = new(liveServices);
        LiveInterpretationSession session = new(audioInput, liveServices,
            new TraditionalChineseNormalizer());
        MainViewModel viewModel = new(settings, store, locations, loadError, audioInput, credentials, session,
            new LiveAiSettingsChecker(liveServices), new AudioFileSttTester(transcriptionTest), speechOutput,
            audioPlayback);
        await viewModel.LoadAudioOutputDevicesAsync();
        MainWindow window = new(viewModel, new DesktopPageProvider(viewModel));
        application.MainWindow = window;
        window.Show();
        await viewModel.Providers.InitializeCredentialsAsync();
        await audioInput.RefreshAsync();
    }
}
