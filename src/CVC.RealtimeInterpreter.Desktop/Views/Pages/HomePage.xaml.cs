using System.Windows;
using System.Windows.Controls;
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
