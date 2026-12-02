using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace CVC.RealtimeInterpreter.Desktop.Views.Controls;

/// <summary>A page-top message that can shrink to a single icon button.</summary>
public partial class CollapsibleNotice : UserControl
{
    public static readonly DependencyProperty MessageProperty = DependencyProperty.Register(
        nameof(Message), typeof(string), typeof(CollapsibleNotice),
        new PropertyMetadata(string.Empty, (d, _) => ((CollapsibleNotice)d).Refresh()));

    public static readonly DependencyProperty IsExpandedProperty = DependencyProperty.Register(
        nameof(IsExpanded), typeof(bool), typeof(CollapsibleNotice),
        new PropertyMetadata(true, (d, _) => ((CollapsibleNotice)d).Refresh()));

    public static readonly DependencyProperty CollapseTextProperty = DependencyProperty.Register(
        nameof(CollapseText), typeof(string), typeof(CollapsibleNotice),
        new PropertyMetadata(string.Empty, (d, _) => ((CollapsibleNotice)d).Refresh()));

    public static readonly DependencyProperty ExpandTextProperty = DependencyProperty.Register(
        nameof(ExpandText), typeof(string), typeof(CollapsibleNotice),
        new PropertyMetadata(string.Empty, (d, _) => ((CollapsibleNotice)d).Refresh()));

    public CollapsibleNotice()
    {
        InitializeComponent();
        Refresh();
    }

    public string Message
    {
        get => (string)GetValue(MessageProperty);
        set => SetValue(MessageProperty, value);
    }

    public bool IsExpanded
    {
        get => (bool)GetValue(IsExpandedProperty);
        set => SetValue(IsExpandedProperty, value);
    }

    public string CollapseText
    {
        get => (string)GetValue(CollapseTextProperty);
        set => SetValue(CollapseTextProperty, value);
    }

    public string ExpandText
    {
        get => (string)GetValue(ExpandTextProperty);
        set => SetValue(ExpandTextProperty, value);
    }

    private void Refresh()
    {
        if (MessageText is null)
        {
            return;
        }

        MessageText.Text = Message;
        ExpandedPanel.Visibility = IsExpanded ? Visibility.Visible : Visibility.Collapsed;
        CollapsedButton.Visibility = IsExpanded ? Visibility.Collapsed : Visibility.Visible;
        CollapsedButton.ToolTip = string.IsNullOrEmpty(ExpandText) ? Message : ExpandText + "\n" + Message;
        CollapseButton.ToolTip = CollapseText;
        AutomationProperties.SetName(CollapsedButton, ExpandText);
        AutomationProperties.SetName(CollapseButton, CollapseText);
    }

    private void Collapse_Click(object sender, RoutedEventArgs e)
    {
        IsExpanded = false;
    }

    private void Expand_Click(object sender, RoutedEventArgs e)
    {
        IsExpanded = true;
    }
}
