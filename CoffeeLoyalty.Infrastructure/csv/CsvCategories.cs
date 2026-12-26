using System.Globalization;
using CoffeeLoyalty.Core.Interfaces.Services;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using R = CoffeeLoyalty.Core.resources.CoreResources;
using static CoffeeLoyalty.Infrastructure.Csv.CsvFile;

namespace CoffeeLoyalty.Infrastructure.Csv;

internal static class CsvCategories
{
    private static string[] Fields(Drink d) =>
        [Id(d.Id), d.DrinkName, d.DrinkType, Number(d.DrinkPrice), Flag(d.IsActive)];
    private static string[] Fields(Customer c) =>
        [Id(c.Id), c.CustomerName, c.BirthDate?.ToString("yyyy-MM-dd", Culture) ?? "",
         Id(c.CategoryId), Flag(c.IsActive), Id(c.BonusBalance)];
    private static string[] Fields(LoyaltyCard c) => [Id(c.Id), Id(c.CustomerId), Flag(c.IsActive)];
    private static string[] WithVersion(string[] values) => [.. values, CsvFile.Version(values)];

    internal static async Task<List<string[]>> ExportAsync(CoffeeLoyaltyDbContext db, CsvCategory category, CancellationToken token)
    {
        switch (category)
        {
            case CsvCategory.Drinks:
                return (await db.Drinks.AsNoTracking().OrderBy(x => x.Id).ToListAsync(token))
                    .Select(x => WithVersion(Fields(x))).ToList();
            case CsvCategory.Customers:
                return (await db.Customers.AsNoTracking().OrderBy(x => x.Id).ToListAsync(token))
                    .Select(x => WithVersion(Fields(x))).ToList();
            case CsvCategory.LoyaltyCards:
                return (await db.Cards.AsNoTracking().OrderBy(x => x.Id).ToListAsync(token))
                    .Select(x => WithVersion(Fields(x))).ToList();
            case CsvCategory.AuditLogs:
                return (await db.Logs.AsNoTracking().OrderBy(x => x.Id).ToListAsync(token))
                    .Select(x => new[] { Id(x.Id), x.TimeStamp.ToString("O", Culture), Id(x.EmployeeId),
                        x.ObjectType, Id(x.ObjectId), x.ActionType, x.Description }).ToList();
            case CsvCategory.Purchases:
                var parts = await (from p in db.Purchases.AsNoTracking()
                    join line in db.PurchaseItems.AsNoTracking() on p.Id equals line.PurchaseId into lines
                    from item in lines.DefaultIfEmpty()
                    orderby p.Id, item.Id
                    select new { Header = p, Item = item }).ToListAsync(token);
                return parts.Select(x => new[] { Id(x.Header.Id), x.Header.TimeStamp.ToString("O", Culture),
                    Id(x.Header.CardId), Id(x.Header.EmployeeId), Number(x.Header.TotalAmount), Id(x.Header.BonusesSpent),
                    Id(x.Header.BonusesEarned), Id(x.Item?.Id), Id(x.Item?.DrinkId), Id(x.Item?.Quantity),
                    x.Item == null ? "" : Number(x.Item.UnitPrice) }).ToList();
            default: throw new CsvValidationException(R.CsvInvalidHeader);
        }
    }

    private static int Positive(CsvRow row, int column) =>
        int.TryParse(row.Cells[column], NumberStyles.None, Culture, out int value) && value > 0
            ? value : throw row.Error(R.CsvId);

    private static bool Active(CsvRow row, int column) => row.Cells[column].ToUpperInvariant() switch
    {
        "TRUE" or "1" => true,
        "FALSE" or "0" => false,
        _ => throw row.Error(R.CsvFlag)
    };

    private static string Required(CsvRow row, int column) =>
        row.Cells[column].Length > 0 ? row.Cells[column] : throw row.Error(R.CsvMissing);

    private static Drink DrinkFrom(CsvRow row)
    {
        if (!decimal.TryParse(row.Cells[3].Replace(',', '.'), NumberStyles.AllowDecimalPoint, Culture, out var price) || price <= 0)
            throw row.Error(R.CsvPrice);
        return new Drink(Required(row, 1), price, Required(row, 2), Active(row, 4));
    }

