using Microsoft.EntityFrameworkCore;

namespace CoffeeLoyalty.Infrastructure.Data;

// Maps SQLite date functions to C# methods used in EF Core LINQ queries.
internal static class SqliteDateFunctions
{
    // ==========================================
    // FUNCTION MAPPING (Fluent API registration)
    // ==========================================

    // Both overloads translate to the built-in SQLite julianday function.
    internal static void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDbFunction(() => JulianDay(default(DateTime)))
            .HasName("julianday")
            .IsBuiltIn();

        modelBuilder.HasDbFunction(() => JulianDay(string.Empty))
            .HasName("julianday")
            .IsBuiltIn();
    }

    // ==========================================
    // QUERY FUNCTIONS (Chronological date comparison)
    // ==========================================

    // Accepts a mapped DateTime column without changing its stored TEXT format.
    // SQLite interprets fractional seconds and time zone offsets.
    public static double? JulianDay(DateTime timestamp) =>
        throw new NotSupportedException("This method is for EF Core SQL translation only.");

    // Accepts an ISO-8601 query boundary, including its original time zone offset.
    public static double? JulianDay(string timestamp) =>
        throw new NotSupportedException("This method is for EF Core SQL translation only.");
}