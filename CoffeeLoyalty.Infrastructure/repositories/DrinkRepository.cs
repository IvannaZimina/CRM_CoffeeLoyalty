using CoffeeLoyalty.Infrastructure.Data;
using CoffeeLoyalty.Core.DTOs;
using CoffeeLoyalty.Core.Interfaces.Repositories;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.resources;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using System.Diagnostics;

namespace CoffeeLoyalty.Infrastructure.Repositories;

// Provides EF Core data access operations for menu drinks.
public class DrinkRepository : IDrinkRepository
{
    // ==========================================
    // DEPENDENCIES (Database context factory)
    // ==========================================

    private readonly IDbContextFactory<CoffeeLoyaltyDbContext> _contextFactory;

    public DrinkRepository(IDbContextFactory<CoffeeLoyaltyDbContext> contextFactory)
    {
        _contextFactory = contextFactory
            ?? throw new ArgumentNullException(nameof(contextFactory));
    }

    // ==========================================
    // READ OPERATIONS (Menu and available drinks)
    // ==========================================

    // Returns all drinks, including inactive menu items.
    public Task<OperationResult<IReadOnlyList<Drink>>> GetAllAsync(
        CancellationToken cancellationToken = default) =>
        ReadDrinksAsync(availableOnly: false, cancellationToken);

    // Returns active drinks only, for cashier sales.
    public Task<OperationResult<IReadOnlyList<Drink>>> GetAvailableAsync(
        CancellationToken cancellationToken = default) =>
        ReadDrinksAsync(availableOnly: true, cancellationToken);

    // Reuses a single EF Core query for both menu lists.
    private async Task<OperationResult<IReadOnlyList<Drink>>> ReadDrinksAsync(
        bool availableOnly,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);

            IQueryable<Drink> query = context.Drinks.AsNoTracking();

            if (availableOnly)
            {
                query = query.Where(drink => drink.IsActive);
            }

            // Filtering and ordering are executed by SQLite.
            List<Drink> drinks = await query
                .OrderBy(drink => drink.Id)
                .ToListAsync(cancellationToken);

            return OperationResult<IReadOnlyList<Drink>>.Success(drinks.AsReadOnly());
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return DatabaseFailure<IReadOnlyList<Drink>>(ex);
        }
    }

    // Returns a drink by ID, including inactive menu items.
    public async Task<OperationResult<Drink>> GetByIdAsync(
        int drinkId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);

            Drink? drink = await context.Drinks
                .AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == drinkId, cancellationToken);

            if (drink is null)
            {
                return OperationResult<Drink>.Failure(
                    string.Format(CoreResources.DrinkValNameRequired, nameof(drinkId)),
                    nameof(GetByIdAsync));
            }

            return OperationResult<Drink>.Success(drink);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return DatabaseFailure<Drink>(ex);
        }
    }

    // ==========================================
    // CREATE OPERATIONS (Insert with optional external transaction)
    // ==========================================

    // Adds a drink without an external transaction.
    public Task<OperationResult<Drink>> AddAsync(
        Drink drink,
        CancellationToken cancellationToken = default) =>
        AddAsync(drink, null, cancellationToken);

    // Adds a drink using the caller's SQLite transaction when supplied.
    public async Task<OperationResult<Drink>> AddAsync(
        Drink drink,
        object? transaction,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(drink);
        cancellationToken.ThrowIfCancellationRequested();

        if (transaction is not null &&
            (transaction is not SqliteTransaction sqlite || sqlite.Connection is null))
        {
            return OperationResult<Drink>.Failure(
                CoreResources.PurchaseExternalTransactionInvalid, "INVALID_TRANSACTION");
        }

        try
        {
            // Preserve the outer import transaction until DataTransferService is migrated.
            await using var context = transaction is SqliteTransaction activeTransaction
                ? await ExternalTransactionDbContextFactory.CreateAsync(activeTransaction, cancellationToken)
                : await _contextFactory.CreateDbContextAsync(cancellationToken);

            // Match the original API: return a new object with a generated ID.
            // Do not modify the caller's drink or insert a caller-supplied ID.
            Drink created = new(
                drink.DrinkName,
                drink.DrinkPrice,
                drink.DrinkType,
                drink.IsActive,
                drink.DrinkImageLink);

            context.Drinks.Add(created);
            await context.SaveChangesAsync(cancellationToken);

            // The caller decides whether an external transaction is committed or rolled back.
            return OperationResult<Drink>.Success(created);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return DatabaseFailure<Drink>(ex);
        }
    }

    // ==========================================
    // UPDATE OPERATIONS (Drink details and menu availability)
    // ==========================================

    // Updates an existing drink without changing its ID.
    public async Task<OperationResult> UpdateAsync(
        Drink drink,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(drink);

        try
        {
            await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);

            Drink? existing = await context.Drinks
                .FirstOrDefaultAsync(item => item.Id == drink.Id, cancellationToken);

            if (existing is null)
            {
                return MissingDrink(nameof(drink.Id), nameof(UpdateAsync));
            }

            // EF Core applies the existing mappings for price, status and nullable image paths.
            existing.DrinkName = drink.DrinkName;
            existing.DrinkPrice = drink.DrinkPrice;
            existing.DrinkType = drink.DrinkType;
            existing.IsActive = drink.IsActive;
            existing.DrinkImageLink = drink.DrinkImageLink;

            await context.SaveChangesAsync(cancellationToken);

            // An unchanged existing record still counts as a successful update.
            return OperationResult.Success();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (DbUpdateConcurrencyException)
        {
            return MissingDrink(nameof(drink.Id), nameof(UpdateAsync));
        }
        catch (Exception ex)
        {
            return DatabaseFailure(ex);
        }
    }

    // Updates only the availability flag, preserving all other drink fields.
    public async Task<OperationResult> SetActiveStatusAsync(
        int drinkId,
        bool isActive,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);

            Drink? drink = await context.Drinks
                .FirstOrDefaultAsync(item => item.Id == drinkId, cancellationToken);

            if (drink is null)
            {
                return MissingDrink(nameof(drinkId), nameof(SetActiveStatusAsync));
            }

            drink.IsActive = isActive;
            await context.SaveChangesAsync(cancellationToken);

            return OperationResult.Success();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (DbUpdateConcurrencyException)
        {
            return MissingDrink(nameof(drinkId), nameof(SetActiveStatusAsync));
        }
        catch (Exception ex)
        {
            return DatabaseFailure(ex);
        }
    }

    // ==========================================
    // RESULT HELPERS (Preserve existing error contracts)
    // ==========================================

    private static OperationResult MissingDrink(string argument, string operation) =>
        OperationResult.Failure(
            string.Format(CoreResources.DrinkValNameRequired, argument),
            operation);

    private static OperationResult DatabaseFailure(Exception exception)
    {
        Trace.TraceWarning("DrinkRepository: {0}", exception.GetType().Name);
        return OperationResult.Failure(
            CoreResources.ErrorDatabaseConnection,
            nameof(CoreResources.ErrorDatabaseConnection));
    }

    private static OperationResult<T> DatabaseFailure<T>(Exception exception)
    {
        Trace.TraceWarning("DrinkRepository: {0}", exception.GetType().Name);
        return OperationResult<T>.Failure(
            CoreResources.ErrorDatabaseConnection,
            nameof(CoreResources.ErrorDatabaseConnection));
    }
}
