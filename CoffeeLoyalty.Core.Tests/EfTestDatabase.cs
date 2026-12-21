using CoffeeLoyalty.Infrastructure.Data;

namespace CoffeeLoyalty.Core.Tests;

// Provides an isolated, project-local SQLite database for EF Core tests.
internal sealed class EfTestDatabase : IDisposable
{
    // ==========================================
    // DATABASE CONFIGURATION (Path and context factory)
    // ==========================================

    public string DatabasePath { get; }

    public CoffeeLoyaltyDbContextFactory Factory { get; }

    // ==========================================
    // CONSTRUCTOR (Creates an isolated database path)
    // ==========================================

    public EfTestDatabase()
    {
        string directory = GetTestDirectory();
        Directory.CreateDirectory(directory);

        DatabasePath = Path.Combine(
            directory,
            $"coffeeloyalty-ef-{Guid.NewGuid():N}.db");

        Factory = new CoffeeLoyaltyDbContextFactory(DatabasePath);
    }

    // ==========================================
    // TEST DIRECTORY (Project-local storage)
    // ==========================================

    // Locates the solution root without using hardcoded local paths.
    // Falls back to the test output directory when the solution is unavailable.
    private static string GetTestDirectory()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);

        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "CoffeeLoyalty.slnx")))
            {
                return Path.Combine(directory.FullName, "TestResults", "EF-Migrations");
            }

            directory = directory.Parent;
        }

        return Path.Combine(AppContext.BaseDirectory, "TestResults", "EF-Migrations");
    }

    // ==========================================
    // CLEANUP (Releases connections and removes test files)
    // ==========================================

    public void Dispose()
    {
        TestDatabasePool.Clear(DatabasePath);

        foreach (string file in new[]
        {
            DatabasePath,
            DatabasePath + "-wal",
            DatabasePath + "-shm",
            DatabasePath + "-journal"
        })
        {
            if (File.Exists(file))
            {
                File.Delete(file);
            }
        }
    }
}
