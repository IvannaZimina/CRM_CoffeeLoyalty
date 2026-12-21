namespace CoffeeLoyalty.Core.Interfaces.Data;

// Defines a database transaction without depending on EF Core
// or a specific database provider.
public interface IDatabaseTransaction : IAsyncDisposable
{
    // ==========================================
    // TRANSACTION HANDLE (Repository coordination)
    // ==========================================

    // Provides an opaque transaction handle for existing
    // repository methods that participate in the transaction.
    object RepositoryTransaction { get; }

    // ==========================================
    // TRANSACTION OPERATIONS (Commit and rollback)
    // ==========================================

    // Commits all changes made within the transaction.
    Task CommitAsync(
        CancellationToken cancellationToken = default);

    // Explicitly rolls back all uncommitted changes.
    Task RollbackAsync(
        CancellationToken cancellationToken = default);
}