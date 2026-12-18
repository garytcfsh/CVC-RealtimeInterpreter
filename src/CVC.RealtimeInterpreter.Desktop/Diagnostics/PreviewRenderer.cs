using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Reflection;
using CVC.RealtimeInterpreter.Desktop.Composition;
using CVC.RealtimeInterpreter.Desktop.Views.Pages;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CVC.RealtimeInterpreter.Core.Configuration;
using CVC.RealtimeInterpreter.Core.Audio;
using CVC.RealtimeInterpreter.Core.Providers;
using CVC.RealtimeInterpreter.Core.Transcripts;
using CVC.RealtimeInterpreter.Core.Platforms.Windows;
using CVC.RealtimeInterpreter.Desktop.ViewModels;
using CVC.RealtimeInterpreter.Desktop.Views;
using CVC.RealtimeInterpreter.Desktop.Views.Controls;
using Wpf.Ui.Controls;
using MenuItem = System.Windows.Controls.MenuItem;

namespace CVC.RealtimeInterpreter.Desktop.Diagnostics;

/// <summary>Renders the real views with sample data, without desktop automation or user-settings access.</summary>
internal static class PreviewRenderer
{
    public static async Task ExportModuleStatusAsync(string directory)
    {
        directory = Path.GetFullPath(directory);
        Directory.CreateDirectory(directory);
        foreach (ThemePreference theme in new[] { ThemePreference.Light, ThemePreference.Dark })
        {
            await RenderAsync(directory, theme, new Size(1280, 850), 0, InterfaceLanguage.English, 24);
            await RenderAsync(directory, theme, new Size(900, 620), 0, InterfaceLanguage.TraditionalChinese, 24,
                serviceState: HomeServicePreview.NotEnabled);
            await RenderAsync(directory, theme, new Size(900, 620), 0, InterfaceLanguage.TraditionalChinese, 24,
                serviceState: HomeServicePreview.MissingStt);
        }
    }

    private enum HomeServicePreview
    {
        NotEnabled,
        MissingStt,
        MissingTranslation
    }

    public static async Task ExportAsync(string directory)
    {
        directory = Path.GetFullPath(directory);
        Directory.CreateDirectory(directory);
        await SpeechProgressDiagnostics.VerifyAsync();
        using (System.Diagnostics.Process process = System.Diagnostics.Process.GetCurrentProcess())
        {
            ApplicationAudioInputId app = new(process.Id, process.StartTime.ToUniversalTime().Ticks);
            ImageSource? icon = await Task.Run(() => Services.ApplicationAudioIconLoader.Load(app));
            ImageSource? staleIcon = await Task.Run(() => Services.ApplicationAudioIconLoader.Load(app with { StartTimeTicks = 1 }));
            if (icon is null || !icon.IsFrozen || staleIcon is not null)
            {
                throw new InvalidOperationException("App icons must load safely across threads and reject stale process identities.");
            }
        }
        TraditionalChineseNormalizer normalizer = new();
        foreach (var (source, expected) in new[]
        {
            ("欢迎 Jesus。", "歡迎 Jesus。"),
            ("欢迎大家来到今天的主日礼拜。", "歡迎大家來到今天的主日禮拜。"),
            ("Jesus & John 3:16", "Jesus & John 3:16"),
            (string.Empty, string.Empty)
        })
        {
            if (normalizer.Normalize(source) != expected)
            {
                throw new InvalidOperationException("Traditional Chinese conversion changed or appended unexpected characters.");
            }
        }

        foreach (ThemePreference theme in new[] { ThemePreference.Light, ThemePreference.Dark })
        {
            await RenderAsync(directory, theme, new Size(1280, 850), 0,
                InterfaceLanguage.English, 24, speechProgressPreview: true);
            await RenderAsync(directory, theme, new Size(900, 620), 0,
                InterfaceLanguage.TraditionalChinese, 48, speechProgressPreview: true);
            foreach (Size size in new[] { new Size(900, 620), new Size(1280, 850) })
            {
                foreach (int page in new[] { 0, 1, 2 })
                {
                    await RenderAsync(directory, theme, size, page, InterfaceLanguage.English, 24);
                }
            }

            await RenderAsync(directory, theme, new Size(900, 620), 0,
                InterfaceLanguage.TraditionalChinese, 48);
            await RenderAsync(directory, theme, new Size(900, 620), 1,
                InterfaceLanguage.TraditionalChinese, 24);
            await RenderAsync(directory, theme, new Size(900, 620), 0,
                InterfaceLanguage.English, 24, collapsePane: true);
            foreach (string state in new[] { "capturing", "silence", "no-packets", "disconnected", "denied" })
            {
                await RenderAsync(directory, theme, new Size(1280, 850), 0,
                    InterfaceLanguage.English, 24, audioState: state);
            }
            await RenderAsync(directory, theme, new Size(900, 620), 0,
                InterfaceLanguage.TraditionalChinese, 24, audioState: "capturing");
            await RenderAsync(directory, theme, new Size(900, 620), 2,
                InterfaceLanguage.English, 24, providerTab: true);
            await RenderAsync(directory, theme, new Size(1280, 850), 2,
                InterfaceLanguage.TraditionalChinese, 24, providerTab: true);
            await RenderAsync(directory, theme, new Size(900, 620), 2,
                InterfaceLanguage.TraditionalChinese, 24, providerTab: true, providerModels: true);
            foreach (string state in new[] { "live", "live-reconnecting", "live-quota", "live-missing-key" })
            {
                await RenderAsync(directory, theme, new Size(1280, 850), 0,
                    InterfaceLanguage.English, 24, audioState: state);
            }
            await RenderAsync(directory, theme, new Size(900, 620), 0,
                InterfaceLanguage.TraditionalChinese, 24, audioState: "live");

            foreach (HomeServicePreview serviceState in Enum.GetValues<HomeServicePreview>())
            {
                foreach (InterfaceLanguage language in new[] { InterfaceLanguage.English, InterfaceLanguage.TraditionalChinese })
                {
                    foreach (Size size in new[] { new Size(900, 620), new Size(1280, 850) })
                    {
                        await RenderAsync(directory, theme, size, 0, language, 24, serviceState: serviceState);
                    }
                }
            }

            await RenderAsync(directory, theme, new Size(900, 620), 2,
                InterfaceLanguage.English, 24, groqStt: true);
            await RenderAsync(directory, theme, new Size(1280, 850), 2,
                InterfaceLanguage.TraditionalChinese, 24, groqStt: true);
        }
    }

