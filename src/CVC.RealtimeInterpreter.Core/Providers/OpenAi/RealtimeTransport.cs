using System.Net;
using System.Net.WebSockets;
using System.Text;

namespace CVC.RealtimeInterpreter.Core.Providers.OpenAi;

public interface IRealtimeTransport : IAsyncDisposable
{
    Task ConnectAsync(Uri endpoint, string key, CancellationToken cancellationToken);
    Task SendAsync(string json, CancellationToken cancellationToken);
    Task<string> ReceiveAsync(CancellationToken cancellationToken);
}

public sealed class RealtimeWebSocketTransport : IRealtimeTransport
{
    private readonly ClientWebSocket socket = new();

    public async Task ConnectAsync(Uri endpoint, string key, CancellationToken cancellationToken)
    {
        socket.Options.CollectHttpResponseDetails = true;
        socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
        socket.Options.KeepAliveTimeout = TimeSpan.FromSeconds(10);
        socket.Options.SetRequestHeader("Authorization", "Bearer " + key);
        try
        {
            await socket.ConnectAsync(endpoint, cancellationToken).ConfigureAwait(false);
        }
        catch (WebSocketException)
        {
            throw new LiveAiException(socket.HttpStatusCode switch
            {
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => LiveAiFailure.Authentication,
                HttpStatusCode.TooManyRequests => LiveAiFailure.RateLimited,
                HttpStatusCode.BadRequest or HttpStatusCode.NotFound => LiveAiFailure.InvalidRequest,
                _ => LiveAiFailure.Network
            }, ProviderCapability.Stt);
        }
    }

    public async Task SendAsync(string json, CancellationToken cancellationToken)
    {
        await socket.SendAsync(Encoding.UTF8.GetBytes(json).AsMemory(), WebSocketMessageType.Text, true, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<string> ReceiveAsync(CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[8192];
        using MemoryStream message = new();
        ValueWebSocketReceiveResult received;
        do
        {
            received = await socket.ReceiveAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (received.MessageType != WebSocketMessageType.Text || message.Length + received.Count > 1024 * 1024)
            {
                throw new LiveAiException(LiveAiFailure.Network, ProviderCapability.Stt);
            }

            message.Write(buffer, 0, received.Count);
        }
        while (!received.EndOfMessage);

        return Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length);
    }

    public ValueTask DisposeAsync()
    {
        socket.Abort();
        socket.Dispose();
        return ValueTask.CompletedTask;
    }
}
