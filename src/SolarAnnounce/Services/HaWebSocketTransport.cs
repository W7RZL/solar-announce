using System.Net.WebSockets;
using System.Text;

namespace SolarAnnounce.Services;

/// <summary>
/// Production IHaWebSocketTransport implementation backed by
/// System.Net.WebSockets.ClientWebSocket. Handles message framing
/// (assumes each JSON message arrives in a single text frame — HA's
/// WS messages are always well under the default 4KB buffer for the
/// sizes we request).
/// </summary>
internal sealed class HaWebSocketTransport : IHaWebSocketTransport
{
    private readonly ClientWebSocket _socket = new();
    private readonly byte[] _receiveBuffer = new byte[64 * 1024];

    public async Task ConnectAsync(Uri uri, CancellationToken cancellationToken)
    {
        await _socket.ConnectAsync(uri, cancellationToken);
    }

    public async Task SendJsonAsync(string json, CancellationToken cancellationToken)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        await _socket.SendAsync(
            new ArraySegment<byte>(bytes),
            WebSocketMessageType.Text,
            endOfMessage: true,
            cancellationToken);
    }

    public async Task<string> ReceiveJsonAsync(CancellationToken cancellationToken)
    {
        using var ms = new MemoryStream();
        WebSocketReceiveResult result;
        do
        {
            result = await _socket.ReceiveAsync(
                new ArraySegment<byte>(_receiveBuffer),
                cancellationToken);

            if (result.MessageType == WebSocketMessageType.Close)
            {
                throw new InvalidOperationException(
                    $"HA closed the WebSocket: {result.CloseStatus} {result.CloseStatusDescription}");
            }

            ms.Write(_receiveBuffer, 0, result.Count);
        }
        while (!result.EndOfMessage);

        return Encoding.UTF8.GetString(ms.ToArray());
    }

    public async Task CloseAsync(CancellationToken cancellationToken)
    {
        if (_socket.State == WebSocketState.Open)
        {
            await _socket.CloseAsync(
                WebSocketCloseStatus.NormalClosure,
                statusDescription: null,
                cancellationToken);
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                await _socket.CloseAsync(
                    WebSocketCloseStatus.NormalClosure,
                    statusDescription: null,
                    CancellationToken.None);
            }
        }
        catch
        {
            // Swallow — disposing is best-effort.
        }

        _socket.Dispose();
    }
}
