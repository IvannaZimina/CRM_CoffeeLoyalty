using CoffeeLoyalty.Infrastructure.Data;
using CoffeeLoyalty.Core.Interfaces.Repositories;
using CoffeeLoyalty.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace CoffeeLoyalty.Infrastructure.Repositories;

// Provides EF Core operations for customer loyalty categories.
public sealed class CategoryRepository : ICategoryRepository
{
    // ==========================================
    // DEPENDENCIES (Database context factory)
    // ==========================================

    private readonly IDbContextFactory<CoffeeLoyaltyDbContext> _contextFactory;

    public CategoryRepository(IDbContextFactory<CoffeeLoyaltyDbContext> contextFactory)
    {
        _contextFactory = contextFactory
            ?? throw new ArgumentNullException(nameof(contextFactory));
    }

    // ==========================================
    // READ OPERATIONS (Category lookup and listing)
    // ==========================================

    // Returns all categories ordered by ID as a read-only collection.
    public async Task<IReadOnlyList<CustomerCategory>> GetAllAsync(
        CancellationToken cancellationToken = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        // Read-only queries do not need change tracking.
        List<CustomerCategory> categories = await context.Categories
            .AsNoTracking()
            .OrderBy(category => category.Id)
            .ToListAsync(cancellationToken);

        return categories.AsReadOnly();
    }

    // Returns a category by ID, or null if it does not exist.
    public async Task<CustomerCategory?> GetByIdAsync(
        int id,
        CancellationToken cancellationToken = default)
    {
        if (id <= 0)
        {
            return null;
        }

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        return await context.Categories
            .AsNoTracking()
            .FirstOrDefaultAsync(category => category.Id == id, cancellationToken);
    }

    // ==========================================
    // WRITE OPERATIONS (Create and update categories)
    // ==========================================

    // Creates a category and returns its database-generated ID.
    public async Task<int> AddAsync(
        CustomerCategory category,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(category);

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        // Preserve the original insert behavior: SQLite always generates a new ID.
        // Do not insert a caller-supplied ID or change the input until saving succeeds.
        CustomerCategory newCategory = new(
            category.CategoryName,
            category.BonusAccrualRate,
            category.UpgradeThreshold);

        context.Categories.Add(newCategory);
        await context.SaveChangesAsync(cancellationToken);

        // EF Core populates the generated key after a successful insert.
        category.Id = newCategory.Id;
        return category.Id;
    }

    // Updates an existing category and reports whether it was found.
    public async Task<bool> UpdateAsync(
        CustomerCategory category,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(category);

        if (category.Id <= 0)
        {
            return false;
        }

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        // Load a tracked entity so EF Core can detect and persist changes.
        CustomerCategory? existing = await context.Categories
            .FirstOrDefaultAsync(item => item.Id == category.Id, cancellationToken);

        if (existing is null)
        {
            return false;
        }

        existing.CategoryName = category.CategoryName;
        existing.BonusAccrualRate = category.BonusAccrualRate;
        existing.UpgradeThreshold = category.UpgradeThreshold;

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // A category removed after lookup is no longer available to update.
            return false;
        }

        // An existing category is a successful update even if no values changed.
        return true;
    }
}
