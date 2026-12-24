using CoffeeLoyalty.Infrastructure.Data;
using CoffeeLoyalty.Core.Interfaces.Repositories;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.resources;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace CoffeeLoyalty.Infrastructure.Repositories;

// Provides EF Core operations for customer loyalty cards.
public sealed class CardRepository : ICardRepository
{
    // ==========================================
    // DEPENDENCIES (Database context factory)
    // ==========================================

    private readonly IDbContextFactory<CoffeeLoyaltyDbContext> _contextFactory;

    public CardRepository(IDbContextFactory<CoffeeLoyaltyDbContext> contextFactory)
    {
        _contextFactory = contextFactory
            ?? throw new ArgumentNullException(nameof(contextFactory));
    }

    // ==========================================
    // READ OPERATIONS (Card listing and lookup)
    // ==========================================

    // Returns all cards in ID order, including blocked cards.
    public async Task<IReadOnlyList<LoyaltyCard>> GetAllAsync(
        CancellationToken cancellationToken = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        List<LoyaltyCard> cards = await context.Cards
            .AsNoTracking()
            .OrderBy(card => card.Id)
            .ToListAsync(cancellationToken);

        return cards.AsReadOnly();
    }

    // Finds a card by ID or returns null.
    public async Task<LoyaltyCard?> GetByIdAsync(
        int cardId,
        CancellationToken cancellationToken = default)
    {
        if (cardId <= 0)
        {
            return null;
        }

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        return await context.Cards
            .AsNoTracking()
            .FirstOrDefaultAsync(card => card.Id == cardId, cancellationToken);
    }

    // Returns every card belonging to a customer, including blocked cards.
    public async Task<IReadOnlyList<LoyaltyCard>> GetByCustomerIdAsync(
        int customerId,
        CancellationToken cancellationToken = default)
    {
        if (customerId <= 0)
        {
            return Array.Empty<LoyaltyCard>();
        }

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        List<LoyaltyCard> cards = await context.Cards
            .AsNoTracking()
            .Where(card => card.CustomerId == customerId)
            .OrderBy(card => card.Id)
            .ToListAsync(cancellationToken);

        return cards.AsReadOnly();
    }

    // ==========================================
    // CREATE OPERATIONS (Issue cards with optional transaction)
    // ==========================================

    // Issues a card without an external transaction.
    public Task<int> AddAsync(
        LoyaltyCard card,
        CancellationToken cancellationToken = default) =>
        AddAsync(card, null, cancellationToken);

    // Issues a card inside the caller's transaction when supplied.
    public Task<int> AddAsync(
        LoyaltyCard card,
        object? transaction,
        CancellationToken cancellationToken = default) =>
        InsertAsync(card, transaction, null, cancellationToken);

    // Only the import path accepts an explicitly supplied ID.
    public async Task<int> AddWithExplicitIdAsync(
        LoyaltyCard card,
        int explicitId,
        object transaction,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(transaction);
        if (explicitId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(explicitId),
                CoreResources.ValImportedCardIdPositive);
        }

        return await InsertAsync(card, transaction, explicitId, cancellationToken);
    }

    private async Task<int> InsertAsync(
        LoyaltyCard card,
        object? transaction,
        int? explicitId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(card);

        await using var context = await CreateContextAsync(transaction, cancellationToken);

        // A zero key uses SQLite-generated identity; a positive explicit key is inserted as supplied.
        // AddAsync never uses the input card's ID. Foreign keys and uniqueness remain DB constraints.
        LoyaltyCard created = new(card.CustomerId, card.IsActive) { Id = explicitId ?? 0 };

        context.Cards.Add(created);
        await context.SaveChangesAsync(cancellationToken);

        // Assign the persisted ID after a successful insert.
        // The caller still controls the final commit of an external transaction.
        card.Id = created.Id;
        return card.Id;
    }

    // ==========================================
    // ACTIVE STATUS (Block or reactivate a card)
    // ==========================================

    // Changes only the active flag without deleting the card or its purchase history.
    public async Task<bool> SetActiveStatusAsync(
        int cardId,
        bool isActive,
        CancellationToken cancellationToken = default)
    {
        if (cardId <= 0)
        {
            return false;
        }

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        // Update the flag directly in SQLite without tracking or modifying the owner.
        int affectedRows = await context.Cards
            .Where(card => card.Id == cardId)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(card => card.IsActive, isActive),
                cancellationToken);

        return affectedRows > 0;
    }

    // ==========================================
    // TRANSACTION SUPPORT (Share the caller's database transaction)
    // ==========================================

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

        // Join the same transaction used by CustomerRepository or DataTransferService.
        // The caller owns the connection, commit and rollback.
        return await ExternalTransactionDbContextFactory.CreateAsync(
            activeTransaction, cancellationToken);
    }
}
