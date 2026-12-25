using System;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Newtonsoft.Json;
using NetWebSocket = System.Net.WebSockets.WebSocket;

namespace RemoteController.WebSocket;

/// <summary>
/// Single web socket connection.
/// All outgoing data goes through a queue, because <see cref="NetWebSocket"/> allows only one send at a time.
/// </summary>
internal sealed class WsSocket : IWsSocket
{
    private const int MaxMessageSize = 1024 * 1024;
    private const int MaxQueuedMessages = 256;
    private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(2);

    private readonly NetWebSocket _socket;
    private readonly Channel<byte[]> _outgoing = Channel.CreateBounded<byte[]>(
        new BoundedChannelOptions(MaxQueuedMessages) { SingleReader = true });

    private WebSocketCloseStatus _closeStatus = WebSocketCloseStatus.NormalClosure;

    /// <summary>
    /// Raised for every complete text message received from client.
    /// </summary>
    public event EventHandler<string>? Message;

    public string? AuthToken { get; private set; }
    public bool IsAuthenticated { get; private set; }
    public bool IsOpen => _socket.State == WebSocketState.Open;

    public WsSocket(NetWebSocket socket)
    {
        _socket = socket ?? throw new ArgumentNullException(nameof(socket));
    }

    /// <summary>
    /// Processes connection until it is closed by any side.
    /// </summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var sending = SendLoopAsync(cancellationToken);
        try
        {
            await ReceiveLoopAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or ObjectDisposedException)
        {
            // Client disconnected without close handshake or server is shutting down.
            _socket.Abort();
        }
        finally
        {
            Close();
            if (await Task.WhenAny(sending, Task.Delay(CloseTimeout, CancellationToken.None)).ConfigureAwait(false) != sending)
                _socket.Abort();
            await sending.ConfigureAwait(false);
        }
    }

    public void Send(Message data) => Send(JsonConvert.SerializeObject(data));

    public void Send(string data) => Send(Encoding.UTF8.GetBytes(data));

    public void Send(byte[] data)
    {
        // Queue is full only when client stopped reading, so there is no reason to keep that connection.
        if (!_outgoing.Writer.TryWrite(data) && IsOpen)
            _socket.Abort();
    }

    public void Auth(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
            throw new ArgumentNullException(nameof(token));

        AuthToken = token;
        IsAuthenticated = true;
    }

    /// <summary>
    /// Requests graceful close: queued messages are sent first, then close frame.
    /// </summary>
    public void Close() => _outgoing.Writer.TryComplete();

    public void Abort() => _socket.Abort();

    private async Task ReceiveLoopAsync(CancellationToken cancellationToken)
    {
        var buffer = new byte[4 * 1024];
        using var message = new MemoryStream();

        while (true)
        {
            var result = await _socket.ReceiveAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close)
                return;

            if (message.Length + result.Count > MaxMessageSize)
            {
                _closeStatus = WebSocketCloseStatus.MessageTooBig;
                return;
            }

            message.Write(buffer, 0, result.Count);
            if (!result.EndOfMessage)
                continue;

            var text = Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length);
            message.SetLength(0);

            if (result.MessageType == WebSocketMessageType.Text)
                Message?.Invoke(this, text);
        }
    }

    private async Task SendLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var data in _outgoing.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
                await _socket.SendAsync(data.AsMemory(), WebSocketMessageType.Text, true, cancellationToken).ConfigureAwait(false);

            if (_socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
                await _socket.CloseOutputAsync(_closeStatus, null, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or ObjectDisposedException)
        {
            _outgoing.Writer.TryComplete();
            _socket.Abort();
        }
    }
}
