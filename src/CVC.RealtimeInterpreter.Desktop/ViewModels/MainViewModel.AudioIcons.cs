using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CVC.RealtimeInterpreter.Core.Audio;
using CVC.RealtimeInterpreter.Desktop.Services;

namespace CVC.RealtimeInterpreter.Desktop.ViewModels;

public partial class MainViewModel
{
    private string? iconInputId;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasInputApplicationIcon))]
    private ImageSource? inputApplicationIcon;

    public bool HasInputApplicationIcon => InputApplicationIcon is not null;
    public bool IsApplicationInput => ApplicationAudioInputId.TryParse(audioSnapshot.SelectedDeviceId ?? string.Empty, out _);
    public string InputSourceDetails => $"{InputLabel}: {SelectedInputDevice?.Name ?? (UseChinese ? "尚未選擇" : "Not selected")}\n{AudioStatus}\n{InputSignalStatus}";
    public string OutputDestinationDetails => $"{OutputLabel}: {SelectedAudioOutputDevice?.Name ?? (UseChinese ? "Windows 預設" : "Windows default")}\n{AudioOutputStatus}\n{OutputSignalStatus}";
    public bool HasAudioInputWarning => audioSnapshot.State is AudioInputState.NoSelection or AudioInputState.Unavailable or AudioInputState.Error;

    private async Task RefreshInputIconAsync()
    {
        string? id = audioSnapshot.SelectedDeviceId;
        if (iconInputId == id)
        {
            return;
        }

        iconInputId = id;
        InputApplicationIcon = null;
        if (id is not null && ApplicationAudioInputId.TryParse(id, out ApplicationAudioInputId? app))
        {
            ImageSource? icon = await Task.Run(() => ApplicationAudioIconLoader.Load(app!));
            if (!closing && iconInputId == id)
            {
                InputApplicationIcon = icon;
            }
        }
    }
}