    private static async Task RenderAsync(
        string directory,
        ThemePreference theme,
        Size size,
        int page,
        InterfaceLanguage language,
        double fontSize,
        bool collapsePane = false,
        string? audioState = null,
        bool providerTab = false,
        bool providerModels = false,
        HomeServicePreview? serviceState = null,
        bool groqStt = false,
        bool speechProgressPreview = false)
    {
        AppSettings settings = new()
        {
            Theme = theme,
            Language = language,
            TranscriptFontSize = fontSize,
            AudioInputDeviceId = "preview-mixer",
            AudioOutputDeviceId = "preview-speaker",
            Providers = ProviderCatalog.CreateDefaults()
        };
        // Preview selections are synthetic examples; real application defaults remain empty.
        ServiceModel previewStt = new(Guid.NewGuid(), "OpenAI", ProviderConnectionType.OpenAi,
            ProviderCatalog.DefaultEndpoint(ProviderConnectionType.OpenAi), "gpt-live-transcribe");
        if (groqStt)
        {
            previewStt = new(Guid.NewGuid(), "Groq", ProviderConnectionType.Groq,
                ProviderCatalog.DefaultEndpoint(ProviderConnectionType.Groq), "whisper-large-v3-turbo");
        }
        ServiceModel previewTranslation = new(Guid.NewGuid(), "OpenAI", ProviderConnectionType.OpenAi,
            ProviderCatalog.DefaultEndpoint(ProviderConnectionType.OpenAi), "gpt-4.1",
            "Translate church speech into natural American English. Keep names and Bible references.");
        ServiceModel previewSpeech = new(Guid.NewGuid(), "OpenAI", ProviderConnectionType.OpenAi,
            ProviderCatalog.DefaultEndpoint(ProviderConnectionType.OpenAi), "gpt-4o-mini-tts");
        settings = settings with
        {
            Providers = new ProviderConfiguration
            {
                Stt = new() { Models = [previewStt], ActiveId = previewStt.Id },
                Translation = new() { Models = [previewTranslation], ActiveId = previewTranslation.Id },
                SpeechGeneration = new() { Models = [previewSpeech], ActiveId = previewSpeech.Id }
            }
        };
        if (serviceState is not null)
        {
            settings = settings with
            {
                Providers = settings.Providers! with
                {
                    Stt = settings.Providers.Stt with
                    {
                        ActiveId = serviceState == HomeServicePreview.MissingTranslation ? previewStt.Id : null
                    },
                    Translation = settings.Providers.Translation with
                    {
                        ActiveId = serviceState == HomeServicePreview.MissingStt ? previewTranslation.Id : null
                    },
                    SpeechGeneration = settings.Providers.SpeechGeneration with
                    {
                        ActiveId = serviceState == HomeServicePreview.MissingTranslation ? previewSpeech.Id : null
                    }
                }
            };
        }

        PreviewSettingsStore store = new(settings);
        PreviewAudioBackend backend = new();
        PreviewAudioOutputDeviceProvider outputDevices = new();
        PreviewProviderCredentialStore credentials = new();
        bool live = audioState?.StartsWith("live", StringComparison.Ordinal) == true;
        PreviewLiveServices liveServices = new()
        {
            PreparationFailure = audioState == "live-missing-key" ? LiveAiFailure.MissingKey : null,
            TranslationFailure = audioState == "live-quota" ? LiveAiFailure.QuotaExceeded : null
        };
        await using AudioInputController audioInput = new(backend, settings.AudioInputDeviceId);
        await using LiveInterpretationSession? liveSession = live
            ? new(audioInput, liveServices, new TraditionalChineseNormalizer(), reconnectDelay: TimeSpan.FromHours(1),
                semanticWait: TimeSpan.Zero) : null;
        await audioInput.RefreshAsync();
        MainViewModel viewModel = new(settings, store,
            new PreviewStorageLocations(), null, audioInput, credentials, liveSession,
            audioOutputDeviceProvider: outputDevices);
        await viewModel.LoadAudioOutputDevicesAsync();
        if (serviceState is null)
        {
            viewModel.LoadPreviewCommand.Execute(null);
        }
        if (speechProgressPreview)
        {
            const string sample = "May the peace of God be with you today.";
            SpeechTextProgress progress = new(sample);
            progress.Advance(new(TimeSpan.FromSeconds(4.5), TimeSpan.FromSeconds(10),
                [new(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(3.5))]));
            viewModel.Segments[0] = viewModel.Segments[0] with
            {
                Mandarin = "願上帝的平安今天與你們同在。",
                English = sample,
                SpeechOutputState = SpeechOutputState.Playing,
                SpeechProgress = progress
            };
        }
        if (audioState is not null)
        {
            if (audioState == "silence")
            {
                backend.SignalPeak = 0;
            }
            else if (audioState == "no-packets")
            {
                backend.SignalPeak = null;
            }

            if (audioState == "denied")
            {
                backend.StartFailure = AudioInputFailure.AccessDenied;
            }

            await viewModel.StartAudioCommand.ExecuteAsync(null);
            if (live && audioState != "live-missing-key")
            {
                liveServices.Transcription.Emit(new(Guid.NewGuid(), 1, "欢迎大家来到今天的主日礼拜。", true, null));
                liveServices.Transcription.Emit(new(Guid.NewGuid(), 1, "今天我们一起思想如何在生活中彼此扶持", false, null));
                await WaitForLiveAsync(() => viewModel.Segments.Count == 2 &&
                    (audioState == "live-quota" ? liveSession!.Snapshot.TranslationFailure is not null :
                        viewModel.Segments.All(segment => segment.English != "…")));
                if (audioState == "live-reconnecting")
                {
                    liveServices.Transcription.Fail();
                    await WaitForLiveAsync(() => liveSession!.Snapshot.State == LiveSessionState.Reconnecting && viewModel.Segments.Count == 1);
                }
            }
            if (audioState == "disconnected")
            {
                backend.Devices.RemoveAll(device => device.Id == settings.AudioInputDeviceId);
                await audioInput.RefreshAsync();
            }

            await Application.Current.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        }
        DesktopPageProvider pageProvider = new(viewModel);
        MainWindow window = new(viewModel, pageProvider);
        Type requestedPage = page switch
        {
            0 => typeof(HomePage),
            1 => typeof(SettingsPage),
            2 => typeof(AiSettingsPage),
            _ => throw new ArgumentOutOfRangeException(nameof(page))
        };

        if (!window.NavigateTo(requestedPage))
        {
            throw new InvalidOperationException("The requested preview page could not be opened.");
        }

        if (!window.NavigateTo(page == 0 ? typeof(SettingsPage) : typeof(HomePage)) ||
            !window.NavigateTo(requestedPage) ||
            viewModel.Segments.Count != (serviceState is not null ? 0 : live ? audioState == "live-missing-key" ? 3 : audioState == "live-reconnecting" ? 1 : 2 : audioState is null ? 3 : 0) || viewModel.IsSettingsPage != (page != 0) ||
            viewModel.IsAiSettingsPage != (page == 2))
        {
            throw new InvalidOperationException("Navigation did not preserve page/session state.");
        }

        NavigationViewItem settingsHeader = (NavigationViewItem)window.FindName("SettingsNavigationItem");

        if (page != 0)
        {
            settingsHeader.SetCurrentValue(NavigationViewItem.IsExpandedProperty, true);
        }

        // A non-visible presentation source runs normal Loaded/Unloaded behavior without
        // showing a window, taking screenshots, or accessing real settings/provider services.
        FrameworkElement content = (FrameworkElement)window.Content;
        using HwndSource presentationSource = new(new HwndSourceParameters("CVC visual preview")
        {
            WindowStyle = unchecked((int)0x80000000), // WS_POPUP, deliberately without WS_VISIBLE.
            Width = (int)size.Width,
            Height = (int)size.Height
        });
        presentationSource.RootVisual = content;
        content.Measure(size);
        content.Arrange(new Rect(size));
        content.UpdateLayout();
        await Application.Current.Dispatcher.InvokeAsync(
            () => { }, DispatcherPriority.ApplicationIdle);
        // NavigationView's pane has a short native WPF animation even with page transitions off.
        await Task.Delay(TimeSpan.FromMilliseconds(250));
        content.UpdateLayout();

        NavigationView navigation = (NavigationView)window.FindName("RootNavigation");
        Border information = (Border)window.FindName("PageInformationHint");
        FrameworkElement pageTitle = (FrameworkElement)window.FindName("PageTitleText");
        Rect titleBounds = pageTitle.TransformToAncestor(content).TransformBounds(new Rect(pageTitle.RenderSize));
        Rect informationBounds = information.TransformToAncestor(content).TransformBounds(new Rect(information.RenderSize));
        double centerOffset = informationBounds.Top + informationBounds.Height / 2 - (titleBounds.Top + titleBounds.Height / 2);
        if (informationBounds.Left <= titleBounds.Right || Math.Abs(centerOffset) > 3 ||
            !Equals(information.ToolTip, viewModel.CurrentPageInformation) || string.IsNullOrWhiteSpace(viewModel.CurrentPageInformation))
        {
            throw new InvalidOperationException("Page information must be a tooltip beside the current page title.");
        }

        if (page == 1)
        {
            SettingsPage general = (SettingsPage)pageProvider.GetPage(typeof(SettingsPage))!;
            ScrollViewer scroller = (ScrollViewer)general.FindName("GeneralScroller");
            Rect scrollerBounds = scroller.TransformToAncestor(content).TransformBounds(new Rect(scroller.RenderSize));
            if (scrollerBounds.Bottom > content.ActualHeight + 1 ||
                (size.Height == 620 && (scroller.ScrollableHeight <= 0 || scroller.ComputedVerticalScrollBarVisibility != Visibility.Visible)))
            {
                throw new InvalidOperationException(
                    $"General settings must have a scrollbar within the visible window. Bottom={scrollerBounds.Bottom:0}, window={content.ActualHeight:0}, scrollable={scroller.ScrollableHeight:0}.");
            }

            foreach (ComboBox selector in FindVisuals<ComboBox>(general))
            {
                Rect bounds = selector.TransformToAncestor(general).TransformBounds(new Rect(selector.RenderSize));
                if (bounds.Left < 0 || bounds.Right > general.ActualWidth + 1)
                {
                    throw new InvalidOperationException("General settings selectors must fit the page width.");
                }
            }

            if (scroller.ScrollableHeight > 0)
            {
                UIElement wheelTarget = (ComboBox)general.FindName("AudioInputSelector");
                wheelTarget.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(
                    System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount, -120)
                {
                    RoutedEvent = System.Windows.Input.Mouse.MouseWheelEvent
                });
                await SettleLayoutAsync(content);
                if (scroller.VerticalOffset <= 0)
                {
                    throw new InvalidOperationException("The mouse wheel over a closed audio selector must scroll General settings.");
                }
            }

            scroller.ScrollToEnd();
            await SettleLayoutAsync(content);
            FrameworkElement storage = (FrameworkElement)general.FindName("StorageLocationText");
            Rect storageBounds = storage.TransformToAncestor(content).TransformBounds(new Rect(storage.RenderSize));
            if (storageBounds.Top < scrollerBounds.Top || storageBounds.Bottom > scrollerBounds.Bottom + 1)
            {
                throw new InvalidOperationException("The last General setting must remain reachable by scrolling.");
            }

            scroller.ScrollToTop();
            await SettleLayoutAsync(content);
        }

