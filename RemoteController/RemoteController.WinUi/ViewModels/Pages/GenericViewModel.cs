using System.Windows.Input;
using RemoteController.WinUi.Core.Options;
using RemoteController.WinUi.HostedServices;
using RemoteController.WinUi.Models;
using RemoteController.WinUi.Utils;

namespace RemoteController.WinUi.ViewModels.Pages;

public class GenericViewModel : ObservableObject
{
    private readonly IWritableOptions<ServerOptions> _serverOptions;
    private readonly WebHosting _webHosting;
    private readonly DispatcherQueue _dispatcher;
    private bool _autoStartup;

    public GenericViewModel(
        IWritableOptions<ServerOptions> serverOptions,
        WebHosting webHosting,
        DispatcherQueue dispatcher
        )
    {
        _serverOptions = serverOptions;
        _autoStartup = WindowsUtils.IsAutoStartupEnabled();
        _webHosting = webHosting;
        _dispatcher = dispatcher;

        ToggleAutoStartupCommand = new RelayCommand(ToggleAutoStartup);
        UndoPortChangeCommand = new RelayCommand(UndoPortChange);

        _webHosting.StateChanged += WebHostingOnStateChanged;
    }

    public ICommand ToggleAutoStartupCommand { get; }

    public ICommand UndoPortChangeCommand { get; }

    public bool AutoStartup
    {
        get => _autoStartup;
        set
        {
            if (value)
                WindowsUtils.EnableAutoStartup();
            else
                WindowsUtils.DisableAutoStartup();

            _autoStartup = value;
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Also true while server is retrying to start, so user is able to cancel that.
    /// </summary>
    public bool IsServerRunning
    {
        get => _webHosting.IsRunning || _webHosting.LastError is not null;
        set
        {
            if (value == IsServerRunning)
                return;

            // State is updated by WebHosting.StateChanged event.
            _ = Task.Run(value ? _webHosting.StartServerAsync : _webHosting.StopServerAsync);
        }
    }

    public string ServerError => _webHosting.LastError is { } error
        ? $"Failed to start, retrying: {error}"
        : string.Empty;

    public bool IsServerStartsWithApp
    {
        get => _serverOptions.Value.StartWithApp;
        set
        {
            _serverOptions.Update(o => o.StartWithApp = value);
            OnPropertyChanged();
        }
    }

    public int ServerPort
    {
        get => _serverOptions.Value.Port;
        set
        {
            _serverOptions.Update(o => o.Port = value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsServerPortChanged));
        }
    }

    public bool IsServerPortChanged => _webHosting.CurrentPort is { } port && ServerPort != port;

    private void ToggleAutoStartup()
    {
        AutoStartup = !AutoStartup;
    }

    private void UndoPortChange()
    {
        if (_webHosting.CurrentPort is { } port)
            ServerPort = port;
    }

    private void WebHostingOnStateChanged(object? sender, EventArgs e)
    {
        _dispatcher.TryEnqueue(() =>
        {
            OnPropertyChanged(nameof(IsServerRunning));
            OnPropertyChanged(nameof(ServerError));
            OnPropertyChanged(nameof(IsServerPortChanged));
        });
    }
}
