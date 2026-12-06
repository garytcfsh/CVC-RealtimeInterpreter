using CVC.RealtimeInterpreter.Core.Configuration;
using CVC.RealtimeInterpreter.Core.Audio;
using CVC.RealtimeInterpreter.Core.Providers;
using CVC.RealtimeInterpreter.Core.Providers.OpenAi;
using CVC.RealtimeInterpreter.Core.Transcripts;

namespace CVC.RealtimeInterpreter.Desktop.Services;

public sealed class SpeechOutputTester(OpenAiSpeechSynthesisServiceFactory factory,
    IAudioPlaybackService playback)
{
    public async Task SynthesizeAndPlayAsync(ProviderConfiguration configuration, TranscriptSegment segment,
        SpeechVoice voice, string? outputDeviceId, CancellationToken cancellationToken, Action? playbackStarted = null,
        Action<AudioPlaybackProgress>? progress = null)
    {
        ReadOnlyMemory<byte> audio = await SynthesizeAsync(configuration, segment, voice, cancellationToken)
            .ConfigureAwait(false);
        await PlayAsync(audio, outputDeviceId, cancellationToken, playbackStarted, progress).ConfigureAwait(false);
    }

    public async Task<ReadOnlyMemory<byte>> SynthesizeAsync(ProviderConfiguration configuration,
        TranscriptSegment segment, SpeechVoice voice, CancellationToken cancellationToken)
    {
        ISpeechSynthesisService service = await factory.CreateAsync(configuration, cancellationToken)
            .ConfigureAwait(false);
        return await service.SynthesizeAsync(segment, voice, cancellationToken).ConfigureAwait(false);
    }

    public async Task PlayAsync(ReadOnlyMemory<byte> audio, string? outputDeviceId,
        CancellationToken cancellationToken, Action? playbackStarted = null,
        Action<AudioPlaybackProgress>? progress = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        playbackStarted?.Invoke();
        if (playback is IAudioPlaybackProgressService timed && progress is not null)
        {
            await timed.PlayAsync(audio, outputDeviceId, cancellationToken, progress).ConfigureAwait(false);
        }
        else
        {
            await playback.PlayAsync(audio, outputDeviceId, cancellationToken).ConfigureAwait(false);
        }
    }

    public Task TestAsync(ProviderConfiguration configuration, SpeechVoice voice, string? outputDeviceId,
        CancellationToken cancellationToken)
    {
        TranscriptSegment sample = new(Guid.NewGuid(), 0, 1, string.Empty,
            "This is a test of speech generation.", true);
        return SynthesizeAndPlayAsync(configuration, sample, voice, outputDeviceId, cancellationToken);
    }
}
