using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.Interfaces.Services;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using R = CoffeeLoyalty.Core.resources.CoreResources;
using static CoffeeLoyalty.Infrastructure.Csv.CsvFile;

namespace CoffeeLoyalty.Infrastructure.Csv;

public sealed class CsvTransferService(IDbContextFactory<CoffeeLoyaltyDbContext> factory, IAuthService auth)
    : ICsvTransferService
{
    private Employee Manager()
    {
        if (auth.CurrentEmployee is not { Id: > 0, IsActive: true, EmployeeRole: UserRole.Manager } employee ||
            !auth.IsAuthenticated || !auth.HasPermission(UserRole.Manager))
            throw new CsvValidationException(R.CsvAccess);
        return employee;
    }

    private void Check(Employee employee)
    {
        if (!ReferenceEquals(employee, Manager())) throw new CsvValidationException(R.CsvAccess);
    }

    public async Task<int> ExportAsync(CsvCategory category, string path, CancellationToken token = default)
    {
        var employee = Manager();
        CheckPath(path);
        await using var db = await factory.CreateDbContextAsync(token);
        var rows = await CsvCategories.ExportAsync(db, category, token);
        await WriteAsync(path, category, rows, () => Check(employee), token);
        db.Logs.Add(new LogEntry("DATA_TRANSFER", nameof(LogActionType.LogExportCsv),
            string.Format(R.CsvExportAudit, category, rows.Count), employeeId: employee.Id));
        try { await db.SaveChangesAsync(CancellationToken.None); }
        catch (DbUpdateException) { throw new CsvValidationException(R.CsvAuditFailed); }
        return rows.Count;
    }

    public Task<CsvPreview> PreviewAsync(CsvCategory category, string path, CancellationToken token = default) =>
        ProcessAsync(category, path, null, token);

    public Task ImportAsync(CsvPreview confirmed, string path, CancellationToken token = default) =>
        ProcessAsync(confirmed.Category, path, confirmed, token);

    private async Task<CsvPreview> ProcessAsync(CsvCategory category, string path, CsvPreview? confirmed, CancellationToken token)
    {
        var employee = Manager();
        if (!Enum.IsDefined(category))
            throw new CsvValidationException(R.CsvInvalidHeader);
        var file = await Task.Run(() => Read(category, path, token), token);
        if (confirmed != null && confirmed.Fingerprint != file.Fingerprint)
            throw new CsvValidationException(R.CsvChanged);

        await using var db = await factory.CreateDbContextAsync(token);
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var preview = await CsvCategories.ApplyAsync(db, category, file.Rows, file.Fingerprint, token);
        Check(employee);
        if (confirmed == null) return preview;
        if (preview != confirmed) throw new CsvValidationException(R.CsvChanged);
        if (preview.Changes == 0) return preview;

        // Reserve imported log IDs before SQLite generates the local audit ID in this transaction.
        if (category == CsvCategory.AuditLogs) await db.SaveChangesAsync(token);

        db.Logs.Add(new LogEntry("DATA_TRANSFER", nameof(LogActionType.LogImportCsv),
            string.Format(R.CsvImportAudit, category, preview.Added, preview.Updated), employeeId: employee.Id));
        await db.SaveChangesAsync(token);
        Check(employee);
        await transaction.CommitAsync(token);
        return preview;
    }
}
