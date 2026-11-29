using CoffeeLoyalty.Core.Data;
using Microsoft.Data.Sqlite;

namespace CoffeeLoyalty.Core.Tests;

// Test helper that releases pooled SQLite connections for a single test database file before cleanup.
internal static class TestDatabasePool
{
    // Clears only the connection pool associated with the specified test database file.
    public static void Clear(string databasePath)
    {
        // Skip cleanup when the temporary test database file does not exist on disk.
        if (!File.Exists(databasePath))
        {
            return;
        }

        // Open a connection to this specific database path and clear its connection pool.
        using SqliteConnection connection = new SqliteConnectionFactory(databasePath).OpenConnection();
        SqliteConnection.ClearPool(connection);
    }
}