        if (page == 2)
        {
            AiSettingsPage ai = (AiSettingsPage)pageProvider.GetPage(typeof(AiSettingsPage))!;
            ListBox cards = (ListBox)ai.FindName("ServiceStatusList");
            TabView panes = (TabView)ai.FindName("AiTabs");
            for (int index = 0; index < 3; index++)
            {
                cards.SelectedIndex = index;
                await SettleLayoutAsync(content);
                if (panes.SelectedIndex != index || FindVisuals<TabPanel>(panes).Any())
                {
                    throw new InvalidOperationException("Service cards must switch content without a duplicate tab strip.");
                }
            }

            cards.SelectedIndex = 0;
            await SettleLayoutAsync(content);
        }

        if (page == 0 && size.Width == 900 && language == InterfaceLanguage.TraditionalChinese && fontSize == 48)
        {
            ToolTip tooltip = new()
            {
                Content = viewModel.CurrentPageInformation,
                PlacementTarget = information
            };
            tooltip.IsOpen = true;
            await SettleLayoutAsync(tooltip);
            foreach (double scale in new[] { 1d, 1.25, 1.5 })
            {
                RenderTargetBitmap tooltipBitmap = new((int)Math.Ceiling(tooltip.ActualWidth * scale),
                    (int)Math.Ceiling(tooltip.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                tooltipBitmap.Render(tooltip);
                PngBitmapEncoder tooltipEncoder = new();
                tooltipEncoder.Frames.Add(BitmapFrame.Create(tooltipBitmap));
                using FileStream tooltipFile = File.Create(Path.Combine(directory, $"{theme}-information-tooltip-{scale * 100:0}.png"));
                tooltipEncoder.Save(tooltipFile);
            }

            tooltip.IsOpen = false;
        }

        if (page == 0)
        {
            HomePage home = (HomePage)pageProvider.GetPage(typeof(HomePage))!;
            Border statusPanel = (Border)window.FindName("ModuleStatusPanel");
            Thumb statusHandle = FindVisuals<Thumb>(statusPanel).Single();
            TranslateTransform statusOffset = (TranslateTransform)statusPanel.RenderTransform;
            statusHandle.RaiseEvent(new DragDeltaEventArgs(-10000, -10000));
            Point statusPosition = statusPanel.TranslatePoint(new Point(), (UIElement)statusPanel.Parent);
            if (statusPosition.X < -1 || statusPosition.Y < -1 ||
                statusPosition.Y > 1 ||
                FindVisuals<Wpf.Ui.Controls.Button>(statusPanel).Count() != 3)
            {
                throw new InvalidOperationException("The three module buttons must remain accessible after dragging.");
            }

            statusOffset.X = 0;
            statusOffset.Y = 0;
            if (theme == ThemePreference.Light && size.Width == 1280 && audioState is null && serviceState is null && !speechProgressPreview)
            {
                ServiceModelViewModel entry = viewModel.Providers.Sections.SelectMany(section => section.Entries)
                    .First(item => item.IsActive && item.SupportsPrompt);
                ServiceStatusCard card = viewModel.ServiceStatuses.Single(item => item.Role == entry.Role);
                string originalPrompt = entry.Prompt;
                ModuleDetailsDialog dialog = new(card, entry, false);
                ((System.Windows.Controls.TextBox)dialog.FindName("PromptEditor")).Text = "Preview prompt edit";
                _ = dialog.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
                {
                    RenderTargetBitmap bitmap = new((int)dialog.ActualWidth, (int)dialog.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(dialog);
                    PngBitmapEncoder encoder = new();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using FileStream stream = File.Create(Path.Combine(directory, "module-details.png"));
                    encoder.Save(stream);
                    ((Wpf.Ui.Controls.Button)dialog.FindName("SaveButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                });
                dialog.ShowDialog();
                if (viewModel.Providers.State.SectionFor(entry.Role).Active?.Prompt != "Preview prompt edit")
                {
                    throw new InvalidOperationException("Saving a Home prompt must update the selected AI model.");
                }

                entry.Prompt = originalPrompt;
                ModuleDetailsDialog emptyDialog = new(card, null, false);
                if (((System.Windows.Controls.TextBox)emptyDialog.FindName("PromptEditor")).IsEnabled ||
                    ((Wpf.Ui.Controls.Button)emptyDialog.FindName("SaveButton")).IsEnabled)
                {
                    throw new InvalidOperationException("An unselected model must not allow prompt editing.");
                }

                emptyDialog.Close();
            }

            if (speechProgressPreview)
            {
                SpeechTextBlock text = FindVisuals<SpeechTextBlock>(home).First();
                var runs = text.Inlines.Cast<System.Windows.Documents.Run>().ToArray();
                SpeechTextProgress progress = viewModel.Segments[0].SpeechProgress!;
                if (string.Concat(runs.Select(run => run.Text)) != progress.Text ||
                    !runs.Any(run => run.TextDecorations?.Count > 0) ||
                    !runs.Any(run => run.Background is not null) ||
                    !runs.Any(run => Equals(run.Foreground, Application.Current.Resources["SpeechCompletedForeground"])))
                {
                    throw new InvalidOperationException("Speech text must show completed words, muted strikes, and current phrase shading without changing the text.");
                }

                progress.Advance(new(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), []));
                if (!runs.SequenceEqual(text.Inlines.Cast<System.Windows.Documents.Run>()))
                {
                    throw new InvalidOperationException("Speech progress must reuse inline runs rather than rebuilding transcript rows.");
                }
            }
            FrameworkElement start = (FrameworkElement)home.FindName("StartSessionButton");
            FrameworkElement input = (FrameworkElement)home.FindName("InputLevelMeter");
            FrameworkElement output = (FrameworkElement)home.FindName("OutputLevelMeter");
            Rect startBounds = start.TransformToAncestor(home).TransformBounds(new Rect(start.RenderSize));
            Rect inputBounds = input.TransformToAncestor(home).TransformBounds(new Rect(input.RenderSize));
            Rect outputBounds = output.TransformToAncestor(home).TransformBounds(new Rect(output.RenderSize));
            if (input.ActualWidth < 40 || output.ActualWidth != input.ActualWidth ||
                inputBounds.Left <= startBounds.Right || outputBounds.Top <= inputBounds.Bottom ||
                inputBounds.Top < startBounds.Top - 4 || outputBounds.Bottom > startBounds.Bottom + 4)
            {
                throw new InvalidOperationException("Input and output meters must stack beside the session controls within one toolbar row.");
            }

            VerifyWithinHome(input, home, content);
            VerifyWithinHome(output, home, content);
            Wpf.Ui.Controls.Button mute = (Wpf.Ui.Controls.Button)home.FindName("HoldMuteButton");
            VerifyWithinHome(mute, home, content);
            window.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                presentationSource, Environment.TickCount, System.Windows.Input.Key.F8)
            {
                RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent
            });
            if (!viewModel.IsOutputMuted || !outputDevices.IsMuted)
            {
                throw new InvalidOperationException("Holding F8 must mute the actual output control.");
            }

            viewModel.SetMuteHeld(MuteHoldSource.Pointer, true);
            window.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                presentationSource, Environment.TickCount, System.Windows.Input.Key.F8)
            {
                RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyUpEvent
            });
            if (!viewModel.IsOutputMuted || !outputDevices.IsMuted || viewModel.OutputLevel != 0)
            {
                throw new InvalidOperationException("Releasing F8 must preserve a simultaneous pointer mute hold.");
            }

            viewModel.SetMuteHeld(MuteHoldSource.Pointer, false);
            if (viewModel.IsOutputMuted || outputDevices.IsMuted)
            {
                throw new InvalidOperationException("Releasing all mute holds must restore output.");
            }

            viewModel.SetMuteHeld(MuteHoldSource.Shortcut, true);
            viewModel.ReleaseMute();
            if (viewModel.IsOutputMuted || outputDevices.IsMuted)
            {
                throw new InvalidOperationException("Loss of activation must clear mute holds.");
            }
            Wpf.Ui.Controls.SymbolIcon sourceIcon = (Wpf.Ui.Controls.SymbolIcon)home.FindName("InputSourceIcon");
            if (sourceIcon.ActualWidth > 16 || sourceIcon.ActualHeight > 16 ||
                !viewModel.InputSourceDetails.Contains(viewModel.SelectedInputDevice?.Name ?? string.Empty, StringComparison.Ordinal) ||
                !Equals(((FrameworkElement)input).ToolTip, viewModel.InputSourceDetails) ||
                !Equals(((FrameworkElement)output).ToolTip, viewModel.OutputDestinationDetails))
            {
                throw new InvalidOperationException("Compact audio source icons must retain device details in their tooltips.");
            }

            if (theme == ThemePreference.Light && size.Width == 1280 && audioState is null &&
                serviceState is null && language == InterfaceLanguage.English)
            {
                await VerifyHomeAudioMenuAsync((ButtonBase)home.FindName("InputDeviceMenuButton"),
                    "New input", () => backend.Devices.Add(new("new-input", "New input")),
                    () => viewModel.SelectedInputDevice?.Id == "new-input");
                await VerifyHomeAudioMenuAsync((ButtonBase)home.FindName("OutputDeviceMenuButton"),
                    "New output", () => outputDevices.Devices.Add(new("new-output", "New output")),
                    () => viewModel.SelectedAudioOutputDevice?.Id == "new-output");
                Console.WriteLine("PASS: Home audio menus refresh on reopen and apply the selected input and output.");
                Wpf.Ui.Controls.Button clear = (Wpf.Ui.Controls.Button)home.FindName("ClearTranscriptButton");
                VerifyWithinHome(clear, home, content);
                if (!clear.IsEnabled || clear.Command?.CanExecute(null) != true)
                {
                    throw new InvalidOperationException("The Home toolbar must enable Clear when stopped with transcript text.");
                }

                clear.Command.Execute(null);
                if (viewModel.Segments.Count != 0 || clear.Command.CanExecute(null))
                {
                    throw new InvalidOperationException("Clear must remove transcript text and become unavailable on an empty transcript.");
                }

                viewModel.LoadPreviewCommand.Execute(null);
            }
        }

        if (live && audioState == "live")
        {
            HomePage home = (HomePage)pageProvider.GetPage(typeof(HomePage))!;
            ScrollViewer scroller = (ScrollViewer)home.FindName("TranscriptScroller");
            for (int index = 0; index < 16; index++)
            {
                liveServices.Transcription.Emit(new(Guid.NewGuid(), 1, "歡迎大家來到今天的主日禮拜。", true, null));
            }

            await WaitForLiveAsync(() => viewModel.Segments.Count == 18);
            await SettleLayoutAsync(content);
            if (scroller.ScrollableHeight <= 0 || Math.Abs(scroller.VerticalOffset - scroller.ScrollableHeight) > 2)
            {
                throw new InvalidOperationException("Live text must scroll within the transcript viewport and follow the newest sentence.");
            }

            scroller.ScrollToTop();
            await SettleLayoutAsync(content);
            liveServices.Transcription.Emit(new(Guid.NewGuid(), 1, "歡迎大家來到今天的主日禮拜。", true, null));
            await WaitForLiveAsync(() => viewModel.Segments.Count == 19);
            await SettleLayoutAsync(content);
            if (scroller.VerticalOffset > 2)
            {
                throw new InvalidOperationException("Reading history must pause automatic following.");
            }

            if (viewModel.Segments[0].Mandarin != "歡迎大家來到今天的主日禮拜。" ||
                viewModel.CanStartAudio || !viewModel.CanStopAudio || viewModel.CanLoadPreview)
            {
                throw new InvalidOperationException("Live processing must normalize Traditional Chinese and protect the session controls.");
            }

            Console.WriteLine("PASS: simulated live pipeline, Traditional Chinese conversion, final/partial pairs, session controls, auto-follow, and history scrolling.");
        }

        if (theme == ThemePreference.Light && size.Width == 1280 && page == 1 &&
            language == InterfaceLanguage.English)
        {
            await VerifyPreferenceSelectionsAsync(window, pageProvider, viewModel, store);
            await VerifyPaneToggleAsync(navigation);
            await VerifySettingsHeaderAsync(window, navigation, viewModel);
            await VerifyAudioControlsAsync(pageProvider, viewModel, audioInput, backend, store);
            await VerifyProviderSettingsAsync(window, pageProvider, viewModel, credentials, store);
            window.NavigateTo(requestedPage);
            settingsHeader.SetCurrentValue(NavigationViewItem.IsExpandedProperty, true);
            viewModel.Theme = theme;
            viewModel.Language = language;
            viewModel.Voice = settings.Voice;
            await viewModel.FlushSettingsAsync();
            await SettleLayoutAsync(content);
        }

        if (collapsePane)
        {
            TogglePane(navigation);
            await SettleLayoutAsync(content);
        }

        if (providerTab)
        {
            AiSettingsPage aiPage = (AiSettingsPage)pageProvider.GetPage(typeof(AiSettingsPage))!;
            await SettleLayoutAsync(content);
            if (providerModels)
            {
                ScrollViewer editorScroller = (ScrollViewer)aiPage.FindName("ServicesScroller");
                editorScroller.ScrollToEnd();
                await SettleLayoutAsync(content);
                if (editorScroller.ScrollableHeight <= 0 || editorScroller.VerticalOffset <= 0)
                {
                    throw new InvalidOperationException("The AI settings page must scroll so every service section remains reachable.");
                }
            }
        }

        if (groqStt)
        {
            AiSettingsPage aiPage = (AiSettingsPage)pageProvider.GetPage(typeof(AiSettingsPage))!;
            await VerifyGroqSettingsAsync(aiPage, viewModel, credentials);
        }

        TitleBar titleBar = (TitleBar)window.FindName("ApplicationTitleBar");
        await Application.Current.Dispatcher.InvokeAsync(
            () => { }, DispatcherPriority.ApplicationIdle);
        content.UpdateLayout();

        if (titleBar.ActualHeight < 30 || !titleBar.ShowClose || !titleBar.ShowMinimize ||
            !titleBar.ShowMaximize || titleBar.ForceShutdown || CountCaptionButtons(titleBar) < 3)
        {
            throw new InvalidOperationException("The rendered title bar is missing its window controls.");
        }

        NavigationViewItem homeItem = (NavigationViewItem)window.FindName("HomeNavigationItem");
        NavigationViewItem settingsItem = (NavigationViewItem)window.FindName("SettingsNavigationItem");
        NavigationViewItem aiItem = (NavigationViewItem)window.FindName("AiNavigationItem");
        await WaitForNavigationLayoutAsync(content, homeItem, collapsePane);

        if ((!collapsePane && homeItem.ActualWidth < 180) ||
            (collapsePane && (navigation.IsPaneOpen || homeItem.ActualWidth > 60)) ||
            homeItem.TranslatePoint(new Point(), content).Y < 40 ||
            !Equals(homeItem.Content, viewModel.HomeLabel) ||
            !Equals(settingsItem.Content, viewModel.SettingsTitle) ||
            settingsItem.TargetPageType != typeof(SettingsPage) ||
            settingsItem.MenuItems.Count != 1 ||
            !ReferenceEquals(settingsItem.MenuItems[0], aiItem) ||
            !Equals(aiItem.Content, viewModel.AiLabel))
        {
            throw new InvalidOperationException(
                $"Invalid navigation: width={homeItem.ActualWidth}, y={homeItem.TranslatePoint(new Point(), content).Y}, " +
                $"home={homeItem.Content}, settings={settingsItem.Content}, target={settingsItem.TargetPageType}, " +
                $"children={settingsItem.MenuItems.Count}, ai={aiItem.Content}, " +
                $"childMatches={ReferenceEquals(settingsItem.MenuItems[0], aiItem)}.");
        }

        RenderTargetBitmap bitmap = new((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(content);
        PngBitmapEncoder encoder = new();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        string pageName = page switch
        {
            0 => "home",
            1 => "general",
            _ => "ai"
        };
        string fileName = $"{theme.ToString().ToLowerInvariant()}-{pageName}-" +
            $"{(int)size.Width}x{(int)size.Height}-{language}-{fontSize:0}" +
            (collapsePane ? "-collapsed" : string.Empty) + ".png";
        if (audioState is not null)
        {
            fileName = Path.GetFileNameWithoutExtension(fileName) + "-" + audioState + ".png";
        }
        if (providerTab)
        {
            fileName = Path.GetFileNameWithoutExtension(fileName) + "-services.png";
        }
        if (providerModels)
        {
            fileName = Path.GetFileNameWithoutExtension(fileName) + "-scrolled.png";
        }
        if (serviceState is HomeServicePreview renderedState)
        {
            string suffix = renderedState switch
            {
                HomeServicePreview.NotEnabled => "services-not-enabled",
                HomeServicePreview.MissingStt => "services-missing-stt",
                _ => "services-missing-translation"
            };
            fileName = Path.GetFileNameWithoutExtension(fileName) + "-" + suffix + ".png";
        }
        if (groqStt)
        {
            fileName = Path.GetFileNameWithoutExtension(fileName) + "-groq-stt.png";
        }
        if (speechProgressPreview)
        {
            fileName = Path.GetFileNameWithoutExtension(fileName) + "-speech-progress.png";
        }
        using (FileStream stream = File.Create(Path.Combine(directory, fileName)))
        {
            encoder.Save(stream);
        }

        if (serviceState is HomeServicePreview scenario)
        {
            HomePage home = (HomePage)pageProvider.GetPage(typeof(HomePage))!;
            VerifyHomeServiceState(home, content, viewModel, audioInput, scenario);
        }

        presentationSource.RootVisual = null;
        window.Close();
        await Application.Current.Dispatcher.InvokeAsync(
            () => { }, DispatcherPriority.ApplicationIdle);
    }

    private static async Task VerifyGroqSettingsAsync(AiSettingsPage page, MainViewModel viewModel,
        PreviewProviderCredentialStore credentials)
    {
        ProviderSettingsViewModel providers = viewModel.Providers;
        ServiceSectionViewModel stt = providers.Sections[0];
        ServiceModelViewModel entry = stt.Entries.Single();
        stt.SelectedAddChoice = stt.AddChoices.Single(choice =>
            choice.Type == ProviderConnectionType.Groq && choice.ModelId == "whisper-large-v3-turbo");
        stt.AddModelCommand.Execute(null);
        ServiceModelViewModel added = stt.Entries.Single(model => model.Id != entry.Id);
        if (added.Endpoint != "https://api.groq.com/openai/v1" || added.ModelId != "whisper-large-v3-turbo")
        {
            throw new InvalidOperationException("Adding a Groq catalog model must prefill its endpoint and model ID.");
        }

        await added.DeleteCommand.ExecuteAsync(null);
        InterfaceLanguage originalLanguage = viewModel.Language;
        foreach (InterfaceLanguage language in new[] { InterfaceLanguage.English, InterfaceLanguage.TraditionalChinese })
        {
            viewModel.Language = language;
            await SettleLayoutAsync(page);
            if (entry.ConnectionType != ProviderConnectionType.Groq || entry.ConnectionLabelText != "Groq" ||
                !entry.IsActive || entry.IsCustomModel || !entry.SupportsPrompt || !entry.HasProcessingNotice ||
                entry.Endpoint != "https://api.groq.com/openai/v1" ||
                !entry.ModelChoices.SequenceEqual(new[] { "whisper-large-v3-turbo", "whisper-large-v3" }) ||
                !entry.ProcessingNotice.Contains("10", StringComparison.Ordinal) ||
                !entry.ProcessingNotice.Contains("224", StringComparison.Ordinal) ||
                entry.CanCopyToTranslation || entry.CanCopyToSpeech ||
                providers.Sections.Skip(1).Any(section => section.AddChoices.Any(choice => choice.Type == ProviderConnectionType.Groq)))
            {
                throw new InvalidOperationException("Groq must expose two catalog STT models, its endpoint, prompt, and batch/billing guidance in both languages.");
            }
        }

        viewModel.Language = originalLanguage;
        await SettleLayoutAsync(page);
        ComboBox models = FindVisuals<ComboBox>(page).Single(combo => ReferenceEquals(combo.ItemsSource, entry.ModelChoices));
        models.SetCurrentValue(Selector.SelectedItemProperty, "whisper-large-v3");
        if (entry.ModelId != "whisper-large-v3" || providers.State.Stt.Active?.ModelId != "whisper-large-v3")
        {
            throw new InvalidOperationException("The Groq catalog selector must update the selected STT entry.");
        }

        models.SetCurrentValue(Selector.SelectedItemProperty, "whisper-large-v3-turbo");
        entry.Prompt = "主日禮拜、耶穌。";
        if (providers.State.Resolve(ProviderCapability.Stt).Prompt != entry.Prompt)
        {
            throw new InvalidOperationException("The Groq prompt must belong to its selected STT entry.");
        }

        entry.Prompt = string.Empty;
        Wpf.Ui.Controls.PasswordBox key = FindKeyEditor(page, entry.Id)
            ?? throw new InvalidOperationException("The Groq model must have its own API key editor.");
        key.Password = "synthetic-groq-key";
        await providers.FlushCredentialsAsync();
        if (!await credentials.HasKeyAsync(entry.Id))
        {
            throw new InvalidOperationException("Groq credentials must save under the model entry ID.");
        }

        key.Password = string.Empty;
        await entry.RemoveKeyCommand.ExecuteAsync(null);
        Wpf.Ui.Controls.TextBlock notice = FindVisuals<Wpf.Ui.Controls.TextBlock>(page)
            .Single(block => block.Text == entry.ProcessingNotice);
        notice.BringIntoView();
        await SettleLayoutAsync(page);
        Console.WriteLine("PASS: Groq STT catalog selection, endpoint, prompts, localization, independent credentials, and chunk/billing guidance.");
    }

    private static void VerifyHomeServiceState(HomePage home, FrameworkElement content, MainViewModel viewModel,
        AudioInputController audioInput, HomeServicePreview scenario)
    {
        bool chinese = viewModel.UseChinese;
        string off = chinese ? "未啟用" : "Not enabled";
        string[] expected = scenario switch
        {
            HomeServicePreview.NotEnabled => [off, off, off],
            HomeServicePreview.MissingStt => [off, chinese ? "缺少 STT" : "Missing STT", off],
            _ => ["gpt-live-transcribe", off, chinese ? "缺少翻譯" : "Missing translation"]
        };
        bool canStart = scenario == HomeServicePreview.MissingTranslation;
        Wpf.Ui.Controls.Button start = (Wpf.Ui.Controls.Button)home.FindName("StartSessionButton");

        Wpf.Ui.Controls.TextBlock empty = (Wpf.Ui.Controls.TextBlock)home.FindName("EmptyTranscriptNotice");

        if (viewModel.CanStartAudio != canStart || viewModel.StartAudioCommand.CanExecute(null) != canStart ||
            start.IsEnabled != canStart || !Equals(start.Content, viewModel.StartLabel) ||
            viewModel.SttEnabled != canStart || viewModel.TranslationEnabled || viewModel.IsSpeechMode ||
            viewModel.CanStopAudio || audioInput.Snapshot.State != AudioInputState.Ready ||
            viewModel.Segments.Count != 0 || viewModel.ServiceStatuses.Count != 3)
        {
            throw new InvalidOperationException($"Home service controls do not reflect {scenario} ({viewModel.Language}).");
        }

        for (int index = 0; index < expected.Length; index++)
        {
            ServiceStatusCard card = viewModel.ServiceStatuses[index];
            if (card.Text != expected[index] || card.IsEnabled != (index == 0 && canStart))
            {
                throw new InvalidOperationException($"Incorrect {scenario} service message at index {index}: {card.Text}.");
            }


        }

        if (empty.Text != viewModel.EmptyNotice || string.IsNullOrWhiteSpace(empty.Text) ||
            (!canStart && !empty.Text.Contains(chinese ? "設定 → AI" : "Settings → AI", StringComparison.Ordinal)))
        {
            throw new InvalidOperationException("A disabled STT service must show setup guidance in the empty transcript area.");
        }

        VerifyWithinHome(start, home, content);
        VerifyWithinHome(empty, home, content);
        Console.WriteLine($"PASS: Home {scenario} ({viewModel.Language}, {content.ActualWidth:0}x{content.ActualHeight:0}) verifies service availability, rendered setup guidance, and the correct Start state.");
    }

    private static void VerifyWithinHome(FrameworkElement element, HomePage home, FrameworkElement content)
    {
        Rect bounds = element.TransformToAncestor(content).TransformBounds(new Rect(element.RenderSize));
        Rect viewport = home.TransformToAncestor(content).TransformBounds(new Rect(home.RenderSize));
        viewport.Intersect(new Rect(content.RenderSize));
        viewport.Inflate(1, 1);
        if (element.Visibility != Visibility.Visible || bounds.Width <= 0 || bounds.Height <= 0 || !viewport.Contains(bounds))
        {
            throw new InvalidOperationException($"Home element {element.Name} is hidden or clipped: {bounds}; viewport: {viewport}.");
        }

        if (element is System.Windows.Controls.TextBlock text)
        {
            System.Windows.Controls.TextBlock measured = new()
            {
                Text = text.Text,
                TextWrapping = text.TextWrapping,
                FontFamily = text.FontFamily,
                FontSize = text.FontSize,
                FontWeight = text.FontWeight,
                FontStyle = text.FontStyle,
                FontStretch = text.FontStretch,
                LineHeight = text.LineHeight,
                LineStackingStrategy = text.LineStackingStrategy,
                Padding = text.Padding
            };
            measured.Measure(new Size(text.ActualWidth, double.PositiveInfinity));
            if (text.ActualHeight + 1 < measured.DesiredSize.Height)
            {
                throw new InvalidOperationException($"Home message {text.Name} is vertically clipped: {text.ActualHeight:0.##} < {measured.DesiredSize.Height:0.##}.");
            }
        }
    }

    private static int CountCaptionButtons(DependencyObject element)
    {
        int count = element is TitleBarButton { Visibility: Visibility.Visible } ? 1 : 0;

        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(element); index++)
        {
            count += CountCaptionButtons(VisualTreeHelper.GetChild(element, index));
        }

        return count;
    }

    private static async Task VerifyHomeAudioMenuAsync(ButtonBase button, string newDeviceName,
        Action addDevice, Func<bool> selected)
    {
        ContextMenu menu = button.ContextMenu;
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
        await WaitForLiveAsync(() => menu.IsOpen && menu.Items.OfType<MenuItem>().Any(item => item.IsChecked));
        menu.IsOpen = false;
        addDevice();

        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
        await WaitForLiveAsync(() => menu.IsOpen &&
            menu.Items.OfType<MenuItem>().Any(item => Equals(item.Header, newDeviceName)));
        MenuItem device = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, newDeviceName));
        device.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, device));
        menu.IsOpen = false;
        await WaitForLiveAsync(selected);
    }

    private static async Task WaitForLiveAsync(Func<bool> condition)
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(5));
        while (!condition())
        {
            await Task.Delay(10, timeout.Token);
        }

        await Application.Current.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
    }

    private static async Task WaitForNavigationLayoutAsync(FrameworkElement content, NavigationViewItem home, bool collapsed)
    {
        // Wait for actual geometry, not just an assumed animation duration on a busy machine.
        double previous = -1;
        int stable = 0;
        for (int attempt = 0; attempt < 40; attempt++)
        {
            await Task.Delay(50);
            content.UpdateLayout();
            double width = home.ActualWidth;
            bool reached = collapsed ? width <= 60 : width >= 180;
            stable = reached && Math.Abs(width - previous) < 0.1 ? stable + 1 : 0;
            if (stable >= 2)
            {
                return;
            }

            previous = width;
        }
    }

    private static async Task VerifyPreferenceSelectionsAsync(
        MainWindow window,
        DesktopPageProvider pageProvider,
        MainViewModel viewModel,
        PreviewSettingsStore store)
    {
        SettingsPage general = (SettingsPage)pageProvider.GetPage(typeof(SettingsPage))!;
        AiSettingsPage ai = (AiSettingsPage)pageProvider.GetPage(typeof(AiSettingsPage))!;
        ComboBox themeSelector = (ComboBox)general.FindName("ThemeSelector");
        ComboBox languageSelector = (ComboBox)general.FindName("LanguageSelector");
        ComboBox voiceSelector = (ComboBox)ai.FindName("VoiceSelector");
        ComboBox inputSelector = (ComboBox)general.FindName("AudioInputSelector");
        ComboBox outputSelector = (ComboBox)general.FindName("AudioOutputSelector");
        object originalInput = inputSelector.SelectedItem;
        object originalOutput = outputSelector.SelectedItem;
        object originalOptions = viewModel.ThemeOptions;
        object originalFirstOption = viewModel.ThemeOptions[0];
        viewModel.Voice = SpeechVoice.Female;

        foreach (ThemePreference theme in Enum.GetValues<ThemePreference>())
        {
            viewModel.Theme = theme;

            foreach (InterfaceLanguage language in Enum.GetValues<InterfaceLanguage>())
            {
                languageSelector.SetCurrentValue(Selector.SelectedValueProperty, language);
                await Application.Current.Dispatcher.InvokeAsync(
                    () => { }, DispatcherPriority.ApplicationIdle);
                await viewModel.FlushSettingsAsync();

                if (!ReferenceEquals(originalOptions, viewModel.ThemeOptions) ||
                    !ReferenceEquals(originalFirstOption, viewModel.ThemeOptions[0]) ||
                    !Equals(themeSelector.SelectedValue, theme) ||
                    !Equals(languageSelector.SelectedValue, language) ||
                    !ReferenceEquals(originalInput, inputSelector.SelectedItem) ||
                    !ReferenceEquals(originalOutput, outputSelector.SelectedItem) ||
                    store.LastSaved.AudioInputDeviceId != "preview-mixer" ||
                    store.LastSaved.AudioOutputDeviceId != "preview-speaker" ||
                    viewModel.Theme != theme || viewModel.Language != language ||
                    store.LastSaved.Theme != theme || store.LastSaved.Language != language)
                {
                    throw new InvalidOperationException("Language switching cleared or changed a preference.");
                }
            }
        }

        outputSelector.SetCurrentValue(Selector.SelectedItemProperty,
            viewModel.AudioOutputDevices.Single(device => device.Id == "preview-headphones"));
        await Application.Current.Dispatcher.InvokeAsync(
            () => { }, DispatcherPriority.ApplicationIdle);
        await viewModel.FlushSettingsAsync();
        if (viewModel.SelectedAudioOutputDevice?.Id != "preview-headphones" ||
            store.LastSaved.AudioOutputDeviceId != "preview-headphones")
        {
            throw new InvalidOperationException("Selecting an audio output must update and save the selected endpoint.");
        }

        outputSelector.SetCurrentValue(Selector.SelectedItemProperty, originalOutput);
        await Application.Current.Dispatcher.InvokeAsync(
            () => { }, DispatcherPriority.ApplicationIdle);
        await viewModel.FlushSettingsAsync();

        window.NavigateTo(typeof(AiSettingsPage));
        await Application.Current.Dispatcher.InvokeAsync(
            () => { }, DispatcherPriority.ApplicationIdle);

        if (!Equals(voiceSelector.SelectedValue, SpeechVoice.Female) ||
            store.LastSaved.Voice != SpeechVoice.Female)
        {
            throw new InvalidOperationException("Language switching cleared the AI voice selection.");
        }

        Console.WriteLine("PASS: language changes preserve all theme options, selection, voice, and saved preferences.");
    }

    private static async Task VerifyAudioControlsAsync(
        DesktopPageProvider pages,
        MainViewModel viewModel,
        AudioInputController controller,
        PreviewAudioBackend backend,
        PreviewSettingsStore store)
    {
        SettingsPage general = (SettingsPage)pages.GetPage(typeof(SettingsPage))!;
        ComboBox inputSelector = (ComboBox)general.FindName("AudioInputSelector");
        await viewModel.StartAudioCommand.ExecuteAsync(null);
        await SettleLayoutAsync(general);
        if (!viewModel.StopAudioCommand.CanExecute(null) || viewModel.StartAudioCommand.CanExecute(null) ||
            viewModel.LoadPreviewCommand.CanExecute(null) || viewModel.Segments.Count != 0 || viewModel.InputLevel <= 0)
        {
            throw new InvalidOperationException("Audio controls did not enter capture state or clear sample text.");
        }

        backend.SignalPeak = 0;
        await SettleLayoutAsync(general);
        await SettleLayoutAsync(general);
        if (viewModel.InputLevel != 0 || !controller.ReadSignalLevel().IsReceivingAudio)
        {
            throw new InvalidOperationException("Silent packets must leave an empty meter while still indicating received audio.");
        }

        backend.SignalPeak = null;
        await Task.Delay(TimeSpan.FromMilliseconds(1250));
        await SettleLayoutAsync(general);
        if (viewModel.InputLevel != 0 || controller.ReadSignalLevel().IsReceivingAudio)
        {
            throw new InvalidOperationException("Missing packets must expire the receiving indicator and meter.");
        }

        backend.SignalPeak = 0.5;
        await SettleLayoutAsync(general);
        if (viewModel.InputLevel <= 0)
        {
            throw new InvalidOperationException("The meter must recover when audio packets resume.");
        }

        inputSelector.SetCurrentValue(Selector.SelectedItemProperty,
            viewModel.InputDevices.Single(device => device.Id == "preview-other"));
        await SettleLayoutAsync(general);
        await viewModel.FlushSettingsAsync();
        if (controller.Snapshot.State != AudioInputState.Ready || store.LastSaved.AudioInputDeviceId != "preview-other" ||
            viewModel.InputLevel != 0)
        {
            throw new InvalidOperationException("Changing inputs must stop capture and save the explicitly selected endpoint.");
        }

        await viewModel.StartAudioCommand.ExecuteAsync(null);
        backend.Devices.RemoveAll(device => device.Id == "preview-other");
        await controller.RefreshAsync();
        await SettleLayoutAsync(general);
        if (viewModel.StartAudioCommand.CanExecute(null) || viewModel.StopAudioCommand.CanExecute(null) ||
            viewModel.SelectedInputDevice?.Id != "preview-other")
        {
            throw new InvalidOperationException("An unavailable device must stay selected without enabling capture.");
        }

        backend.Devices.Add(new("preview-other", "Sample alternate input"));
        await controller.RefreshAsync();
        await SettleLayoutAsync(general);
        if (!viewModel.StartAudioCommand.CanExecute(null) || viewModel.StopAudioCommand.CanExecute(null))
        {
            throw new InvalidOperationException("Device reconnection must require an explicit Start.");
        }

        inputSelector.SetCurrentValue(Selector.SelectedItemProperty,
            viewModel.InputDevices.Single(device => device.Id == "preview-mixer"));
        await SettleLayoutAsync(general);
        await viewModel.StartAudioCommand.ExecuteAsync(null);
        await viewModel.StopAudioCommand.ExecuteAsync(null);
        await SettleLayoutAsync(general);
        if (viewModel.InputLevel != 0)
        {
            throw new InvalidOperationException("Stop must clear the input meter.");
        }

        viewModel.LoadPreviewCommand.Execute(null);
        Console.WriteLine("PASS: fake audio verifies controls, device loss, meter signal/silence/no-packets, and clearing on Stop/input changes.");
    }

    private static void TogglePane(NavigationView navigation)
    {
        Wpf.Ui.Controls.Button toggle = (Wpf.Ui.Controls.Button)
            navigation.Template.FindName("PART_ToggleButton", navigation);
        toggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, toggle));
    }

    private static async Task VerifyProviderSettingsAsync(MainWindow window, DesktopPageProvider pages,
        MainViewModel viewModel, PreviewProviderCredentialStore credentials, PreviewSettingsStore store)
    {
        window.NavigateTo(typeof(AiSettingsPage));
        AiSettingsPage page = (AiSettingsPage)pages.GetPage(typeof(AiSettingsPage))!;
        ProviderSettingsViewModel providers = viewModel.Providers;
        ProviderConfiguration initial = providers.State;
        ServiceSectionViewModel stt = providers.Sections[0];
        ServiceSectionViewModel translation = providers.Sections[1];
        ServiceSectionViewModel speech = providers.Sections[2];
        await SettleLayoutAsync(page);
        stt.SelectedAddChoice = stt.AddChoices.Single(choice =>
            choice.Type == ProviderConnectionType.AzureSpeech && choice.ModelId == "standard-realtime");
        stt.AddModelCommand.Execute(null);
        ServiceModelViewModel azure = stt.Entries.Single(entry => entry.ConnectionType == ProviderConnectionType.AzureSpeech);
        azure.IsActive = true;
        foreach (InterfaceLanguage language in Enum.GetValues<InterfaceLanguage>())
        {
            viewModel.Language = language;
            await SettleLayoutAsync(page);
            if (providers.State.Stt.ActiveId != azure.Id || !azure.IsActive || azure.SupportsPrompt ||
                providers.State.Translation != initial.Translation || providers.State.SpeechGeneration != initial.SpeechGeneration)
            {
                throw new InvalidOperationException("Each service must keep its own models and selection through localization.");
            }
        }

        ServiceModelViewModel translationEntry = translation.Entries.Single();
        translationEntry.Prompt = "Preview prompt";
        if (!translationEntry.SupportsPrompt || providers.State.Translation.Models[0].Prompt != "Preview prompt")
        {
            throw new InvalidOperationException("A prompt-capable model must store its prompt inside its own service section.");
        }

        translation.SelectedAddChoice = translation.AddChoices.Single(choice => choice.Type == ProviderConnectionType.OpenAiCompatible);
        translation.AddModelCommand.Execute(null);
        await SettleLayoutAsync(page);
        ServiceModelViewModel customEntry = translation.Entries.Single(entry => entry.IsCustomModel);
        customEntry.Endpoint = "https://custom.example/v1";
        customEntry.ModelId = "custom-chat";
        customEntry.IsActive = true;
        Guid custom = customEntry.Id;
        if (providers.State.Translation.ActiveId != custom || providers.State.Translation.Models.Length != 2 ||
            !customEntry.SupportsPrompt)
        {
            throw new InvalidOperationException("Adding a custom OpenAI-compatible model must stay within its section and support prompts.");
        }

        TabView tabs = (TabView)page.FindName("AiTabs");
        if (tabs.Style?.BasedOn is null || tabs.Items.Count != 3)
        {
            throw new InvalidOperationException("AI settings need three service content panes that retain the WPF-UI base styles.");
        }

        ListBox serviceCards = (ListBox)page.FindName("ServiceStatusList");
        serviceCards.SelectedIndex = 1;
        await SettleLayoutAsync(page);
        if (tabs.SelectedIndex != 1 || serviceCards.Items.Count != 3)
        {
            throw new InvalidOperationException("Service cards must switch the settings content.");
        }
        await SettleLayoutAsync(page);
        Wpf.Ui.Controls.PasswordBox keyEditor = FindKeyEditor(page, custom)
            ?? throw new InvalidOperationException("Each model card must expose its own API key editor.");
        keyEditor.Password = "synthetic-custom-key";
        await providers.FlushCredentialsAsync();
        if (!await credentials.HasKeyAsync(custom))
        {
            throw new InvalidOperationException("The password editor did not save the API key.");
        }

        await customEntry.CopyToSpeechCommand.ExecuteAsync(null);
        await SettleLayoutAsync(page);
        ServiceModelViewModel copied = speech.Entries.Single(entry => entry.IsCustomModel);
        if (copied.Id == custom || copied.ModelId != "custom-chat" || !await credentials.HasKeyAsync(copied.Id) ||
            copied.Prompt.Length != 0)
        {
            throw new InvalidOperationException("Copying must create an independent entry in the target service and copy its key.");
        }

        customEntry.IsActive = false;
        if (providers.State.Translation.ActiveId is not null || viewModel.TranslationEnabled || viewModel.IsSpeechMode ||
            viewModel.ServiceStatuses[1].IsEnabled || viewModel.ServiceStatuses[2].IsEnabled ||
            string.IsNullOrWhiteSpace(viewModel.ServiceStatuses[2].Text))
        {
            throw new InvalidOperationException("Leaving translation unselected must disable it and make speech report the missing translation.");
        }

        customEntry.IsActive = true;
        azure.IsActive = false;
        if (providers.State.Stt.ActiveId is not null || viewModel.SttEnabled || viewModel.CanStartAudio ||
            viewModel.ServiceStatuses[0].IsEnabled || viewModel.ServiceStatuses[1].IsEnabled ||
            string.IsNullOrWhiteSpace(viewModel.EmptyNotice))
        {
            throw new InvalidOperationException("Leaving STT unselected must disable it, block Start, and report it on Home.");
        }

        azure.IsActive = true;
        if (!viewModel.SttEnabled || !viewModel.TranslationEnabled || !viewModel.IsSpeechMode)
        {
            throw new InvalidOperationException("Selecting the models again must enable all three services.");
        }

        tabs.SelectedIndex = 0;
        Guid builtIn = translationEntry.Id;
        credentials.FailWrites = true;
        providers.QueueApiKey(builtIn, "synthetic-built-in-key");
        await providers.FlushCredentialsAsync();
        if (string.IsNullOrWhiteSpace(providers.Status) || await credentials.HasKeyAsync(builtIn))
        {
            throw new InvalidOperationException("Credential failures must be visible and must not claim a stored key.");
        }

        credentials.FailWrites = false;
        providers.QueueApiKey(builtIn, "synthetic-built-in-key");
        await providers.FlushCredentialsAsync();
        await translationEntry.RemoveKeyCommand.ExecuteAsync(null);
        await customEntry.DeleteCommand.ExecuteAsync(null);
        await copied.DeleteCommand.ExecuteAsync(null);
        await azure.DeleteCommand.ExecuteAsync(null);
        await viewModel.FlushSettingsAsync();
        if (providers.State.AllModels.Any(entry => entry.Id == custom || entry.Id == copied.Id) ||
            await credentials.HasKeyAsync(custom) || await credentials.HasKeyAsync(copied.Id) ||
            providers.State.Translation.ActiveId is not null || providers.State.Stt.Models.Length != 1 ||
            System.Text.Json.JsonSerializer.Serialize(store.LastSaved).Contains("synthetic-", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Deleting a model must release its credential; settings must not contain API keys.");
        }

        translationEntry.IsActive = true;
        stt.Entries.Single().IsActive = true;
        Console.WriteLine("PASS: per-service model management, prompts, custom models, copying, localization, credential editing/failures, deletion, and secret-free settings.");
    }

    private static IEnumerable<T> FindVisuals<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match)
        {
            yield return match;
        }

        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            foreach (T child in FindVisuals<T>(VisualTreeHelper.GetChild(root, index)))
            {
                yield return child;
            }
        }
    }

    private static Wpf.Ui.Controls.PasswordBox? FindKeyEditor(DependencyObject root, Guid id)
    {
        if (root is Wpf.Ui.Controls.PasswordBox { DataContext: ServiceModelViewModel entry } editor && entry.Id == id)
        {
            return editor;
        }

        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            Wpf.Ui.Controls.PasswordBox? found = FindKeyEditor(VisualTreeHelper.GetChild(root, index), id);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    private static async Task VerifyPaneToggleAsync(NavigationView navigation)
    {
        TogglePane(navigation);
        await Task.Delay(TimeSpan.FromMilliseconds(250));

        if (navigation.IsPaneOpen)
        {
            throw new InvalidOperationException("The sidebar toggle did not collapse the pane.");
        }

        TogglePane(navigation);
        await Task.Delay(TimeSpan.FromMilliseconds(250));

        if (!navigation.IsPaneOpen)
        {
            throw new InvalidOperationException("The sidebar toggle did not expand the pane.");
        }

        Console.WriteLine("PASS: the library toggle collapses and expands the sidebar.");
    }

    private static async Task VerifySettingsHeaderAsync(
        MainWindow window,
        NavigationView navigation,
        MainViewModel viewModel)
    {
        NavigationViewItem header = (NavigationViewItem)window.FindName("SettingsNavigationItem");
        NavigationViewItem ai = (NavigationViewItem)window.FindName("AiNavigationItem");
        window.NavigateTo(typeof(HomePage));
        header.SetCurrentValue(NavigationViewItem.IsExpandedProperty, false);

        await InvokeNavigationItemAsync(header);

        if (!header.IsExpanded || !ReferenceEquals(navigation.SelectedItem, header) ||
            !viewModel.IsSettingsPage || viewModel.IsAiSettingsPage)
        {
            throw new InvalidOperationException("Settings must expand and open General on its first click.");
        }

        await InvokeNavigationItemAsync(header);

        if (header.IsExpanded || !ReferenceEquals(navigation.SelectedItem, header) ||
            !viewModel.IsSettingsPage || viewModel.IsAiSettingsPage)
        {
            throw new InvalidOperationException("Settings must collapse while remaining on General.");
        }

        await InvokeNavigationItemAsync(header);
        await InvokeNavigationItemAsync(ai);

        if (!header.IsExpanded || !ReferenceEquals(navigation.SelectedItem, ai) ||
            !viewModel.IsAiSettingsPage)
        {
            throw new InvalidOperationException("The AI child must open its retained settings page.");
        }

        await InvokeNavigationItemAsync(header);

        if (header.IsExpanded || !ReferenceEquals(navigation.SelectedItem, header) ||
            !viewModel.IsSettingsPage || viewModel.IsAiSettingsPage || viewModel.Segments.Count != 3)
        {
            throw new InvalidOperationException("Clicking Settings from AI must open General and collapse the group.");
        }

        Console.WriteLine("PASS: Settings header clicks navigate to General and toggle expansion; AI remains its only child.");
    }

    private static async Task InvokeNavigationItemAsync(NavigationViewItem item)
    {
        // WPF-UI's automation peer exposes selection, not Invoke. This diagnostic-only
        // hook exercises the real protected click behavior, including expansion and navigation.
        MethodInfo click = typeof(NavigationViewItem).GetMethod(
            "OnClick", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("The navigation control's click hook is unavailable.");
        click.Invoke(item, null);
        await Application.Current.Dispatcher.InvokeAsync(
            () => { }, DispatcherPriority.ApplicationIdle);
        await Task.Delay(TimeSpan.FromMilliseconds(250));
    }

    private static async Task SettleLayoutAsync(FrameworkElement content)
    {
        await Application.Current.Dispatcher.InvokeAsync(
            () => { }, DispatcherPriority.ApplicationIdle);
        await Task.Delay(TimeSpan.FromMilliseconds(250));
        content.UpdateLayout();
    }

    private sealed class PreviewSettingsStore(AppSettings settings) : ISettingsStore
    {
        public AppSettings LastSaved { get; private set; } = settings;

        public Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult(LastSaved);
        }

        public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
        {
            LastSaved = settings;
            return Task.CompletedTask;
        }
    }

    private sealed class PreviewStorageLocations : IStorageLocations
    {
        public string DataDirectory => "Preview only — user settings are not accessed";
        public string SettingsFile => string.Empty;
    }
}
