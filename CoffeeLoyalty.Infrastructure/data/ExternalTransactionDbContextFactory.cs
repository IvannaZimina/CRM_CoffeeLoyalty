using CoffeeLoyalty.Core.resources;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace CoffeeLoyalty.Infrastructure.Data;

// Temporarily allows EF Core repositories to participate in existing SQLite transactions.
// The caller retains ownership of the connection and transaction.
internal static class ExternalTransactionDbContextFactory
{
    // ==========================================
    // TRANSACTION CONTEXT (Share the caller's connection and transaction)
    // ==========================================

    public static async Task<CoffeeLoyaltyDbContext> CreateAsync(
        SqliteTransaction transaction,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        cancellationToken.ThrowIfCancellationRequested();

        SqliteConnection connection = transaction.Connection
            ?? throw new InvalidOperationException(CoreResources.PurchaseExternalTransactionInvalid);

        // Do not let EF Core dispose a connection owned by the caller.
        var options = new DbContextOptionsBuilder<CoffeeLoyaltyDbContext>()
            .UseSqlite(connection, contextOwnsConnection: false)
            .Options;

        var context = new CoffeeLoyaltyDbContext(options);

        try
        {
            // Enlist in the existing transaction instead of starting another one.
            await context.Database.UseTransactionAsync(transaction, cancellationToken);
            return context;
        }
        catch
        {
            // Clean up the context if transaction enlistment fails.
            await context.DisposeAsync();
            throw;
        }
    }
}
