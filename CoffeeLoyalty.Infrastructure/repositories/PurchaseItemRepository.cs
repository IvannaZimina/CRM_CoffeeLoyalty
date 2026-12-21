using CoffeeLoyalty.Infrastructure.Data;
using CoffeeLoyalty.Core.DTOs;
using CoffeeLoyalty.Core.Interfaces.Repositories;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.resources;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace CoffeeLoyalty.Infrastructure.Repositories;

// Provides EF Core data access for receipt line items (PURCHASE_ITEM).
// Preserves the result contract and supports the caller's checkout transaction.
public class PurchaseItemRepository : IPurchaseItemRepository
{
    // ==========================================
    // DEPENDENCIES (Database context factory)
    // ==========================================

    private readonly IDbContextFactory<CoffeeLoyaltyDbContext> _contextFactory;

    public PurchaseItemRepository(IDbContextFactory<CoffeeLoyaltyDbContext> contextFactory)
    {
        _contextFactory = contextFactory
            ?? throw new ArgumentNullException(nameof(contextFactory));
    }

    // ==========================================
    // CREATE OPERATIONS (Save individual receipt items)
    // ==========================================

    // Inserts a line item and returns the original model with its generated ID.
    public async Task<OperationResult<PurchaseItem>> AddAsync(
        PurchaseItem item,
        object? transaction = null,
        CancellationToken cancellationToken = default)
    {
        if (item is null)
        {
            return OperationResult<PurchaseItem>.Failure(
                CoreResources.ValRequiredField, "INVALID_PURCHASE_ITEM");
        }

        // Do not save outside checkout when an invalid transaction is supplied.
        if (IsInvalidTransaction(transaction))
        {
            return OperationResult<PurchaseItem>.Failure(
                CoreResources.PurchaseItemExternalTransactionInvalid, "INVALID_TRANSACTION");
        }

        try
        {
            await using var context = await CreateContextAsync(transaction, cancellationToken);

            // The database generates a new ID and preserves the price at purchase time.
            PurchaseItem created = CreateItemCopy(item);
            context.PurchaseItems.Add(created);
            await context.SaveChangesAsync(cancellationToken);

            item.Id = created.Id;
            return OperationResult<PurchaseItem>.Success(item);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqliteException)
        {
            return DatabaseFailure<PurchaseItem>(ex);
        }
        catch (SqliteException ex)
        {
            return DatabaseFailure<PurchaseItem>(ex);
        }
        catch (Exception ex)
        {
            TraceFailure(ex);
            return OperationResult<PurchaseItem>.Failure(
                CoreResources.PurchaseItemsSaveFailed, "PURCHASE_ITEM_ADD_ERROR");
        }
    }

    // ==========================================
    // BATCH OPERATIONS (Save receipt items atomically)
    // ==========================================

