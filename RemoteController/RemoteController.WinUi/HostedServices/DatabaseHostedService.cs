using Microsoft.EntityFrameworkCore;
using RemoteController.Data;

namespace RemoteController.WinUi.HostedServices;

/// <summary>
/// Creates database or updates it to the latest version when application starts.
/// </summary>
public class DatabaseHostedService : IHostedService
{
    private readonly IDbContextFactory<AppDbContext> _contextFactory;
    private readonly ILogger<DatabaseHostedService> _logger;

    public DatabaseHostedService(IDbContextFactory<AppDbContext> contextFactory, ILogger<DatabaseHostedService> logger)
    {
        _contextFactory = contextFactory;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            // SQLite has no real async operations, so do not block UI thread.
            await Task.Run(MigrateAsync, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Exception here would prevent all following services from starting, but most of them do not need database.
            _logger.LogCritical(e, "Failed to open database: {Path}", AppPaths.DatabaseFile);
        }

        async Task MigrateAsync()
        {
            await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
