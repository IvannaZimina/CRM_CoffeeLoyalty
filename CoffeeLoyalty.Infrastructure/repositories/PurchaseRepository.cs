using CoffeeLoyalty.Infrastructure.Data;
using CoffeeLoyalty.Core.DTOs;
using CoffeeLoyalty.Core.Interfaces.Repositories;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.resources;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace CoffeeLoyalty.Infrastructure.Repositories;

// Provides EF Core data access for receipt headers (PURCHASES).
// Preserves the existing result contract and external checkout transaction support.
public class PurchaseRepository : IPurchaseRepository
{
    // ==========================================
    // DEPENDENCIES (Database context factory)
    // ==========================================

    private readonly IDbContextFactory<CoffeeLoyaltyDbContext> _contextFactory;

    public PurchaseRepository(IDbContextFactory<CoffeeLoyaltyDbContext> contextFactory)
    {
        _contextFactory = contextFactory
            ?? throw new ArgumentNullException(nameof(contextFactory));
    }

    // ==========================================
    // CREATE OPERATIONS (Save receipt headers)
    // ==========================================

    // Inserts a purchase and returns the original model with its generated database ID.
    public async Task<OperationResult<Purchase>> AddAsync(
        Purchase purchase,
        object? transaction = null,
        CancellationToken cancellationToken = default)
    {
        if (purchase is null)
        {
            return OperationResult<Purchase>.Failure(
                CoreResources.ValRequiredField, "INVALID_PURCHASE");
        }

        // Never silently fall back to a standalone insert for an invalid transaction.
        // Doing so could commit a purchase outside the caller's checkout transaction.
        if (transaction is not null &&
            (transaction is not SqliteTransaction external || external.Connection is null))
        {
            return OperationResult<Purchase>.Failure(
                CoreResources.PurchaseExternalTransactionInvalid, "INVALID_TRANSACTION");
        }

        try
        {
            await using var context = await CreateContextAsync(transaction, cancellationToken);

            // Preserve database-generated IDs and all submitted receipt values.
            // CardId can be null for a walk-in purchase.
            Purchase created = new(
                employeeId: purchase.EmployeeId,
                totalAmount: purchase.TotalAmount,
                bonusesSpent: purchase.BonusesSpent,
                bonusesEarned: purchase.BonusesEarned,
                cardId: purchase.CardId,
                timeStamp: purchase.TimeStamp);

            context.Purchases.Add(created);
            await context.SaveChangesAsync(cancellationToken);

            // The caller still owns commit and rollback when using an external transaction.
            purchase.Id = created.Id;
            return OperationResult<Purchase>.Success(purchase);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqliteException)
        {
            // EF Core wraps SQLite insert errors, including foreign key violations.
            return DatabaseFailure<Purchase>(ex);
        }
        catch (SqliteException ex)
        {
            return DatabaseFailure<Purchase>(ex);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning("PurchaseRepository: {0}", ex.GetType().Name);
            return OperationResult<Purchase>.Failure(
                CoreResources.PurchaseSaveFailed, "PURCHASE_ADD_ERROR");
        }
    }

    // ==========================================
    // READ OPERATIONS (Receipt lookup and history)
    // ==========================================

    // Retrieves a purchase by its database ID.
    public async Task<OperationResult<Purchase>> GetByIdAsync(
        int purchaseId,
        CancellationToken cancellationToken = default)
    {
        if (purchaseId <= 0)
        {
            return OperationResult<Purchase>.Failure(
                string.Format(CoreResources.PurchaseResultValPurchaseIdPositive, nameof(purchaseId), purchaseId),
                "INVALID_ID");
        }

        try
        {
            await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);

            Purchase? purchase = await context.Purchases
                .AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == purchaseId, cancellationToken);

