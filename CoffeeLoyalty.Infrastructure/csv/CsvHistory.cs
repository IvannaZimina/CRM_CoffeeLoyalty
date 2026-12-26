using System.Globalization;
using CoffeeLoyalty.Core.Helpers;
using CoffeeLoyalty.Core.Interfaces.Services;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using R = CoffeeLoyalty.Core.resources.CoreResources;

namespace CoffeeLoyalty.Infrastructure.Csv;

// Historical receipts and events are append-only. They never go through checkout.
internal static class CsvHistory
{
    private const string Marker = "[Imported CSV] ";

    private static int Integer(CsvRow row, int column, bool zeroAllowed = false)
    {
        if (!int.TryParse(row.Cells[column], NumberStyles.None, CultureInfo.InvariantCulture, out int n)
            || n < (zeroAllowed ? 0 : 1) || n == int.MaxValue && !zeroAllowed)
            throw row.Error(R.CsvHistoryNumber);
        return n;
    }

    private static int? OptionalId(CsvRow row, int column) =>
        row.Cells[column].Length == 0 ? null : Integer(row, column);

    private static decimal Money(CsvRow row, int column)
    {
        if (!decimal.TryParse(row.Cells[column].Replace(',', '.'), NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out decimal amount) || amount < 0 || (decimal)(double)amount != amount)
            throw row.Error(R.CsvHistoryMoney);
        return amount;
    }

