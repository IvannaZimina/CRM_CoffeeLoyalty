using CoffeeLoyalty.Infrastructure.Data;
using CoffeeLoyalty.Core.Interfaces.Repositories;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.resources;
using Microsoft.EntityFrameworkCore;

namespace CoffeeLoyalty.Infrastructure.Repositories;

// Provides EF Core data access for employee accounts.
public sealed class EmployeeRepository : IEmployeeRepository
{
    // ==========================================
    // DEPENDENCIES (Database context factory)
    // ==========================================

    private readonly IDbContextFactory<CoffeeLoyaltyDbContext> _contextFactory;

    public EmployeeRepository(IDbContextFactory<CoffeeLoyaltyDbContext> contextFactory)
    {
        _contextFactory = contextFactory
            ?? throw new ArgumentNullException(nameof(contextFactory));
    }

    // ==========================================
    // READ OPERATIONS (Employee listing and lookup)
    // ==========================================

    // Returns all employees ordered by ID, including inactive accounts.
    public async Task<IReadOnlyList<Employee>> GetAllAsync(
        CancellationToken cancellationToken = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        // Account lookup does not require change tracking.
        List<Employee> employees = await context.Employees
            .AsNoTracking()
            .OrderBy(employee => employee.Id)
            .ToListAsync(cancellationToken);

        return employees.AsReadOnly();
    }

    // Finds an employee by ID or returns null.
    public async Task<Employee?> GetByIdAsync(
        int id,
        CancellationToken cancellationToken = default)
    {
        if (id <= 0)
        {
            return null;
        }

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        return await context.Employees
            .AsNoTracking()
            .FirstOrDefaultAsync(employee => employee.Id == id, cancellationToken);
    }

    // Finds an employee by exact name or login, including inactive accounts.
    public async Task<Employee?> GetByNameAsync(
        string employeeName,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(employeeName))
        {
            return null;
        }

        // Preserve the original lookup behavior without changing case sensitivity.
        string normalizedName = employeeName.Trim();

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        return await context.Employees
            .AsNoTracking()
            .FirstOrDefaultAsync(
                employee => employee.EmployeeName == normalizedName,
                cancellationToken);
    }

    // ==========================================
    // WRITE OPERATIONS (Create and update accounts)
    // ==========================================

    // Adds an employee and returns the database-generated ID.
    public async Task<int> AddAsync(
        Employee employee,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(employee);

        string passwordHash = RequirePasswordHash(employee);

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        // Preserve the original insert behavior: SQLite generates the ID.
        // Store the already-computed password hash exactly as supplied.
        Employee newEmployee = new(
            employee.EmployeeName,
            employee.EmployeeRole,
            passwordHash,
            employee.IsActive);

        context.Employees.Add(newEmployee);
        await context.SaveChangesAsync(cancellationToken);

        // Assign the database-generated key only after a successful insert.
        employee.Id = newEmployee.Id;

        return employee.Id;
    }

    // Updates employee details and returns whether a row matched.
    public async Task<bool> UpdateAsync(
        Employee employee,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(employee);

        if (employee.Id <= 0)
        {
            return false;
        }

        string passwordHash = RequirePasswordHash(employee);

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        // Load a tracked employee so EF Core can detect and persist changes.
        Employee? existing = await context.Employees
            .FirstOrDefaultAsync(item => item.Id == employee.Id, cancellationToken);

        if (existing is null)
        {
            return false;
        }

        existing.EmployeeName = employee.EmployeeName;
        existing.EmployeeRole = employee.EmployeeRole;
        existing.EmployeePassword = passwordHash;
        existing.IsActive = employee.IsActive;

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // The employee may have been removed after the lookup.
            return false;
        }

        // An existing employee is a successful update even if no values changed.
        return true;
    }

    // ==========================================
    // VALIDATION (Required password hash)
    // ==========================================

    // Rejects missing password hashes before database persistence.
    // Hash creation and password verification remain in the authentication layer.
    private static string RequirePasswordHash(Employee employee)
    {
        if (string.IsNullOrWhiteSpace(employee.EmployeePassword))
        {
            throw new ArgumentException(
                CoreResources.ValEmployeePasswordHashRequired,
                nameof(employee));
        }

        return employee.EmployeePassword;
    }
}
