using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using NetWebSocket = System.Net.WebSockets.WebSocket;

namespace RemoteController.WebSocket;

/// <summary>
/// Tracks all active web socket connections. Does not know anything about HTTP server which accepts them.
/// </summary>
public class WsServer
{
    private readonly Dictionary<WsSocket, Task> _opened = [];
    private readonly Lock _openedLock = new();

    /// <summary>
    /// Event which is raised every time when server gets message from client.
    /// Sender is <see cref="IWsSocket"/>, argument is raw message text.
    /// </summary>
    public event EventHandler<string>? Message;

    /// <summary>
    /// Sender is <see cref="IWsSocket"/>.
    /// </summary>
    public event EventHandler? ClientConnected;

    /// <summary>
    /// Sender is <see cref="IWsSocket"/>.
    /// </summary>
    public event EventHandler? ClientDisconnected;

    public int ConnectionsCount
    {
        get
        {
            lock (_openedLock)
                return _opened.Count;
        }
    }

    public IEnumerable<IWsSocket> GetConnections() => GetSockets();

    /// <summary>
    /// Handles accepted web socket. Returned task completes when connection is closed.
    /// </summary>
    /// <param name="webSocket">Accepted web socket.</param>
    /// <param name="cancellationToken">Aborts connection when cancelled.</param>
    public async Task HandleAsync(NetWebSocket webSocket, CancellationToken cancellationToken)
    {
        var socket = new WsSocket(webSocket);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        socket.Message += SocketOnMessage;
        lock (_openedLock)
            _opened.Add(socket, completion.Task);

        try
        {
            ClientConnected?.Invoke(socket, EventArgs.Empty);
            await socket.RunAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            socket.Message -= SocketOnMessage;
            lock (_openedLock)
                _opened.Remove(socket);
            completion.SetResult();
            ClientDisconnected?.Invoke(socket, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Broadcasts data to all connected clients.
    /// </summary>
    /// <param name="data">Data to broadcast</param>
    public void Broadcast(Message data)
    {
        ArgumentNullException.ThrowIfNull(data);

        var sockets = GetSockets();
        if (sockets.Count == 0)
            return;

        var bytes = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(data));
        foreach (var socket in sockets)
            socket.Send(bytes);
    }

    /// <summary>
    /// Gracefully closes all connections. Connections that are not closed within <paramref name="timeout"/> are aborted.
    /// </summary>
    public async Task CloseAllAsync(TimeSpan timeout)
    {
        KeyValuePair<WsSocket, Task>[] opened;
        lock (_openedLock)
            opened = _opened.ToArray();

        foreach (var (socket, _) in opened)
            socket.Close();

        var all = Task.WhenAll(opened.Select(x => x.Value));
        await Task.WhenAny(all, Task.Delay(timeout)).ConfigureAwait(false);

        foreach (var (socket, completion) in opened)
            if (!completion.IsCompleted)
                socket.Abort();
    }

    private List<WsSocket> GetSockets()
    {
        lock (_openedLock)
            return _opened.Keys.ToList();
    }

    private void SocketOnMessage(object? sender, string data) => Message?.Invoke(sender, data);
}
