using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using RemoteController.Informer;
using RemoteController.WebSocket;
using RemoteController.WinUi.Core.Options;
using RemoteController.WinUi.Extensions;
using RemoteController.WinUi.Models;

namespace RemoteController.WinUi.HostedServices;

/// <summary>
/// Hosts web content and web socket endpoint on same port using embedded Kestrel server.
/// Server can be started and stopped at any time while application is running.
/// </summary>
public class WebHosting : IHostedService
{
    public const string WebSocketPath = "/Testing";

    private const string CertificatePassword = "{0x719dca02,0xb331,0x45fb,{0xb8,0xd1,0xbb,0x39,0xec,0x5d,0x39,0x8b}}";
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan InitialStateDelay = TimeSpan.FromSeconds(1); //TODO: Move this setting to config.

    private readonly WsServer _webSocketServer;
    private readonly IWritableOptions<ServerOptions> _options;
    private readonly InformersManager _informersManager;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<WebHosting> _logger;

    // Guards start and stop, so only one of them can be in progress.
    private readonly SemaphoreSlim _lock = new(1, 1);
    private WebApplication? _app;
    private CancellationTokenSource? _retry;

    /// <summary>
    /// Raised when any of the state properties is changed. Can be raised from any thread.
    /// </summary>
    public event EventHandler? StateChanged;

    public bool IsRunning { get; private set; }

    /// <summary>
    /// Port used by running server, otherwise null.
    /// </summary>
    public int? CurrentPort { get; private set; }

    /// <summary>
    /// Reason why server could not be started. While it is set, start is retried until it succeeds or server is stopped.
    /// </summary>
    public string? LastError { get; private set; }

    public WebHosting(
        WsServer webSocketServer,
        IWritableOptions<ServerOptions> options,
        InformersManager informersManager,
        ILoggerFactory loggerFactory)
    {
        _webSocketServer = webSocketServer ?? throw new ArgumentNullException(nameof(webSocketServer));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _informersManager = informersManager ?? throw new ArgumentNullException(nameof(informersManager));
        _loggerFactory = loggerFactory ?? throw new ArgumentNullException(nameof(loggerFactory));
        _logger = loggerFactory.CreateLogger<WebHosting>();
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _webSocketServer.ClientConnected += ServerOnClientConnected;

        // Services are started from UI thread, building web application there would freeze window.
        if (_options.Value.StartWithApp)
            await Task.Run(StartServerAsync, cancellationToken).ConfigureAwait(false);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _webSocketServer.ClientConnected -= ServerOnClientConnected;
        await StopServerAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Starts server. If it is not possible, e.g. port is in use, keeps retrying until <see cref="StopServerAsync"/> is called.
    /// </summary>
    public async Task StartServerAsync()
    {
        await _lock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_app is not null || _retry is not null)
                return;

            if (!await TryStartAsync().ConfigureAwait(false))
            {
                _retry = new CancellationTokenSource();
                _ = RetryAsync(_retry.Token);
            }
        }
        finally
        {
            _lock.Release();
        }

