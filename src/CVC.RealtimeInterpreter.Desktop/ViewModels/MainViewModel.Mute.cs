namespace CVC.RealtimeInterpreter.Desktop.ViewModels;

[Flags]
public enum MuteHoldSource
{
    Pointer = 1,
    Shortcut = 2,
    Space = 4,
    Enter = 8
}

public partial class MainViewModel
{
    private MuteHoldSource muteHolds;

    public bool IsOutputMuted => muteHolds != 0;
    public string MuteLabel => IsOutputMuted
        ? UseChinese ? "靜音中（放開恢復）" : "Muted (release to restore)"
        : UseChinese ? "按住靜音 (F8)" : "Hold to mute (F8)";
    public string MuteHelp => UseChinese
        ? "按住此按鈕或 F8 暫時靜音 AI 語音輸出，放開即恢復。快捷鍵在此視窗使用中生效；逐字稿與翻譯繼續，靜音期間的語音不會補播。"
        : "Hold this button or F8 to mute AI speech output; release to restore. The shortcut works while this window is active. Transcription and translation continue; muted speech is not replayed.";
    public string MuteToolTip => $"{MuteLabel}\n{MuteHelp}";

    public void SetMuteHeld(MuteHoldSource source, bool held)
    {
        muteHolds = held ? muteHolds | source : muteHolds & ~source;
        ApplyMuteState();
    }

    public void ReleaseMute()
    {
        muteHolds = 0;
        ApplyMuteState();
    }

    private void ApplyMuteState()
    {
        if (audioOutputDeviceProvider is Core.Audio.IAudioOutputMuteControl control)
        {
            control.IsMuted = IsOutputMuted;
        }

        if (IsOutputMuted)
        {
            OutputLevel = 0;
        }

        OnPropertyChanged(nameof(IsOutputMuted));
        OnPropertyChanged(nameof(MuteLabel));
        OnPropertyChanged(nameof(MuteToolTip));
        OnPropertyChanged(nameof(OutputSignalStatus));
        OnPropertyChanged(nameof(OutputDestinationDetails));
    }
}
