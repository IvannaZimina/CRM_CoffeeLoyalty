using System.IO;

namespace CoffeeLoyalty.Infrastructure.Data;

// Provides the location of the SQLite database used by EF Core.
public static class DatabaseConfig
{
    // ==========================================
    // DATABASE PATH (Application database location)
    // ==========================================

    // Uses the application output directory.
    // The existing coffeeloyalty.db file remains unchanged.
    public static string DatabasePath =>
        Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory,
            "coffeeloyalty-ef.db"
        );
}