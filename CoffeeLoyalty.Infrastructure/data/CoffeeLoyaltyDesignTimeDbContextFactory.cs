using Microsoft.EntityFrameworkCore.Design;

namespace CoffeeLoyalty.Infrastructure.Data;

// Provides EF Core database context creation during design time.
// Allows migration tools to access the database model
// without starting the WPF application.
public sealed class CoffeeLoyaltyDesignTimeDbContextFactory
    : IDesignTimeDbContextFactory<CoffeeLoyaltyDbContext>
{
    // ==========================================
    // DESIGN-TIME CONTEXT CREATION (EF Core CLI support)
    // ==========================================

    // Creates a context for EF Core command-line tools.
    // Reuses the application factory to avoid duplicate configuration.
    public CoffeeLoyaltyDbContext CreateDbContext(string[] args) =>
        new CoffeeLoyaltyDbContextFactory().CreateDbContext();
}