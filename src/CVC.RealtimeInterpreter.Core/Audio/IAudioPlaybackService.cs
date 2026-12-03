namespace CVC.RealtimeInterpreter.Core.Audio;

public interface IAudioPlaybackService
{
    Task PlayAsync(ReadOnlyMemory<byte> waveAudio, string? outputDeviceId, CancellationToken cancellationToken);
}

public sealed record AudioMutedRange(TimeSpan Start, TimeSpan End);

/// <summary>Device-clock position and cumulative ranges of samples silenced by this application.</summary>
public sealed record AudioPlaybackProgress(TimeSpan Position, TimeSpan Duration, IReadOnlyList<AudioMutedRange> MutedRanges);

public interface IAudioPlaybackProgressService : IAudioPlaybackService
{
    Task PlayAsync(ReadOnlyMemory<byte> waveAudio, string? outputDeviceId, CancellationToken cancellationToken,
        Action<AudioPlaybackProgress> progress);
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