    // Inserts all line items together, using the existing transaction when supplied.
    public async Task<OperationResult> AddRangeAsync(
        IEnumerable<PurchaseItem> items,
        object? transaction = null,
        CancellationToken cancellationToken = default)
    {
        if (items is null)
        {
            return OperationResult.Failure(CoreResources.ValRequiredField, "INVALID_PURCHASE_ITEMS");
        }

        // Enumerate once and validate the entire collection before saving anything.
        List<PurchaseItem> itemList = items.ToList();

        if (itemList.Count == 0)
        {
            return OperationResult.Failure(
                CoreResources.PurchaseItemCollectionEmpty, "EMPTY_PURCHASE_ITEMS");
        }

        if (itemList.Any(item => item is null))
        {
            return OperationResult.Failure(CoreResources.ValRequiredField, "INVALID_PURCHASE_ITEM");
        }

        if (IsInvalidTransaction(transaction))
        {
            return OperationResult.Failure(
                CoreResources.PurchaseItemExternalTransactionInvalid, "INVALID_TRANSACTION");
        }

        try
        {
            await using var context = await CreateContextAsync(transaction, cancellationToken);

            // Create a separate tracked entity for each submitted item.
            // This prevents caller-supplied IDs from becoming explicit database keys.
            List<PurchaseItem> created = itemList.Select(CreateItemCopy).ToList();
            context.PurchaseItems.AddRange(created);

            // One SaveChanges call saves the entire batch atomically.
            // EF Core manages its transaction or a savepoint in the caller's transaction.
            await context.SaveChangesAsync(cancellationToken);

            // Assign generated IDs only when every item was saved successfully.
            // An external transaction can still be rolled back by its owner.
            for (int index = 0; index < itemList.Count; index++)
            {
                itemList[index].Id = created[index].Id;
            }

            return OperationResult.Success();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqliteException)
        {
            TraceFailure(ex);
            return OperationResult.Failure(CoreResources.ErrorDatabaseConnection, "DB_ERROR");
        }
        catch (SqliteException ex)
        {
            TraceFailure(ex);
            return OperationResult.Failure(CoreResources.ErrorDatabaseConnection, "DB_ERROR");
        }
        catch (Exception ex)
        {
            TraceFailure(ex);
            return OperationResult.Failure(
                CoreResources.PurchaseItemsSaveFailed, "PURCHASE_ITEM_ADD_RANGE_ERROR");
        }
    }

    // ==========================================
    // READ OPERATIONS (Receipt line-item lookup)
    // ==========================================

    // Returns the selected receipt's items in their original database ID order.
    public async Task<OperationResult<IReadOnlyList<PurchaseItem>>> GetByPurchaseIdAsync(
        int purchaseId,
        CancellationToken cancellationToken = default)
    {
        if (purchaseId <= 0)
        {
            return OperationResult<IReadOnlyList<PurchaseItem>>.Failure(
                string.Format(CoreResources.PurchaseItemValPurchaseIdPositive, nameof(purchaseId), purchaseId),
                "INVALID_ID");
        }

        try
        {
            await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);

            List<PurchaseItem> items = await context.PurchaseItems
                .AsNoTracking()
                .Where(item => item.PurchaseId == purchaseId)
                .OrderBy(item => item.Id)
                .ToListAsync(cancellationToken);

            return OperationResult<IReadOnlyList<PurchaseItem>>.Success(items);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (SqliteException ex)
        {
            return DatabaseFailure<IReadOnlyList<PurchaseItem>>(ex);
        }
        catch (Exception ex)
        {
            TraceFailure(ex);
            return OperationResult<IReadOnlyList<PurchaseItem>>.Failure(
                CoreResources.ErrorPurchaseItemsReadFailed, "PURCHASE_ITEM_GET_ERROR");
        }
    }

    // ==========================================
    // TRANSACTION SUPPORT (Share the caller's transaction)
    // ==========================================

    private static bool IsInvalidTransaction(object? transaction) =>
        transaction is not null &&
        (transaction is not SqliteTransaction external || external.Connection is null);

    private async Task<CoffeeLoyaltyDbContext> CreateContextAsync(
        object? transaction,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (transaction is SqliteTransaction external)
        {
            // The caller owns the connection, commit, and rollback.
            return await ExternalTransactionDbContextFactory.CreateAsync(external, cancellationToken);
        }

        return await _contextFactory.CreateDbContextAsync(cancellationToken);
    }

    // ==========================================
    // SHARED HELPERS (Entity copies and safe error results)
    // ==========================================

    // Copies receipt values without copying the caller's database ID.
    private static PurchaseItem CreateItemCopy(PurchaseItem item) =>
        new(item.PurchaseId, item.DrinkId, item.Quantity, item.UnitPrice);

    private static void TraceFailure(Exception exception) =>
        System.Diagnostics.Trace.TraceWarning("PurchaseItemRepository: {0}", exception.GetType().Name);

    private static OperationResult<T> DatabaseFailure<T>(Exception exception)
    {
        TraceFailure(exception);
        return OperationResult<T>.Failure(CoreResources.ErrorDatabaseConnection, "DB_ERROR");
    }
}
