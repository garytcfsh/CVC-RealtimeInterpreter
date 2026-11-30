using System.IO;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using CVC.RealtimeInterpreter.Core.Audio;

namespace CVC.RealtimeInterpreter.Core.Platforms.Windows;

public sealed class WindowsAudioPlaybackService : IAudioPlaybackService, IAudioOutputDeviceProvider
{
    public Task<IReadOnlyList<AudioOutputDevice>> GetDevicesAsync(CancellationToken cancellationToken = default) =>
        Task.Run<IReadOnlyList<AudioOutputDevice>>(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using MMDeviceEnumerator enumerator = new();
                using MMDeviceCollection devices = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
                List<AudioOutputDevice> results = [new(null, "Windows default")];
                foreach (MMDevice device in devices)
                {
                    using (device)
                    {
                        results.Add(new(device.ID, device.FriendlyName));
                    }
                }

                return results.OrderBy(device => device.Id is null ? 0 : 1)
                    .ThenBy(device => device.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
            }
            catch (Exception exception) when (WindowsAudioInputBackend.IsAudioException(exception))
            {
                throw new IOException("Could not enumerate audio output devices.", exception);
            }
        }, cancellationToken);

    public async Task PlayAsync(ReadOnlyMemory<byte> waveAudio, string? outputDeviceId,
        CancellationToken cancellationToken)
    {
        try
        {
            await PlayCoreAsync(waveAudio, outputDeviceId, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (WindowsAudioInputBackend.IsAudioException(exception))
        {
            throw new IOException("Audio playback failed.", exception);
        }
    }

    private static async Task PlayCoreAsync(ReadOnlyMemory<byte> waveAudio, string? outputDeviceId,
        CancellationToken cancellationToken)
    {
        using MemoryStream data = new(waveAudio.ToArray(), writable: false);
        using WaveFileReader reader = new(data);
        using MMDeviceEnumerator? enumerator = outputDeviceId is null ? null : new MMDeviceEnumerator();
        using MMDevice? device = outputDeviceId is null ? null : enumerator!.GetDevice(outputDeviceId);
        WasapiPlayerBuilder builder = new WasapiPlayerBuilder()
            .WithSharedMode()
            .WithEventSync()
            .WithLatency(100);
        if (device is not null)
        {
            if (device.State != DeviceState.Active || device.DataFlow != DataFlow.Render)
            {
                throw new IOException("The selected audio output device is unavailable.");
            }

            builder = builder.WithDevice(device);
        }

        await using WasapiPlayer output = builder.Build();
        TaskCompletionSource<Exception?> stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
        EventHandler<StoppedEventArgs> handler = (_, args) => stopped.TrySetResult(args.Exception);
        output.PlaybackStopped += handler;
        try
        {
            output.Init(reader);
            cancellationToken.ThrowIfCancellationRequested();
            output.Play();
            using CancellationTokenRegistration registration = cancellationToken.Register(output.Stop);
            Exception? error = await stopped.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            if (error is not null)
            {
                throw new IOException("Audio playback failed.", error);
            }
        }
        finally
        {
            output.PlaybackStopped -= handler;
        }
    }
}
