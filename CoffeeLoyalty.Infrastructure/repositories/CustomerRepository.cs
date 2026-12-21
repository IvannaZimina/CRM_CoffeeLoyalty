using CoffeeLoyalty.Infrastructure.Data;
using CoffeeLoyalty.Core.Interfaces.Repositories;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.resources;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace CoffeeLoyalty.Infrastructure.Repositories;

// Provides EF Core access to customer accounts and loyalty balances.
public sealed class CustomerRepository : ICustomerRepository
{
    // ==========================================
    // DEPENDENCIES (Database context factory)
    // ==========================================

    private readonly IDbContextFactory<CoffeeLoyaltyDbContext> _contextFactory;

    public CustomerRepository(IDbContextFactory<CoffeeLoyaltyDbContext> contextFactory)
    {
        _contextFactory = contextFactory
            ?? throw new ArgumentNullException(nameof(contextFactory));
    }

    // ==========================================
    // READ OPERATIONS (Customer listing and lookup)
    // ==========================================

    // Returns all customers in ID order, including inactive accounts.
    public async Task<IReadOnlyList<Customer>> GetAllAsync(
        CancellationToken cancellationToken = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        List<Customer> customers = await context.Customers
            .AsNoTracking()
            .OrderBy(customer => customer.Id)
            .ToListAsync(cancellationToken);

        return customers.AsReadOnly();
    }

    // Finds a customer by ID or returns null.
    public async Task<Customer?> GetByIdAsync(
        int id,
        CancellationToken cancellationToken = default)
    {
        if (id <= 0)
        {
            return null;
        }

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        return await context.Customers
            .AsNoTracking()
            .FirstOrDefaultAsync(customer => customer.Id == id, cancellationToken);
    }

    // ==========================================
    // CARD LOOKUP (Find the customer linked to a loyalty card)
    // ==========================================

    // Finds the owner of a card, regardless of customer or card active status.
    public async Task<Customer?> GetByCardAsync(
        int cardId,
        CancellationToken cancellationToken = default)
    {
        if (cardId <= 0)
        {
            return null;
        }

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        // EF Core translates the LINQ join into a database query.
        // Active status and role restrictions remain in the service layer.
        var query =
            from customer in context.Customers.AsNoTracking()
            join card in context.Cards.AsNoTracking()
                on customer.Id equals card.CustomerId
            where card.Id == cardId
            select customer;

        return await query.FirstOrDefaultAsync(cancellationToken);
    }

    // ==========================================
    // CREATE OPERATIONS (Standalone or external transaction)
    // ==========================================

    // Adds a customer without an external transaction.
    public Task<int> AddAsync(
        Customer customer,
        CancellationToken cancellationToken = default) =>
        AddAsync(customer, null, cancellationToken);

    // Adds a customer and returns the generated database ID.
    public async Task<int> AddAsync(
        Customer customer,
        object? transaction,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(customer);

        await using var context = await CreateContextAsync(transaction, cancellationToken);

        // Insert a new record without a caller-supplied ID.
        Customer created = CopyCustomer(customer);

        context.Customers.Add(created);
        await context.SaveChangesAsync(cancellationToken);

        // Assign the generated ID only after the insert succeeds.
        // If an external transaction is supplied, final commit belongs to its caller.
        customer.Id = created.Id;
        return customer.Id;
    }

    // ==========================================
    // UPDATE OPERATIONS (Customer details and loyalty balance)
    // ==========================================

    // Updates a customer without an external transaction.
    public Task<bool> UpdateAsync(
        Customer customer,
        CancellationToken cancellationToken = default) =>
        UpdateAsync(customer, null, cancellationToken);

    // Updates customer details in the supplied transaction when present.
    public async Task<bool> UpdateAsync(
        Customer customer,
        object? transaction,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(customer);

        if (customer.Id <= 0)
        {
            return false;
        }

        await using var context = await CreateContextAsync(transaction, cancellationToken);

        // Preserve the original full-row update, including category, balance and timestamp.
        // A detached copy prevents EF Core from tracking changes to the caller's object.
        Customer updated = CopyCustomer(customer);
        updated.Id = customer.Id;

        context.Customers.Update(updated);

        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            // EF Core reports a concurrency exception if the target ID no longer exists.
            return false;
        }
    }

    // ==========================================
    // ACTIVE STATUS (Change only the active flag)
    // ==========================================

    // Activates or deactivates an account without modifying other customer fields.
    public async Task<bool> SetActiveStatusAsync(
        int customerId,
        bool isActive,
        CancellationToken cancellationToken = default)
    {
        if (customerId <= 0)
        {
            return false;
        }

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        // ExecuteUpdateAsync sends a single UPDATE statement directly to SQLite.
        // No tracked entity or additional SaveChangesAsync call is required.
        int affectedRows = await context.Customers
            .Where(customer => customer.Id == customerId)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(customer => customer.IsActive, isActive),
                cancellationToken);

        return affectedRows > 0;
    }

    // ==========================================
    // TRANSACTION SUPPORT (Share the caller's database transaction)
    // ==========================================

    // Selects a normal EF Core context or joins an existing SQLite transaction.
    private async Task<CoffeeLoyaltyDbContext> CreateContextAsync(
        object? transaction,
        CancellationToken cancellationToken)
    {
        if (transaction is null)
        {
            return await _contextFactory.CreateDbContextAsync(cancellationToken);
        }

        if (transaction is not SqliteTransaction activeTransaction ||
            activeTransaction.Connection is null)
        {
            throw new ArgumentException(
                CoreResources.PurchaseExternalTransactionInvalid,
                nameof(transaction));
        }

        // Reuse the adapter introduced for DrinkRepository.
        // The repository must not commit, roll back or dispose the caller's transaction.
        return await ExternalTransactionDbContextFactory.CreateAsync(
            activeTransaction, cancellationToken);
    }

    // ==========================================
    // ENTITY HELPERS (Preserve validated customer values)
    // ==========================================

    // Creates an independent customer entity without copying its database ID.
    private static Customer CopyCustomer(Customer customer) =>
        new(
            customer.CategoryId,
            customer.CustomerName,
            customer.BonusBalance,
            customer.BirthDate,
            customer.IsActive,
            customer.TimeStamp);
}