    private static Customer CustomerFrom(CsvRow row, HashSet<int> categories, Customer? previous)
    {
        var category = Positive(row, 3);
        if (!categories.Contains(category)) throw row.Error(R.CsvCategoryMissing);
        DateOnly? birth = null;
        if (row.Cells[2] != "")
        {
            if (!DateOnly.TryParseExact(row.Cells[2], new[] { "yyyy-MM-dd", "d.M.yyyy", "d/M/yyyy" },
                Culture, DateTimeStyles.None, out var value) || value > DateOnly.FromDateTime(DateTime.Today))
                throw row.Error(R.CsvDate);
            birth = value;
        }
        int balance = previous?.BonusBalance ?? 0;
        if (!(previous == null && row.Cells[5] == "") && row.Cells[5] != Id(balance))
            throw row.Error(R.CsvBalance);
        return new Customer(category, Required(row, 1), balance, birth, Active(row, 4));
    }

    internal static async Task<CsvPreview> ApplyAsync(CoffeeLoyaltyDbContext db, CsvCategory category,
        List<CsvRow> rows, string hash, CancellationToken token)
    {
        switch (category)
        {
            case CsvCategory.Drinks:
                return Plan(db.Drinks, await db.Drinks.ToListAsync(token), Fields,
                    (row, _) => DrinkFrom(row),
                    (old, value) => (old.DrinkName, old.DrinkType, old.DrinkPrice, old.IsActive) =
                        (value.DrinkName, value.DrinkType, value.DrinkPrice, value.IsActive),
                    d => d.DrinkName.ToUpperInvariant());
            case CsvCategory.Customers:
                var categories = (await db.Categories.Select(c => c.Id).ToListAsync(token)).ToHashSet();
                return Plan(db.Customers, await db.Customers.ToListAsync(token), Fields,
                    (row, old) => CustomerFrom(row, categories, old),
                    (old, value) => (old.CustomerName, old.BirthDate, old.CategoryId, old.IsActive) =
                        (value.CustomerName, value.BirthDate, value.CategoryId, value.IsActive),
                    c => c.CustomerName.ToUpperInvariant() + "|" + c.BirthDate?.ToString("yyyy-MM-dd", Culture));
            case CsvCategory.LoyaltyCards:
                var owners = await db.Customers.ToDictionaryAsync(c => c.Id, c => c.IsActive, token);
                return Plan(db.Cards, await db.Cards.ToListAsync(token), Fields,
                    (row, old) =>
                    {
                        int owner = Positive(row, 1);
                        if (!owners.TryGetValue(owner, out bool active) || (old == null && !active))
                            throw row.Error(R.CsvOwner);
                        if (old != null && owner != old.CustomerId) throw row.Error(R.CsvMove);
                        return new LoyaltyCard(owner, Active(row, 2));
                    }, (old, value) => old.IsActive = value.IsActive, null);
            case CsvCategory.Purchases:
                return await CsvHistory.PurchasesAsync(db, rows, hash, token);
            case CsvCategory.AuditLogs:
                return await CsvHistory.LogsAsync(db, rows, hash, token);
            default: throw new CsvValidationException(R.CsvInvalidHeader);
        }

        CsvPreview Plan<T>(DbSet<T> set, List<T> existing, Func<T, string[]> fields,
            Func<CsvRow, T?, T> parse, Action<T, T> update, Func<T, string>? key) where T : BaseEntity
        {
            var byId = existing.ToDictionary(x => x.Id);
            var ids = new HashSet<int>();
            var names = key == null ? new HashSet<string>() : existing.Select(key).ToHashSet();
            int added = 0, updated = 0;
            foreach (var row in rows)
            {
                token.ThrowIfCancellationRequested();
                bool card = category == CsvCategory.LoyaltyCards;
                int id = !card && row.Cells[0] == "" ? 0 : Positive(row, 0);
                if (id > 0 && !ids.Add(id)) throw row.Error(R.CsvDuplicate);
                byId.TryGetValue(id, out var old);
                string version = row.Cells[^1];
                if (old == null && (version != "" || (!card && id != 0))) throw row.Error(R.CsvUnknown);
                if (old != null && version != CsvFile.Version(fields(old))) throw row.Error(R.CsvStale);
                var value = parse(row, old);
                value.Id = id;
                if (key != null && (old == null || key(old) != key(value)) && !names.Add(key(value)))
                    throw row.Error(R.CsvDuplicate);
                if (old == null)
                {
                    set.Add(value);
                    added++;
                }
                else if (!fields(old).SequenceEqual(fields(value)))
                {
                    update(old, value);
                    updated++;
                }
            }
            return new CsvPreview(category, hash, added, updated, rows.Count - added - updated);
        }
    }
}