            return purchase is null
                ? OperationResult<Purchase>.Failure(CoreResources.PurchaseNotFound, "NOT_FOUND")
                : OperationResult<Purchase>.Success(purchase);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (SqliteException ex)
        {
            return DatabaseFailure<Purchase>(ex);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning("PurchaseRepository: {0}", ex.GetType().Name);
            return OperationResult<Purchase>.Failure(
                CoreResources.ErrorPurchaseReadFailed, "PURCHASE_GET_ERROR");
        }
    }

    // Retrieves purchases associated with any of the customer's cards.
    // Includes historical purchases on blocked cards and excludes walk-in receipts.
    public async Task<OperationResult<IReadOnlyList<Purchase>>> GetByCustomerAsync(
        int customerId,
        CancellationToken cancellationToken = default)
    {
        if (customerId <= 0)
        {
            return OperationResult<IReadOnlyList<Purchase>>.Failure(
                string.Format(CoreResources.PurchaseInvalidCustomerId, customerId),
                "INVALID_ID");
        }

        try
        {
            await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);

            // EF Core translates the LINQ join into a database-side join on CardId.
            IQueryable<Purchase> query =
                from purchase in context.Purchases
                join card in context.Cards on purchase.CardId equals (int?)card.Id
                where card.CustomerId == customerId
                select purchase;

            return await ReadPurchasesAsync(query, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (SqliteException ex)
        {
            return DatabaseFailure<IReadOnlyList<Purchase>>(ex);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning("PurchaseRepository: {0}", ex.GetType().Name);
            return OperationResult<IReadOnlyList<Purchase>>.Failure(
                CoreResources.ErrorPurchaseReadFailed, "PURCHASE_GET_BY_CUSTOMER_ERROR");
        }
    }

    // Retrieves the complete receipt history, including walk-in purchases.
    public async Task<OperationResult<IReadOnlyList<Purchase>>> GetAllAsync(
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
            return await ReadPurchasesAsync(context.Purchases, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (SqliteException ex)
        {
            return DatabaseFailure<IReadOnlyList<Purchase>>(ex);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning("PurchaseRepository: {0}", ex.GetType().Name);
            return OperationResult<IReadOnlyList<Purchase>>.Failure(
                CoreResources.ErrorPurchaseReadFailed, "PURCHASE_GET_ALL_ERROR");
        }
    }

    // ==========================================
    // QUERY HELPER (Shared receipt history ordering)
    // ==========================================

    // Preserves the original SQLite ordering by stored timestamp and descending purchase ID.
    // Checkout creates UTC timestamps; no change to the timestamp storage format is required.
    private static async Task<OperationResult<IReadOnlyList<Purchase>>> ReadPurchasesAsync(
        IQueryable<Purchase> query,
        CancellationToken cancellationToken)
    {
        List<Purchase> purchases = await query
            .AsNoTracking()
            .OrderByDescending(purchase => purchase.TimeStamp)
            .ThenByDescending(purchase => purchase.Id)
            .ToListAsync(cancellationToken);

        return OperationResult<IReadOnlyList<Purchase>>.Success(purchases);
    }

    // ==========================================
    // TRANSACTION SUPPORT (Share the caller's transaction)
    // ==========================================

    private async Task<CoffeeLoyaltyDbContext> CreateContextAsync(
        object? transaction,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (transaction is SqliteTransaction external)
        {
            // Use the same connection and transaction as the remaining checkout operations.
            return await ExternalTransactionDbContextFactory.CreateAsync(external, cancellationToken);
        }

        return await _contextFactory.CreateDbContextAsync(cancellationToken);
    }

    // ==========================================
    // ERROR HANDLING (Preserve existing resource messages and error codes)
    // ==========================================

    private static OperationResult<T> DatabaseFailure<T>(Exception exception)
    {
        // Log only the exception type, without SQL or user data.
        System.Diagnostics.Trace.TraceWarning("PurchaseRepository: {0}", exception.GetType().Name);
        return OperationResult<T>.Failure(CoreResources.ErrorDatabaseConnection, "DB_ERROR");
    }
}
