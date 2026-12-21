using CoffeeLoyalty.Infrastructure.Data;
using CoffeeLoyalty.Core.DTOs;
using CoffeeLoyalty.Core.Interfaces.Repositories;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.resources;
using CoffeeLoyalty.Core.Validation;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace CoffeeLoyalty.Infrastructure.Repositories;

// Provides EF Core data access for the per-card drink counters (USER_DRINK).
// Supports atomic increments and the caller's checkout transaction.
public class UserDrinkRepository : IUserDrinkRepository
{
    // ==========================================
    // DEPENDENCIES (Database context factory)
    // ==========================================

    private readonly IDbContextFactory<CoffeeLoyaltyDbContext> _contextFactory;

    public UserDrinkRepository(IDbContextFactory<CoffeeLoyaltyDbContext> contextFactory)
    {
        _contextFactory = contextFactory
            ?? throw new ArgumentNullException(nameof(contextFactory));
    }

    // ==========================================
    // READ OPERATIONS (Customer drink history)
    // ==========================================

    // Returns individual counters across all of the customer's cards.
    // Includes blocked cards and preserves the existing quantity/drink ordering.
    public async Task<OperationResult<IReadOnlyList<UserDrink>>> GetByCustomerIdAsync(
        int customerId,
        CancellationToken cancellationToken = default)
    {
        if (!ValidationHelper.IsPositive(customerId))
        {
            return OperationResult<IReadOnlyList<UserDrink>>.Failure(
                string.Format(CoreResources.PurchaseInvalidCustomerId, customerId),
                "INVALID_CUSTOMER_ID");
        }

        try
        {
            await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);

            // EF Core translates this LINQ join into a database-side query.
            IQueryable<UserDrink> query =
                from counter in context.UserDrinks
                join card in context.Cards on counter.CardId equals card.Id
                where card.CustomerId == customerId
                select counter;

            List<UserDrink> counters = await query
                .AsNoTracking()
                .OrderByDescending(counter => counter.Quantity)
                .ThenBy(counter => counter.DrinkId)
                .ToListAsync(cancellationToken);

            return OperationResult<IReadOnlyList<UserDrink>>.Success(counters);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (SqliteException ex)
        {
            return DatabaseFailure<IReadOnlyList<UserDrink>>(ex);
        }
        catch (Exception ex)
        {
            TraceFailure(ex);
            return OperationResult<IReadOnlyList<UserDrink>>.Failure(
                CoreResources.ErrorUserDrinkReadFailed, "USER_DRINK_GET_ERROR");
        }
    }

    // ==========================================
    // UPSERT OPERATIONS (Insert or increment a counter)
    // ==========================================

