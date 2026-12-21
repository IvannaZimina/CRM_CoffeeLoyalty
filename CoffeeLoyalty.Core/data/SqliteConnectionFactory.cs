using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace CoffeeLoyalty.Core.Data;

// Provides SQLite connections for the existing ADO.NET repositories
// during the transition to EF Core.
public class SqliteConnectionFactory
    : IDbContextFactory<CoffeeLoyaltyDbContext>
{
    // ==========================================
    // DATABASE CONFIGURATION (Shared database path)
    // ==========================================

    private readonly string _databasePath;

    // Uses the application database unless a custom path is provided.
    public SqliteConnectionFactory(string? databasePath = null)
    {
        _databasePath = databasePath ?? DatabaseConfig.DatabasePath;
    }

    // ==========================================
    // EF CORE CONTEXT CREATION (Migration compatibility)
    // ==========================================

    // Creates an EF Core context using the same database path.
    // Allows existing callers to work with the new database initializer.
    public CoffeeLoyaltyDbContext CreateDbContext() =>
        new CoffeeLoyaltyDbContextFactory(_databasePath)
            .CreateDbContext();

    // ==========================================
    // SQLITE CONNECTION (Existing ADO.NET repositories)
    // ==========================================

    // Opens a SQLite connection with foreign key validation enabled.
    // Retained temporarily until all repositories migrate to EF Core.
    public SqliteConnection OpenConnection()
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = _databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true
        };

        var connection = new SqliteConnection(builder.ToString());
        connection.Open();

        return connection;
    }
}