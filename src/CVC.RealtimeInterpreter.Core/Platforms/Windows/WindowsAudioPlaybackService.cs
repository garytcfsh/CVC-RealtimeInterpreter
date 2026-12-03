using System.IO;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using CVC.RealtimeInterpreter.Core.Audio;

namespace CVC.RealtimeInterpreter.Core.Platforms.Windows;

public sealed class WindowsAudioPlaybackService : IAudioPlaybackProgressService, IAudioOutputDeviceProvider, IAudioOutputLevelSource, IAudioOutputMuteControl
{
    private AudioSignalMeter? outputMeter;
    private readonly AudioOutputMuteControl muteControl = new();

    public bool IsMuted
    {
        get => muteControl.IsMuted;
        set => muteControl.IsMuted = value;
    }

    public AudioSignalLevel ReadSignalLevel() => Volatile.Read(ref outputMeter)?.Read() ?? AudioSignalLevel.Empty;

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

    public Task PlayAsync(ReadOnlyMemory<byte> waveAudio, string? outputDeviceId,
        CancellationToken cancellationToken) => PlayAsync(waveAudio, outputDeviceId, cancellationToken, _ => { });

    public async Task PlayAsync(ReadOnlyMemory<byte> waveAudio, string? outputDeviceId,
        CancellationToken cancellationToken, Action<AudioPlaybackProgress> progress)
    {
        try
        {
            await PlayCoreAsync(waveAudio, outputDeviceId, cancellationToken, progress).ConfigureAwait(false);
        }
        catch (Exception exception) when (WindowsAudioInputBackend.IsAudioException(exception))
        {
            throw new IOException("Audio playback failed.", exception);
        }
    }

    private async Task PlayCoreAsync(ReadOnlyMemory<byte> waveAudio, string? outputDeviceId,
        CancellationToken cancellationToken, Action<AudioPlaybackProgress> progress)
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
        AudioSignalMeter meter = new();
        AudioPlaybackTimeline timeline = new(reader.WaveFormat.AverageBytesPerSecond, reader.TotalTime);
        Volatile.Write(ref outputMeter, meter);
        try
        {
            output.Init(new MeteredWaveProvider(reader, meter, muteControl, timeline));
            cancellationToken.ThrowIfCancellationRequested();
            output.Play();
            using CancellationTokenRegistration registration = cancellationToken.Register(output.Stop);
            progress(timeline.Read(TimeSpan.Zero));
            while (!stopped.Task.IsCompleted)
            {
                await Task.WhenAny(stopped.Task, Task.Delay(50, cancellationToken)).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (!stopped.Task.IsCompleted)
                {
                    // GetPosition is in the OUTPUT format, which may differ from the WAV format.
                    TimeSpan position = TimeSpan.FromSeconds(output.GetPosition() /
                        (double)output.OutputWaveFormat.AverageBytesPerSecond);
                    progress(timeline.Read(position));
                }
            }

            Exception? error = await stopped.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            if (error is not null)
            {
                throw new IOException("Audio playback failed.", error);
            }

            cancellationToken.ThrowIfCancellationRequested();
            progress(timeline.Read(reader.TotalTime));
        }
        finally
        {
            output.Stop();
            Interlocked.CompareExchange(ref outputMeter, null, meter);
            output.PlaybackStopped -= handler;
        }
    }

    private sealed class MeteredWaveProvider(IWaveProvider source, AudioSignalMeter meter,
        AudioOutputMuteControl muteControl, AudioPlaybackTimeline timeline) : IWaveProvider
    {
        public WaveFormat WaveFormat => source.WaveFormat;

        public int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public int Read(Span<byte> buffer)
        {
            int read = source.Read(buffer);
            AudioSampleEncoding encoding = WaveFormat.Encoding switch
            {
                WaveFormatEncoding.Pcm => AudioSampleEncoding.Pcm,
                WaveFormatEncoding.IeeeFloat => AudioSampleEncoding.Float,
                _ => (AudioSampleEncoding)(-1)
            };
            AudioInputFormat format = new(WaveFormat.SampleRate, WaveFormat.Channels, WaveFormat.BitsPerSample, encoding);
            bool muted = muteControl.Apply(buffer[..read], format);
            timeline.RecordSamples(read, muted);
            meter.Measure(buffer[..read], format);
            return read;
        }
    }
}
