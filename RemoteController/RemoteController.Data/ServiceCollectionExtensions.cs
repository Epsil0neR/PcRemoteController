using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace RemoteController.Data;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="IDbContextFactory{TContext}"/> for <see cref="AppDbContext"/>.
    /// Context is not thread safe, so create a new one for every operation.
    /// </summary>
    /// <param name="services"></param>
    /// <param name="databaseFile">Full path to database file.</param>
    public static IServiceCollection AddAppDatabase(this IServiceCollection services, string databaseFile)
    {
        var connectionString = new SqliteConnectionStringBuilder { DataSource = databaseFile }.ToString();
        return services.AddDbContextFactory<AppDbContext>(options => options.UseSqlite(connectionString));
    }
}
