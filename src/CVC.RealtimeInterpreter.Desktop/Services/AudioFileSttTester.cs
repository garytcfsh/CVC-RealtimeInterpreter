using System.IO;
using CVC.RealtimeInterpreter.Core.Providers;
using CVC.RealtimeInterpreter.Core.Transcripts;
using NAudio.Wave;

namespace CVC.RealtimeInterpreter.Desktop.Services;

public enum AudioFileSttFailure
{
    MissingFile,
    FileTooLarge,
    DurationUnsupported,
    NoSpeech,
    DecodeFailed
}

public sealed class AudioFileSttException(AudioFileSttFailure failure) : Exception(failure.ToString())
{
    public AudioFileSttFailure Failure { get; } = failure;
}

public sealed class AudioFileSttTester(LiveAudioTranscriptionTest transcriptionTest)
{
    private const long MaximumFileBytes = 30 * 1024 * 1024;
    private static readonly TimeSpan MaximumDuration = TimeSpan.FromMinutes(2);

    public Task<string> TranscribeAsync(ProviderConfiguration configuration, string filePath,
        CancellationToken cancellationToken)
    {
        return Task.Run(async () =>
        {
            FileInfo file = new(filePath);
            if (!file.Exists)
            {
                throw new AudioFileSttException(AudioFileSttFailure.MissingFile);
            }

            if (file.Length > MaximumFileBytes)
            {
                throw new AudioFileSttException(AudioFileSttFailure.FileTooLarge);
            }

            try
            {
                using MediaFoundationReader reader = new(file.FullName);
                if (reader.TotalTime <= TimeSpan.Zero || reader.TotalTime > MaximumDuration)
                {
                    throw new AudioFileSttException(AudioFileSttFailure.DurationUnsupported);
                }

                using MediaFoundationResampler resampler = new(reader, new WaveFormat(24000, 16, 1))
                {
                    ResamplerQuality = 60
                };
                using MemoryStream pcm = new();
                byte[] buffer = new byte[9600];
                int read;
                while ((read = resampler.Read(buffer.AsSpan())) > 0)
                {
                    if (pcm.Length + read > 5_760_000)
                    {
                        throw new AudioFileSttException(AudioFileSttFailure.DurationUnsupported);
                    }

                    await pcm.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                }

                pcm.Position = 0;
                string transcript = await transcriptionTest.TranscribeAsync(configuration, pcm, cancellationToken)
                    .ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(transcript))
                {
                    throw new AudioFileSttException(AudioFileSttFailure.NoSpeech);
                }

                return transcript;
            }
            catch (AudioFileSttException)
            {
                throw;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                InvalidOperationException or NotSupportedException or System.Runtime.InteropServices.COMException)
            {
                throw new AudioFileSttException(AudioFileSttFailure.DecodeFailed);
            }
        }, cancellationToken);
    }
}
