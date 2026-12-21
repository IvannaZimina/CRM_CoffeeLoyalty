using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace CoffeeLoyalty.Infrastructure.Data;

// Creates EF Core database context instances for the application and tests.
// Centralizes SQLite connection configuration and context creation.
public sealed class CoffeeLoyaltyDbContextFactory
    : IDbContextFactory<CoffeeLoyaltyDbContext>
{
    // ==========================================
    // CONTEXT OPTIONS (Reusable EF Core configuration)
    // ==========================================

    private readonly DbContextOptions<CoffeeLoyaltyDbContext> _options;

    // ==========================================
    // CONSTRUCTOR (SQLite connection configuration)
    // ==========================================

    // Uses the default application database path unless a custom path is provided.
    // Custom paths allow tests to use isolated temporary SQLite databases.
    public CoffeeLoyaltyDbContextFactory(string? databasePath = null)
    {
        // Builds the SQLite connection string.
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath ?? DatabaseConfig.DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true
        }.ToString();

        // Configures EF Core to use the SQLite database provider.
        _options = new DbContextOptionsBuilder<CoffeeLoyaltyDbContext>()
            .UseSqlite(connectionString)
            .Options;
    }

    // ==========================================
    // CONTEXT CREATION (Short-lived DbContext instances)
    // ==========================================

    // Creates a new independent context for a database operation.
    // The caller is responsible for disposing the context after use.
    public CoffeeLoyaltyDbContext CreateDbContext() =>
        new(_options);
}