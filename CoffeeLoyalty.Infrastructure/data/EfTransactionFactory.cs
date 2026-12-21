using System.Data;
using CoffeeLoyalty.Infrastructure.Data;
using CoffeeLoyalty.Core.Interfaces.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace CoffeeLoyalty.Infrastructure.Data;

// Implements database transaction management using EF Core.
// Keeps database-specific transaction handling outside
// the business services.
public sealed class EfTransactionFactory : ITransactionFactory
{
    // ==========================================
    // DEPENDENCIES (EF Core context factory)
    // ==========================================

    private readonly IDbContextFactory<CoffeeLoyaltyDbContext>
        _contextFactory;

    public EfTransactionFactory(
        IDbContextFactory<CoffeeLoyaltyDbContext> contextFactory)
    {
        _contextFactory = contextFactory
            ?? throw new ArgumentNullException(nameof(contextFactory));
    }

    // ==========================================
    // TRANSACTION CREATION (Context and transaction)
    // ==========================================

    // Creates a dedicated context for each transaction.
    // The context remains alive until the transaction is disposed.
    public async Task<IDatabaseTransaction> BeginAsync(
        CancellationToken cancellationToken = default,
        IsolationLevel? isolationLevel = null)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var context = await _contextFactory.CreateDbContextAsync(
            cancellationToken);

        try
        {
            IDbContextTransaction transaction = isolationLevel.HasValue
                ? await context.Database.BeginTransactionAsync(
                    isolationLevel.Value,
                    cancellationToken)
                : await context.Database.BeginTransactionAsync(
                    cancellationToken);

            return new EfDatabaseTransaction(context, transaction);
        }
        catch
        {
            // Release the context if transaction creation fails.
            await context.DisposeAsync();
            throw;
        }
    }

    // ==========================================
    // TRANSACTION WRAPPER (EF Core implementation)
    // ==========================================

    // Wraps an EF Core transaction behind the Core interface.
    // Owns both the transaction and its database context.
    private sealed class EfDatabaseTransaction
        : IDatabaseTransaction
    {
        private readonly CoffeeLoyaltyDbContext _context;
        private readonly IDbContextTransaction _transaction;

        public EfDatabaseTransaction(
            CoffeeLoyaltyDbContext context,
            IDbContextTransaction transaction)
        {
            _context = context;
            _transaction = transaction;
        }

        // Exposes the provider transaction for repository coordination.
        public object RepositoryTransaction =>
            _transaction.GetDbTransaction();

        // Commits all changes within the transaction.
        public Task CommitAsync(
            CancellationToken cancellationToken = default)
        {
            return _transaction.CommitAsync(cancellationToken);
        }

        // Explicitly rolls back uncommitted changes.
        public Task RollbackAsync(
            CancellationToken cancellationToken = default)
        {
            return _transaction.RollbackAsync(cancellationToken);
        }

        // Releases the transaction before disposing its context.
        // Uncommitted changes are rolled back when disposed.
        public async ValueTask DisposeAsync()
        {
            try
            {
                await _transaction.DisposeAsync();
            }
            finally
            {
                await _context.DisposeAsync();
            }
        }
    }
}