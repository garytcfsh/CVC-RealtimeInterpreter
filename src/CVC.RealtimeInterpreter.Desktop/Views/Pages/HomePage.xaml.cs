using System.Windows;
using System.IO;
using System.Text;
using Microsoft.Win32;
using CVC.RealtimeInterpreter.Core.Transcripts;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Collections.Specialized;
using System.Windows.Threading;
using System.Windows.Input;
using CVC.RealtimeInterpreter.Desktop.ViewModels;

namespace CVC.RealtimeInterpreter.Desktop.Views.Pages;

public partial class HomePage : Page
{
    private readonly MainViewModel viewModel;
    private bool followingLive = true;

    public HomePage(MainViewModel viewModel)
    {
        this.viewModel = viewModel;
        DataContext = viewModel;
        InitializeComponent();
        Loaded += (_, _) => viewModel.Segments.CollectionChanged += SegmentsChanged;
        Unloaded += (_, _) => viewModel.Segments.CollectionChanged -= SegmentsChanged;
        Unloaded += (_, _) => viewModel.ReleaseMute();
        TranscriptScroller.ScrollChanged += TranscriptScrollChanged;
    }

    private void AudioDeviceMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { ContextMenu: { } menu } button)
        {
            menu.PlacementTarget = button;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }

    private async void AudioDeviceMenu_Opened(object sender, RoutedEventArgs e)
    {
        ContextMenu menu = (ContextMenu)sender;
        bool isInput = ReferenceEquals(menu, InputDeviceMenuButton.ContextMenu);
        MenuItem loading = new()
        {
            Header = viewModel.UseChinese ? "正在更新裝置…" : "Refreshing devices…",
            IsEnabled = false
        };
        menu.Items.Clear();
        menu.Items.Add(loading);
        var refresh = isInput ? viewModel.RefreshInputsCommand : viewModel.RefreshAudioOutputsCommand;
        await (refresh.IsRunning ? refresh.ExecutionTask! : refresh.ExecuteAsync(null));
        if (!menu.IsOpen || !menu.Items.Contains(loading))
        {
            return;
        }

        menu.Items.Clear();
        if (isInput)
        {
            foreach (var device in viewModel.InputDevices)
            {
                AddDeviceMenuItem(menu, device.Name, device.Id == viewModel.SelectedInputDevice?.Id, () =>
                {
                    if (viewModel.CanChangeInput)
                    {
                        viewModel.SelectedInputDevice = viewModel.InputDevices.FirstOrDefault(input => input.Id == device.Id);
                    }
                });
            }
        }
        else
        {
            foreach (var device in viewModel.AudioOutputDevices)
            {
                AddDeviceMenuItem(menu, device.Name, device == viewModel.SelectedAudioOutputDevice, () =>
                    viewModel.SelectedAudioOutputDevice = viewModel.AudioOutputDevices.FirstOrDefault(output => output.Id == device.Id),
                    device.IsAvailable);
            }
        }

        if (menu.Items.Count == 0)
        {
            menu.Items.Add(new MenuItem
            {
                Header = viewModel.AudioStatus,
                IsEnabled = false
            });
        }
    }

    private static void AddDeviceMenuItem(ContextMenu menu, string name, bool selected, Action select, bool available = true)
    {
        MenuItem item = new()
        {
            Header = name.Replace("_", "__", StringComparison.Ordinal),
            IsCheckable = true,
            IsChecked = selected,
            IsEnabled = available
        };
        item.Click += (_, _) => select();
        menu.Items.Add(item);
    }

    private void Mute_PointerDown(object sender, MouseButtonEventArgs e)
    {
        HoldMuteButton.Focus();
        if (HoldMuteButton.CaptureMouse())
        {
            viewModel.SetMuteHeld(MuteHoldSource.Pointer, true);
        }

        e.Handled = true;
    }

    private void Mute_PointerUp(object sender, MouseButtonEventArgs e)
    {
        viewModel.SetMuteHeld(MuteHoldSource.Pointer, false);
        HoldMuteButton.ReleaseMouseCapture();
        e.Handled = true;
    }

    private void Mute_LostMouseCapture(object sender, MouseEventArgs e)
    {
        viewModel.SetMuteHeld(MuteHoldSource.Pointer, false);
    }

    private void Mute_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Space or Key.Enter)
        {
            viewModel.SetMuteHeld(e.Key == Key.Space ? MuteHoldSource.Space : MuteHoldSource.Enter, true);
            e.Handled = true;
        }
    }

    private void Mute_KeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Space or Key.Enter)
        {
            viewModel.SetMuteHeld(e.Key == Key.Space ? MuteHoldSource.Space : MuteHoldSource.Enter, false);
            e.Handled = true;
        }
    }

    private void Mute_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        viewModel.SetMuteHeld(MuteHoldSource.Space | MuteHoldSource.Enter, false);
    }

    private async void SaveTranscript_Click(object sender, RoutedEventArgs e)
    {
        string text = PlainTextTranscriptExporter.Format(viewModel.Segments.ToArray());
        string title = viewModel.SaveTranscriptLabel;
        if (string.IsNullOrWhiteSpace(text))
        {
            MessageBox.Show(Window.GetWindow(this),
                viewModel.UseChinese ? "尚無已完成的文字可儲存。" : "There is no completed text to save.", title);
            return;
        }

        SaveFileDialog dialog = new()
        {
            Title = title,
            Filter = "Text files (*.txt)|*.txt",
            DefaultExt = ".txt",
            AddExtension = true,
            FileName = $"transcript-{DateTime.Now:yyyyMMdd-HHmmss}.txt"
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true)
        {
            return;
        }

        SaveTranscriptButton.IsEnabled = false;
        string temporaryPath = Path.Combine(Path.GetDirectoryName(dialog.FileName)!, $".{Guid.NewGuid():N}.tmp");
        try
        {
            await File.WriteAllTextAsync(temporaryPath, text, new UTF8Encoding(true));
            File.Move(temporaryPath, dialog.FileName, overwrite: true);
            MessageBox.Show(Window.GetWindow(this),
                (viewModel.UseChinese ? "文字已儲存：" : "Text saved: ") + dialog.FileName, title);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(Window.GetWindow(this),
                (viewModel.UseChinese ? "無法儲存文字，請重試或選擇其他位置：" : "Could not save text. Retry or choose another location: ") + exception.Message,
                title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            SaveTranscriptButton.IsEnabled = true;
            try
            {
                File.Delete(temporaryPath);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Cleanup must not obscure the export result.
            }
        }
    }

    private void ReturnToLive_Click(object sender, RoutedEventArgs e)
    {
        followingLive = true;
        TranscriptScroller.ScrollToEnd();
    }

    private void SegmentsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            followingLive = true;
        }

        if (followingLive)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            {
                if (followingLive)
                {
                    TranscriptScroller.ScrollToEnd();
                }
            });
        }
    }

    private void TranscriptScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (e.ExtentHeightChange == 0 && e.VerticalChange != 0)
        {
            followingLive = TranscriptScroller.ScrollableHeight - TranscriptScroller.VerticalOffset <= 2;
        }
    }
}
