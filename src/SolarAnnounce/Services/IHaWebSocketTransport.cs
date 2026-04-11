namespace SolarAnnounce.Services;

/// <summary>
/// Minimal WebSocket transport abstraction used by HaStatisticsClient.
/// The production implementation wraps System.Net.WebSockets.ClientWebSocket.
/// Tests provide a fake that scripts message sequences.
///
/// Messages are JSON strings — the transport does not parse them.
/// </summary>
internal interface IHaWebSocketTransport : IAsyncDisposable
{
    Task ConnectAsync(Uri uri, CancellationToken cancellationToken);
    Task SendJsonAsync(string json, CancellationToken cancellationToken);
    Task<string> ReceiveJsonAsync(CancellationToken cancellationToken);
    Task CloseAsync(CancellationToken cancellationToken);
}
