using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace RemoteController.Data;

/// <summary>
/// Registers custom design-time services for "dotnet ef" commands.
/// </summary>
internal sealed class DesignTimeServices : IDesignTimeServices
{
    public void ConfigureDesignTimeServices(IServiceCollection serviceCollection)
    {
        serviceCollection.AddSingleton<IMigrationsIdGenerator, SequentialMigrationsIdGenerator>();
    }
}

/// <summary>
/// Generates sequential migration IDs (Migration_001_Name, Migration_002_Name, ...) instead of UTC timestamps.
/// </summary>
internal sealed partial class SequentialMigrationsIdGenerator : IMigrationsIdGenerator
{
    [GeneratedRegex(@"^Migration_(\d+)_(.+)$")]
    private static partial Regex MigrationIdRegex();

    public string GenerateId(string name)
    {
        var maxNumber = typeof(AppDbContext).Assembly
            .GetTypes()
            .Select(t => t.GetCustomAttribute<MigrationAttribute>()?.Id)
            .Where(id => id is not null)
            .Select(id => MigrationIdRegex().Match(id!))
            .Where(m => m.Success && int.TryParse(m.Groups[1].Value, out _))
            .Select(m => int.Parse(m.Groups[1].Value))
            .DefaultIfEmpty(0)
            .Max();

        return $"Migration_{maxNumber + 1:D3}_{name}";
    }

    public string GetName(string id)
    {
        var match = MigrationIdRegex().Match(id);
        return match.Success ? match.Groups[2].Value : id;
    }

    public bool IsValidId(string value) => MigrationIdRegex().IsMatch(value);
}
