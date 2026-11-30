using System.Windows;
using System.Windows.Controls;
using System.Collections.Specialized;
using System.Windows.Threading;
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
        TranscriptScroller.ScrollChanged += TranscriptScrollChanged;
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
