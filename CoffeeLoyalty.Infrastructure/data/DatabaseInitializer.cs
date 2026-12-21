using Microsoft.EntityFrameworkCore;

namespace CoffeeLoyalty.Infrastructure.Data;

// Initializes the SQLite database using EF Core migrations
// and populates initial data through SeedDataFactory.
public sealed class DatabaseInitializer(
    IDbContextFactory<CoffeeLoyaltyDbContext> contextFactory,
    SeedDataFactory seedDataFactory)
{
    // ==========================================
    // DATABASE INITIALIZATION (Migrations and seeding)
    // ==========================================

    // Applies pending migrations and initializes the database data.
    // Repeated initialization must not duplicate demonstration records.
    public void Initialize()
    {
        ArgumentNullException.ThrowIfNull(contextFactory);
        ArgumentNullException.ThrowIfNull(seedDataFactory);

        using var context = contextFactory.CreateDbContext();

        // Prevents applying the initial EF migration to a legacy
        // SQLite database that already contains application tables.
        if (!context.Database.GetAppliedMigrations().Any()
            && HasLegacyTables(context))
        {
            throw new InvalidOperationException(
                "This SQLite database was created before EF Core. " +
                "Back it up and select a new database file.");
        }

        // Applies pending EF Core migrations.
        context.Database.Migrate();

        // Starts a transaction for the complete seed operation.
        using var transaction = context.Database.BeginTransaction();

        // Checks whether the application database is completely empty.
        // Demonstration data is inserted only into an empty database.
        bool fresh = !context.Categories.Any()
            && !context.Employees.Any()
            && !context.Drinks.Any()
            && !context.Customers.Any()
            && !context.Cards.Any()
            && !context.Purchases.Any()
            && !context.PurchaseItems.Any()
            && !context.UserDrinks.Any()
            && !context.Logs.Any();

        seedDataFactory.Seed(context, fresh);

        // Commits the seed operation only after all steps succeed.
        transaction.Commit();
    }

    // ==========================================
    // LEGACY DATABASE PROTECTION (Schema verification)
    // ==========================================

    // Checks whether a pre-EF Core application schema already exists.
    // Reads SQLite metadata only; does not modify existing tables.
    private static bool HasLegacyTables(
        CoffeeLoyaltyDbContext context) =>
        context.Database.SqlQueryRaw<int>("""
            SELECT COUNT(*) AS Value FROM sqlite_master
            WHERE type = 'table' AND upper(name) IN (
                'CATEGORIES', 'CUSTOMERS', 'CARDS', 'EMPLOYEES',
                'PURCHASES', 'DRINKS', 'PURCHASE_ITEM',
                'USER_DRINK', 'LOGS'
            )
            """).Single() > 0;
}