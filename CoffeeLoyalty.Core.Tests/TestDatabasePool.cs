using CoffeeLoyalty.Infrastructure.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace CoffeeLoyalty.Core.Tests;

// Releases pooled SQLite connections for an isolated test database before file cleanup.
internal static class TestDatabasePool
{
    // ==========================================
    // CONNECTION POOL CLEANUP (Releases database file handles)
    // ==========================================

    // Clears only the pool associated with the specified test database.
    public static void Clear(string databasePath)
    {
        // Skip cleanup if the test database does not exist.
        if (!File.Exists(databasePath))
        {
            return;
        }

        // Reuse the EF Core factory to obtain the configured SQLite connection.
        var factory = new CoffeeLoyaltyDbContextFactory(databasePath);
        using var context = factory.CreateDbContext();

        // Clear this database's pool without opening a new connection.
        var connection = (SqliteConnection)context.Database.GetDbConnection();
        SqliteConnection.ClearPool(connection);
    }
}