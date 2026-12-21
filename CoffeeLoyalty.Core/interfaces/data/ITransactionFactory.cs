using System.Data;

namespace CoffeeLoyalty.Core.Interfaces.Data;

// Defines how business services request a new database
// transaction without knowing its implementation.
public interface ITransactionFactory
{
    // ==========================================
    // TRANSACTION CREATION (Start a database transaction)
    // ==========================================

    // Creates a new independent database transaction.
    // The caller is responsible for committing and disposing it.
    // When no isolation level is specified, the provider default is used.
    Task<IDatabaseTransaction> BeginAsync(
        CancellationToken cancellationToken = default,
        IsolationLevel? isolationLevel = null);
}