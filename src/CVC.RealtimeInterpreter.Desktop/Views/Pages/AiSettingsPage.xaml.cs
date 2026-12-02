using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using CVC.RealtimeInterpreter.Desktop.ViewModels;

namespace CVC.RealtimeInterpreter.Desktop.Views.Pages;

public partial class AiSettingsPage : Page
{
    private readonly ProviderSettingsViewModel providers;

    public AiSettingsPage(MainViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
        providers = viewModel.Providers;
        Unloaded += (_, _) => ClearKeyEditors(this);
    }

    private void ApiKeyEditor_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (sender is Wpf.Ui.Controls.PasswordBox editor && editor.DataContext is ServiceModelViewModel entry)
        {
            providers.QueueApiKey(entry.Id, editor.Password);
        }
    }

    // Secrets are never read back into the UI, so leaving the page drops anything still typed.
    private static void ClearKeyEditors(DependencyObject element)
    {
        if (element is Wpf.Ui.Controls.PasswordBox editor)
        {
            editor.Password = string.Empty;
        }

        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(element); index++)
        {
            ClearKeyEditors(VisualTreeHelper.GetChild(element, index));
        }
    }

    private async void TestAudioStt_Click(object sender, RoutedEventArgs e)
    {
        OpenFileDialog dialog = new()
        {
            Title = providers.TestAudioSttLabel,
            Filter = "Audio files (*.m4a;*.mp3;*.wav;*.wma;*.aac)|*.m4a;*.mp3;*.wav;*.wma;*.aac|All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog() == true)
        {
            await providers.TestAudioSttCommand.ExecuteAsync(dialog.FileName);
        }
    }
}
