namespace CVC.RealtimeInterpreter.Core.Audio;

public interface IAudioPlaybackService
{
    Task PlayAsync(ReadOnlyMemory<byte> waveAudio, string? outputDeviceId, CancellationToken cancellationToken);
}

public interface IAudioOutputLevelSource
{
    AudioSignalLevel ReadSignalLevel();
}

public interface IAudioOutputMuteControl
{
    bool IsMuted
    {
        get; set;
    }
}

public sealed record AudioOutputDevice(string? Id, string Name, bool IsAvailable = true);

public interface IAudioOutputDeviceProvider
{
    Task<IReadOnlyList<AudioOutputDevice>> GetDevicesAsync(CancellationToken cancellationToken = default);
}