        RaiseStateChanged();
    }

    /// <summary>
    /// Closes all connections and stops server.
    /// </summary>
    public async Task StopServerAsync()
    {
        await _lock.WaitAsync().ConfigureAwait(false);
        try
        {
            CancelRetry();
            LastError = null;

            if (_app is { } app)
            {
                _app = null;
                try
                {
                    await _webSocketServer.CloseAllAsync(StopTimeout).ConfigureAwait(false);
                    using var timeout = new CancellationTokenSource(StopTimeout);
                    await app.StopAsync(timeout.Token).ConfigureAwait(false);
                }
                catch (Exception e)
                {
                    _logger.LogError(e, "Failed to gracefully stop web server");
                }
                finally
                {
                    await app.DisposeAsync().ConfigureAwait(false);
                    IsRunning = false;
                    CurrentPort = null;
                }

                _logger.LogInformation("Web server stopped");
            }
        }
        finally
        {
            _lock.Release();
        }

        RaiseStateChanged();
    }

    private async Task RetryAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                await Task.Delay(RetryInterval, cancellationToken).ConfigureAwait(false);
                await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
                bool started;
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    started = await TryStartAsync().ConfigureAwait(false);
                    if (started)
                        CancelRetry();
                }
                finally
                {
                    _lock.Release();
                }

                RaiseStateChanged();
                if (started)
                    return;
            }
        }
        catch (OperationCanceledException)
        {
            // Server was stopped while waiting for retry.
        }
    }

    private void CancelRetry()
    {
        _retry?.Cancel();
        _retry?.Dispose();
        _retry = null;
    }

    private async Task<bool> TryStartAsync()
    {
        var port = _options.Value.Port;
        WebApplication? app = null;
        try
        {
            app = CreateApplication(port, out var isHttps);
            await app.StartAsync().ConfigureAwait(false);

            _app = app;
            CurrentPort = port;
            IsRunning = true;
            LastError = null;
            _logger.LogInformation("Web server started: {Scheme}://localhost:{Port}", isHttps ? "https" : "http", port);
            return true;
        }
        catch (Exception e)
        {
            if (app is not null)
                await app.DisposeAsync().ConfigureAwait(false);

            // Same error on every retry should not flood the log.
            if (LastError != e.Message)
                _logger.LogError(e, "Failed to start web server on port {Port}", port);
            LastError = e.Message;
            return false;
        }
    }

    private WebApplication CreateApplication(int port, out bool isHttps)
    {
        var certificate = LoadCertificate();
        isHttps = certificate is not null;

        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            ContentRootPath = AppContext.BaseDirectory
        });

        // Write to application log instead of own one.
        builder.Services.AddSingleton(_loggerFactory);

        builder.WebHost.UseKestrelHttpsConfiguration();
        builder.WebHost.ConfigureKestrel(kestrel => kestrel.ListenAnyIP(port, listen =>
        {
            if (certificate is not null)
                listen.UseHttps(certificate);
        }));

        var app = builder.Build();

        app.UseWebSockets(new WebSocketOptions
        {
            KeepAliveInterval = TimeSpan.FromSeconds(30),
            KeepAliveTimeout = TimeSpan.FromSeconds(30)
        });

        var staticFiles = CreateStaticFileOptions();
        app.UseStaticFiles(staticFiles);

        // Must be after static files: otherwise fallback endpoint is matched first and static files are skipped.
        app.UseRouting();
        app.Map(WebSocketPath, HandleWebSocketAsync);
        // Client side routes, e.g. /p/name, are handled by single page application.
        app.MapFallbackToFile("{*path}", "index.html", staticFiles);

        return app;
    }

    private static X509Certificate2? LoadCertificate()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "RemoteController.pfx");
        return File.Exists(path)
            ? X509CertificateLoader.LoadPkcs12FromFile(path, CertificatePassword)
            : null;
    }

    private static StaticFileOptions CreateStaticFileOptions()
    {
        var contentTypes = new FileExtensionContentTypeProvider();
        contentTypes.Mappings[".map"] = "application/json";

        return new StaticFileOptions
        {
            FileProvider = new PhysicalFileProvider(Path.Combine(AppContext.BaseDirectory, "Web")),
            ContentTypeProvider = contentTypes,
            OnPrepareResponse = context =>
            {
                var headers = context.Context.Response.Headers;
                // File names do not contain hash, so browser must always check if file is changed.
                headers.CacheControl = "no-cache";

                if (context.File.Name.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
                {
                    headers.ContentType = "text/html; charset=utf-8";
                    headers["Permissions-Policy"] = "screen-wake-lock=*";
                }
            }
        };
    }

    private async Task HandleWebSocketAsync(HttpContext context)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        using var socket = await context.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
        await _webSocketServer.HandleAsync(socket, context.RequestAborted).ConfigureAwait(false);
    }

    private async void ServerOnClientConnected(object? sender, EventArgs e)
    {
        if (sender is not IWsSocket socket)
            return;

        try
        {
            await Task.Delay(InitialStateDelay).ConfigureAwait(false);
            if (socket.IsOpen)
                _informersManager.Informers.Send(socket);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send initial state to connected client");
        }
    }

    private void RaiseStateChanged() => StateChanged?.Invoke(this, EventArgs.Empty);
}