    // Adds a counter for a new card/drink pair or increments an existing counter.
    public async Task<OperationResult<UserDrink>> UpsertQuantityAsync(
        int cardId,
        int drinkId,
        int quantityDelta,
        object? transaction = null,
        CancellationToken cancellationToken = default)
    {
        // Preserve the existing validation order, resource messages, and error codes.
        if (!ValidationHelper.IsPositive(cardId))
        {
            return OperationResult<UserDrink>.Failure(
                string.Format(CoreResources.UserDrinkValCardIdPositive, nameof(cardId), cardId),
                "INVALID_CARD_ID");
        }

        if (!ValidationHelper.IsPositive(drinkId))
        {
            return OperationResult<UserDrink>.Failure(
                string.Format(CoreResources.UserDrinkValDrinkIdPositive, nameof(drinkId), drinkId),
                "INVALID_DRINK_ID");
        }

        if (!ValidationHelper.IsPositive(quantityDelta))
        {
            return OperationResult<UserDrink>.Failure(
                string.Format(CoreResources.UserDrinkQuantityDeltaPositive, nameof(quantityDelta), quantityDelta),
                "INVALID_QUANTITY_DELTA");
        }

        // Never save independently when the caller supplied an invalid transaction.
        if (transaction is not null &&
            (transaction is not SqliteTransaction external || external.Connection is null))
        {
            return OperationResult<UserDrink>.Failure(
                CoreResources.UserDrinkExternalTransactionInvalid, "INVALID_TRANSACTION");
        }

        try
        {
            await using var context = await CreateContextAsync(transaction, cancellationToken);

            if (transaction is not null)
            {
                // Checkout owns the transaction and decides whether to commit or roll back.
                return await UpsertCoreAsync(context, cardId, drinkId, quantityDelta, cancellationToken);
            }

            // ExecuteUpdate, a possible insert, and the final read share one transaction.
            // SQLite permits only one writer at a time, preventing competing inserts or
            // lost increments for the same card/drink pair.
            await using var localTransaction =
                await context.Database.BeginTransactionAsync(cancellationToken);

            OperationResult<UserDrink> result =
                await UpsertCoreAsync(context, cardId, drinkId, quantityDelta, cancellationToken);

            // Disposing an uncommitted transaction rolls back failed changes.
            if (result.IsSuccess)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await localTransaction.CommitAsync(CancellationToken.None);
            }

            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqliteException)
        {
            return DatabaseFailure<UserDrink>(ex);
        }
        catch (SqliteException ex)
        {
            return DatabaseFailure<UserDrink>(ex);
        }
        catch (Exception ex)
        {
            TraceFailure(ex);
            return OperationResult<UserDrink>.Failure(
                CoreResources.UserDrinkUpdateFailed, "USER_DRINK_UPSERT_ERROR");
        }
    }

    // ==========================================
    // UPSERT HELPER (Database-side update and insert)
    // ==========================================

    private static async Task<OperationResult<UserDrink>> UpsertCoreAsync(
        CoffeeLoyaltyDbContext context,
        int cardId,
        int drinkId,
        int quantityDelta,
        CancellationToken cancellationToken)
    {
        IQueryable<UserDrink> matching = context.UserDrinks
            .Where(counter => counter.CardId == cardId && counter.DrinkId == drinkId);

        // Update first, inside the write transaction, instead of reading and overwriting a stale value.
        // Guard against storing a quantity that exceeds the C# Int32 model's range.
        int maxPreviousQuantity = int.MaxValue - quantityDelta;

        int updatedRows = await matching
            .Where(counter => counter.Quantity <= maxPreviousQuantity)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(
                    counter => counter.Quantity, counter => counter.Quantity + quantityDelta),
                cancellationToken);

        if (updatedRows == 0)
        {
            // An existing row that could not be incremented would exceed Int32.MaxValue.
            // Reject the operation without changing its stored quantity.
            if (await matching.AnyAsync(cancellationToken))
            {
                return OperationResult<UserDrink>.Failure(
                    CoreResources.UserDrinkUpdateFailed, "USER_DRINK_UPSERT_ERROR");
            }

            // No row exists: insert a new counter with a generated ID.
            // The mapped unique (CardId, DrinkId) index and foreign keys enforce integrity.
            context.UserDrinks.Add(new UserDrink(cardId, drinkId, quantityDelta));
            await context.SaveChangesAsync(cancellationToken);
        }

        // Read the saved counter in the same transaction, without stale tracked values.
        UserDrink? saved = await matching
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);

        return saved is null
            ? OperationResult<UserDrink>.Failure(CoreResources.ErrorDatabaseConnection, "UPSERT_READ_FAILED")
            : OperationResult<UserDrink>.Success(saved);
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
            return await ExternalTransactionDbContextFactory.CreateAsync(external, cancellationToken);
        }

        return await _contextFactory.CreateDbContextAsync(cancellationToken);
    }

    // ==========================================
    // ERROR HANDLING (Existing resource messages and result codes)
    // ==========================================

    private static void TraceFailure(Exception exception) =>
        System.Diagnostics.Trace.TraceWarning("UserDrinkRepository: {0}", exception.GetType().Name);

    private static OperationResult<T> DatabaseFailure<T>(Exception exception)
    {
        TraceFailure(exception);
        return OperationResult<T>.Failure(CoreResources.ErrorDatabaseConnection, "DB_ERROR");
    }
}
