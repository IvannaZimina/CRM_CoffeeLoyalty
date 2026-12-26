using System.Globalization;
using CoffeeLoyalty.Infrastructure.Data;
using CoffeeLoyalty.Core.Interfaces.Repositories;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.Enums;
using Microsoft.EntityFrameworkCore;

namespace CoffeeLoyalty.Infrastructure.Repositories;

// Stores and retrieves audit and error records using EF Core and SQLite.
public sealed class LogRepository : ILogRepository
{
    // ==========================================
    // DEPENDENCIES (Short-lived database contexts)
    // ==========================================

    private readonly IDbContextFactory<CoffeeLoyaltyDbContext> _contextFactory;

    public LogRepository(IDbContextFactory<CoffeeLoyaltyDbContext> contextFactory)
    {
        _contextFactory = contextFactory ?? throw new ArgumentNullException(nameof(contextFactory));
    }

    // ==========================================
    // WRITE OPERATIONS (Create audit log entries)
    // ==========================================

    // Saves an event and returns its database-generated ID.
    public async Task<int> AddAsync(
        LogEntry logEntry,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(logEntry);

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        // Preserve the original insert behavior: SQLite generates a new ID.
        // ObjectId identifies the affected object; EmployeeId identifies the actor.
        LogEntry newEntry = new(
            objectType: logEntry.ObjectType,
            actionType: logEntry.ActionType,
            description: logEntry.Description,
            objectId: logEntry.ObjectId,
            timeStamp: logEntry.TimeStamp,
            employeeId: logEntry.EmployeeId);

        context.Logs.Add(newEntry);
        await context.SaveChangesAsync(cancellationToken);

        // Only update the caller's ID after the insert succeeds.
        logEntry.Id = newEntry.Id;
        return logEntry.Id;
    }

    // ==========================================
    // READ OPERATIONS (Log listing and filtering)
    // ==========================================

    // Returns every log, newest first.
    public async Task<IReadOnlyList<LogEntry>> GetAllAsync(
        CancellationToken cancellationToken = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        return await ReadLogsAsync(context, context.Logs, cancellationToken);
    }

    // Retrieves events within an inclusive date and time range.
    public async Task<IReadOnlyList<LogEntry>> GetByDateRangeAsync(
        DateTime startDate,
        DateTime endDate,
        CancellationToken cancellationToken = default)
    {
        if (startDate > endDate)
        {
            throw new ArgumentOutOfRangeException(nameof(endDate));
        }

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        // Preserve the original ISO-8601 representation, including local time zone offsets.
        string start = startDate.ToString("O", CultureInfo.InvariantCulture);
        string end = endDate.ToString("O", CultureInfo.InvariantCulture);

        // EF Core translates both comparisons into SQLite julianday calls.
        // This keeps filtering in the database even when stored timestamp formats differ.
        IQueryable<LogEntry> query = context.Logs.Where(log =>
            SqliteDateFunctions.JulianDay(log.TimeStamp) >= SqliteDateFunctions.JulianDay(start) &&
            SqliteDateFunctions.JulianDay(log.TimeStamp) <= SqliteDateFunctions.JulianDay(end));

        return await ReadLogsAsync(context, query, cancellationToken);
    }

    // Retrieves events with the exact specified action type.
    public async Task<IReadOnlyList<LogEntry>> GetByActionTypeAsync(
        string actionType,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(actionType))
        {
            return Array.Empty<LogEntry>();
        }

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        // EF Core parameterizes the value instead of concatenating it into SQL.
        string normalizedAction = actionType.Trim();
        IQueryable<LogEntry> query = context.Logs.Where(log => log.ActionType == normalizedAction);

        return await ReadLogsAsync(context, query, cancellationToken);
    }

    // ==========================================
    // QUERY HELPER (Shared chronological ordering)
    // ==========================================

    // Sorts by the actual instant rather than the stored timestamp string.
    // Log ID breaks ties when multiple entries represent the same instant.
    private static async Task<IReadOnlyList<LogEntry>> ReadLogsAsync(
        CoffeeLoyaltyDbContext context,
        IQueryable<LogEntry> query,
        CancellationToken cancellationToken)
    {
        // A left join keeps system events and reads only the role from the employee record.
        var rows = await (
            from log in query.AsNoTracking()
            join employee in context.Employees on log.EmployeeId equals (int?)employee.Id into actors
            from actor in actors.DefaultIfEmpty()
            orderby SqliteDateFunctions.JulianDay(log.TimeStamp) descending, log.Id descending
            select new { Entry = log, Role = actor == null ? (UserRole?)null : actor.EmployeeRole }
        ).ToListAsync(cancellationToken);

        var logs = new List<LogEntry>(rows.Count);
        foreach (var row in rows)
        {
            row.Entry.CurrentEmployeeRole = row.Role;
            logs.Add(row.Entry);
        }

        return logs.AsReadOnly();
    }
}