    private static DateTime Stamp(CsvRow row)
    {
        if (!DateTimeOffset.TryParseExact(row.Cells[1], new[] { "O", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK", "yyyy-MM-dd'T'HH:mm:ssK" },
            CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var time)
            || time.UtcDateTime == default)
            throw row.Error(R.CsvHistoryDate);
        return time.UtcDateTime;
    }

    private static DateTime Utc(DateTime time) =>
        time.Kind == DateTimeKind.Local ? time.ToUniversalTime() : DateTime.SpecifyKind(time, DateTimeKind.Utc);

    private sealed record Receipt(int Id, DateTime Time, int? Card, int Employee, decimal Total, int Spent, int Earned)
    {
        internal static Receipt From(Purchase p) =>
            new(p.Id, Utc(p.TimeStamp), p.CardId, p.EmployeeId, p.TotalAmount, p.BonusesSpent, p.BonusesEarned);
    }

    private sealed record Line(int Id, int Drink, int Quantity, decimal Price);

    internal static async Task<CsvPreview> PurchasesAsync(CoffeeLoyaltyDbContext db, List<CsvRow> rows,
        string hash, CancellationToken token)
    {
        var employeeIds = (await db.Employees.Select(e => e.Id).ToListAsync(token)).ToHashSet();
        var cards = (await db.Cards.Select(c => c.Id).ToListAsync(token)).ToHashSet();
        var drinks = (await db.Drinks.Select(d => d.Id).ToListAsync(token)).ToHashSet();
        var known = await db.Purchases.AsNoTracking().ToDictionaryAsync(p => p.Id, token);
        var items = await db.PurchaseItems.AsNoTracking().ToListAsync(token);
        var knownIds = items.Select(i => i.Id).ToHashSet();
        var byReceipt = items.ToLookup(i => i.PurchaseId);
        var seen = new HashSet<int>();
        int added = 0, skipped = 0;

        foreach (var group in rows.GroupBy(r => Integer(r, 0)))
        {
            var first = group.First();
            Receipt? header = null;
            var lines = new List<Line>();
            bool exists = known.TryGetValue(group.Key, out var saved);
            foreach (var row in group)
            {
                token.ThrowIfCancellationRequested();
                var current = new Receipt(group.Key, Stamp(row), OptionalId(row, 2), Integer(row, 3),
                    Money(row, 4), Integer(row, 5, true), Integer(row, 6, true));
                header ??= current;
                if (header != current) throw row.Error(R.CsvHeaderConflict);
                if (!employeeIds.Contains(current.Employee) || current.Card is int id && !cards.Contains(id))
                    throw row.Error(R.CsvHistoryReference);
                if (current.Card == null && (current.Spent != 0 || current.Earned != 0))
                    throw row.Error(R.CsvReceiptTotal);

                // An older database can contain a header without lines. Only accept it unchanged.
                if (row.Cells.Skip(7).All(string.IsNullOrEmpty))
                {
                    if (!exists || group.Count() != 1) throw row.Error(R.CsvReceiptLines);
                    continue;
                }
                var line = new Line(Integer(row, 7), Integer(row, 8), Integer(row, 9), Money(row, 10));
                if (!drinks.Contains(line.Drink)) throw row.Error(R.CsvHistoryReference);
                if (!seen.Add(line.Id) || !exists && knownIds.Contains(line.Id))
                    throw row.Error(R.CsvItemConflict);
                lines.Add(line);
            }

            var receipt = header!;
            if (exists)
            {
                var oldLines = byReceipt[group.Key].Select(i => new Line(i.Id, i.DrinkId, i.Quantity, i.UnitPrice));
                if (Receipt.From(saved!) != receipt || !oldLines.OrderBy(i => i.Id).SequenceEqual(lines.OrderBy(i => i.Id)))
                    throw first.Error(R.CsvReceiptConflict);
                skipped++;
                continue;
            }

            try
            {
                decimal subtotal = lines.Sum(line => line.Quantity * line.Price);
                if (subtotal - BonusCalculationHelper.CalculateDiscountAmount(receipt.Spent) != receipt.Total)
                    throw first.Error(R.CsvReceiptTotal);
            }
            catch (OverflowException) { throw first.Error(R.CsvHistoryMoney); }

            db.Purchases.Add(new Purchase(receipt.Employee, receipt.Total, receipt.Spent, receipt.Earned,
                receipt.Card, receipt.Time) { Id = receipt.Id });
            foreach (var line in lines)
                db.PurchaseItems.Add(new PurchaseItem(receipt.Id, line.Drink, line.Quantity, line.Price) { Id = line.Id });
            added++;
        }
        return new CsvPreview(CsvCategory.Purchases, hash, added, 0, skipped);
    }

    private static string Normalize(string value) => value.ReplaceLineEndings("\n");

    internal static async Task<CsvPreview> LogsAsync(CoffeeLoyaltyDbContext db, List<CsvRow> rows,
        string hash, CancellationToken token)
    {
        var employees = (await db.Employees.Select(e => e.Id).ToListAsync(token)).ToHashSet();
        var entries = await db.Logs.AsNoTracking().ToDictionaryAsync(l => l.Id, token);
        var seen = new HashSet<int>();
        int added = 0;
        foreach (var row in rows)
        {
            token.ThrowIfCancellationRequested();
            int id = Integer(row, 0);
            if (!seen.Add(id)) throw row.Error(R.CsvLogDuplicate);
            var time = Stamp(row);
            int? actor = OptionalId(row, 2);
            if (actor.HasValue && !employees.Contains(actor.Value)) throw row.Error(R.CsvHistoryReference);
            int? objectId = OptionalId(row, 4);
            var c = row.Cells;
            if (c[3].Length == 0 || c[5].Length == 0 || c[6].Length == 0) throw row.Error(R.CsvLogMissing);
            string description = Normalize(c[6]);
            string marked = description.StartsWith(Marker, StringComparison.Ordinal) ? description : Marker + description;
            if (entries.TryGetValue(id, out var saved))
            {
                var prior = Normalize(saved.Description);
                if (Utc(saved.TimeStamp) != time || saved.EmployeeId != actor || saved.ObjectType != c[3] ||
                    saved.ObjectId != objectId || saved.ActionType != c[5] || (prior != description && prior != marked))
                    throw row.Error(R.CsvLogConflict);
                continue;
            }
            db.Logs.Add(new LogEntry(c[3], c[5], marked, objectId, time, actor) { Id = id });
            added++;
        }
        return new CsvPreview(CsvCategory.AuditLogs, hash, added, 0, rows.Count - added);
    }
}
