using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Newtonsoft.Json;
using WebSocketSharp;
using LogLevel = Microsoft.Extensions.Logging.LogLevel;

namespace RemoteController.WebSocket;

public class WsService
{
    private readonly Dictionary<string, Type> _actionNameToDataType = [];
    private readonly Lock _actionFiltersLock = new();
    private readonly List<Func<Message, bool>> _actionFilters = [];
    private readonly Dictionary<string, List<Action<Message>>> _handlers = [];

    public event EventHandler<Message>? UnhandledMessage;

    public WsServer Server { get; }
    public ILogger<WsService> Logger { get; }

    public WsService(WsServer server, ILogger<WsService> logger)
    {
        Server = server;
        Logger = logger;
        Server.Message += ServerOnMessage;
    }

    /// <summary>
    /// Registers <paramref name="dataType"/> for message with specified <paramref name="actionName"/>. 
    /// Returns <see cref="bool.True"/> if successfully registered, otherwise returns <see cref="bool.False"/>.
    /// </summary>
    /// <typeparam name="TData">Type of data.</typeparam>
    /// <param name="actionName">Action name.</param>
    /// <param name="force">Indicates if existing action name registration will be overridden.</param>
    /// <returns></returns>
    public bool RegisterDataTypeForAction<TData>(string actionName, bool force = false)
    {
        var dataType = typeof(TData);
        return RegisterDataTypeForAction(actionName, dataType, force);
    }

    /// <summary>
    /// Registers <paramref name="dataType"/> for message with specified <paramref name="actionName"/>. 
    /// Returns <see cref="bool.True"/> if successfully registered, otherwise returns <see cref="bool.False"/>.
    /// </summary>
    /// <param name="actionName">Action name.</param>
    /// <param name="dataType">Type of data</param>
    /// <param name="force">Indicates if existing action name registration will be overridden.</param>
    /// <returns></returns>
    public bool RegisterDataTypeForAction(string actionName, Type dataType, bool force = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actionName);
        ArgumentNullException.ThrowIfNull(dataType);

        actionName = actionName.ToLowerInvariant();
        if (_actionNameToDataType.TryAdd(actionName, dataType))
        {
            return true;
        }

        if (force)
        {
            _actionNameToDataType[actionName] = dataType;
            return true;
        }

        return _actionNameToDataType[actionName] == dataType;
    }

    /// <summary>
    /// Registers <paramref name="handler"/> for message with specified <paramref name="actionName"/>. 
    /// </summary>
    /// <param name="actionName">Message action name</param>
    /// <param name="handler">Handler to unregister</param>
    public void RegisterHandlerForAction(string actionName, Action<Message> handler)
    {
        if (string.IsNullOrEmpty(actionName))
            throw new ArgumentNullException(nameof(actionName));
        ArgumentNullException.ThrowIfNull(handler);

        var k = actionName.ToLowerInvariant();
        if (!_handlers.TryGetValue(k, out var handlers))
        {
            handlers = [];
            _handlers[k] = handlers;
        }

        handlers.Add(handler);
    }

    /// <summary>
    /// Unregisters <paramref name="handler"/> for message with specified <paramref name="actionName"/>. 
    /// </summary>
    /// <param name="actionName">Message action name</param>
    /// <param name="handler">Handler to unregister</param>
    public void UnregisterHandlerForAction(string actionName, Action<Message> handler)
    {
        if (string.IsNullOrEmpty(actionName))
            throw new ArgumentNullException(nameof(actionName));
        ArgumentNullException.ThrowIfNull(handler);

        var k = actionName.ToLowerInvariant();
        if (_handlers.TryGetValue(k, out var handlers))
        {
            handlers.Remove(handler);
        }
    }

    /// <summary>
    /// Adds filter which will be invoked before sending message to handlers.
    /// Message will be sent to handlers only if there are no filters or all filters returns <see cref="bool.True"/>.
    /// </summary>
    /// <param name="filter"></param>
    public void AddActionFilter(Func<Message, bool> filter)
    {
        ArgumentNullException.ThrowIfNull(filter);

        lock (_actionFiltersLock)
        {
            _actionFilters.Add(filter);
        }
    }

    /// <summary>
    /// Removes filter for messages.
    /// </summary>
    /// <param name="filter"></param>
    /// <returns></returns>
    public bool RemoveActionFilter(Func<Message, bool> filter)
    {
        ArgumentNullException.ThrowIfNull(filter);

        lock (_actionFiltersLock)
        {
            return _actionFilters.Remove(filter);
        }
    }


    private void ServerOnMessage(object? sender, MessageEventArgs evt)
    {
        if (sender is not WsSocket socket)
            return;

        try
        {
            var msgOrig = JsonConvert.DeserializeObject<Message>(evt.Data);
            if (msgOrig is null)
                return;

            var actionName = msgOrig.ActionName?.ToLowerInvariant() ?? string.Empty;
            var msg = msgOrig;
            if (_actionNameToDataType.TryGetValue(actionName, out var type))
            {
                var data = DeserializeData(msgOrig.Data, type);
                msg = new(socket)
                {
                    ActionName = msgOrig.ActionName,
                    Type = msgOrig.Type,
                    Data = data,
                    Hash = msgOrig.Hash
                };
            }
            else
            {
                msg.Sender = socket;
            }
            if (_actionFilters.Count != 0)
            {
                lock (_actionFiltersLock)
                {
                    if (_actionFilters.Any(x => !x(msg)))
                        return;
                }
            }

            if (!InvokeHandlers(actionName, msg))
                UnhandledMessage?.Invoke(this, msg);
        }
        catch (Exception e)
        {
            var message = new Message
            {
                Type = MessageType.Response,
                Data = "Received unknown data."
            };
            var text = JsonConvert.SerializeObject(message);
            socket.Send(text);

            if (Logger.IsEnabled(LogLevel.Error))
                Logger.LogError(e, "Failed to handle WebSocket message: {Data}", evt.Data);
        }
    }

    /// <summary>
    /// Safely deserializes data to requested type. If fails to deserialize - returns default value for that type.
    /// </summary>
    /// <param name="data"></param>
    /// <param name="type"></param>
    /// <returns></returns>
    private static object? DeserializeData(object? data, Type type)
    {
        if (data is null)
            return type.IsValueType 
                ? Activator.CreateInstance(type) 
                : null;

        if (type.IsInstanceOfType(data))
            return data;

        try
        {
            return JsonConvert.DeserializeObject(data.ToString() ?? string.Empty, type);
        }
        catch (JsonReaderException)
        {
            return Activator.CreateInstance(type);
        }
    }

    private bool InvokeHandlers(string actionName, Message msg)
    {
        var k = actionName.ToLowerInvariant();
        if (!_handlers.TryGetValue(k, out var handlers))
            return false;

        var rv = false;
        foreach (var handler in handlers)
        {
            try
            {
                handler.Invoke(msg);
                rv = true;
            }
            catch
            {
                // ignored
            }
        }

        return rv;
    }
}